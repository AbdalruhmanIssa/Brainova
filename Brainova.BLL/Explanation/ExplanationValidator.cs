using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Brainova.BLL.Explanation
{
    /// <summary>
    /// Decides whether an LLM answer may be shown. Every rule is enforced here in
    /// code; nothing relies on the model obeying the prompt. Any failure means
    /// the caller shows the template instead.
    /// </summary>
    internal static class ExplanationValidator
    {
        private const int MaxLength = 400;

        // Wording that would turn an explanation into advice, invent a location
        // (the LLM has no location data), or overclaim. Case-insensitive.
        // Most entries match as word starts ("treat" → "treatment"); "certain(ly)"
        // is whole-word only, so "certainty" and "uncertain" stay allowed.
        // "diagnos" (diagnosis, diagnose): Brainova is a learning aid, not a clinical tool.
        private static readonly Regex Banned = new(
            @"\b(treat|therap|surg|chemo|radiation|medicat|prognos|surviv|cure|recommend|you should|locat|lobe|hemispher|diagnos)\w*" +
            @"|\bcertain(?:ly)?\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // The confidence level words, also as "highly" / "moderately". Whole words,
        // so "below" or "slowly" do not count as "low".
        private static readonly Regex LevelWord = new(
            @"\b(high|moderate|low)(?:ly)?\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // "100%" or "0%" (also "100.0%", "0 percent"): a classifier score is never
        // certainty, and 0% says a class was ruled out. Rejected even when the
        // real score rounds to it.
        private static readonly Regex AbsolutePercent = new(
            @"(?<![\w.])(?:100|0)(?:\.0+)?\s*(?:%|percent\b)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex Number = new(@"(?<![\w.])\d+(?:\.\d+)?", RegexOptions.Compiled);

        private static readonly Regex CodeFence = new(@"^```(?:json)?\s*|\s*```$", RegexOptions.Compiled);

        /// <returns>The accepted summary, or null with a reason. The caller adds
        /// the confidence note and the disclaimer.</returns>
        public static string? TryAccept(string content, ExplanationFacts facts, out string reason)
        {
            if (!TryParse(content, out var summary))
            {
                reason = "answer is not the expected JSON object";
                return null;
            }

            var text = EndSentence(summary);

            if (text.Length > MaxLength)
            {
                reason = $"answer is too long ({text.Length} chars)";
                return null;
            }

            if (!text.Contains(facts.DisplayName, StringComparison.OrdinalIgnoreCase))
            {
                reason = $"answer does not name the predicted class '{facts.DisplayName}'";
                return null;
            }

            var banned = Banned.Match(text);
            if (banned.Success)
            {
                reason = $"answer uses banned wording '{banned.Value}'";
                return null;
            }

            var absolute = AbsolutePercent.Match(text);
            if (absolute.Success)
            {
                reason = $"answer says '{absolute.Value}'";
                return null;
            }

            foreach (Match m in Number.Matches(text))
            {
                var value = double.Parse(m.Value, CultureInfo.InvariantCulture);
                if (!IsAllowedNumber(value, facts))
                {
                    reason = $"answer contains number {m.Value} that is not in the input";
                    return null;
                }
            }

            // The summary need not name the level (the note after it does), but a
            // level word it uses must be the real one: "high confidence" on a 64%
            // result would contradict the "moderate-confidence" note.
            var other = LevelWord.Matches(text)
                .Select(m => m.Groups[1].Value.ToLowerInvariant())
                .FirstOrDefault(w => w != facts.ConfidenceLevel);
            if (other != null)
            {
                reason = $"answer calls a {facts.ConfidenceLevel}-confidence result '{other}'";
                return null;
            }

            reason = "";
            return text;
        }

        // Only "summary" is read; any other field (e.g. a note the model added
        // on its own) is ignored and never shown.
        private static bool TryParse(string content, out string summary)
        {
            summary = "";
            try
            {
                using var doc = JsonDocument.Parse(CodeFence.Replace(content.Trim(), ""));
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty("summary", out var s) || s.ValueKind != JsonValueKind.String)
                    return false;

                summary = s.GetString()!.Trim();
                return summary.Length > 0;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        // A number is allowed if it is one of the input probabilities in any
        // common format (94, 94.0, 0.94), the class count, or 100 ("out of 100%").
        private static bool IsAllowedNumber(double x, ExplanationFacts facts)
        {
            if (x == ExplanationFacts.ClassNames.Length || x == 100)
                return true;

            foreach (var p in new[] { facts.TopProbability, facts.RunnerUpProbability })
            {
                if (Math.Abs(x - p * 100) <= 0.5) return true;          // 94, 94.0, 93.9
                if (x <= 1 && Math.Abs(x - p) <= 0.005) return true;    // 0.94
            }

            // "under 1%" / "less than 1%" for a runner-up that rounds to 0
            return x == 1 && facts.RunnerUpPercent < 1;
        }

        private static string EndSentence(string s)
            => s.EndsWith('.') || s.EndsWith('!') || s.EndsWith('?') ? s : s + ".";
    }
}
