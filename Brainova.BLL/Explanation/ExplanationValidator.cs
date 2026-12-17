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
        private const int MaxPartLength = 400;
        private const int MaxTotalLength = 600;

        // Wording that would turn an explanation into advice, invent a location
        // (the LLM has no location data), or overclaim. Case-insensitive.
        // Most entries match as word starts ("treat" → "treatment"); "certain(ly)"
        // is whole-word only, so "certainty" and "uncertain" stay allowed.
        private static readonly Regex Banned = new(
            @"\b(treat|therap|surg|chemo|radiation|medicat|prognos|surviv|cure|recommend|you should|locat|lobe|hemispher)\w*" +
            @"|\bcertain(?:ly)?\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex Number = new(@"(?<![\w.])\d+(?:\.\d+)?", RegexOptions.Compiled);

        private static readonly Regex CodeFence = new(@"^```(?:json)?\s*|\s*```$", RegexOptions.Compiled);

        /// <returns>The final text (without disclaimer), or null with a reason.</returns>
        public static string? TryAccept(string content, ExplanationFacts facts, out string reason)
        {
            if (!TryParse(content, out var summary, out var note))
            {
                reason = "answer is not the expected JSON object";
                return null;
            }

            var text = $"{EndSentence(summary)} {EndSentence(note)}";

            if (summary.Length > MaxPartLength || note.Length > MaxPartLength || text.Length > MaxTotalLength)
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

            foreach (Match m in Number.Matches(text))
            {
                var value = double.Parse(m.Value, CultureInfo.InvariantCulture);
                if (!IsAllowedNumber(value, facts))
                {
                    reason = $"answer contains number {m.Value} that is not in the input";
                    return null;
                }
            }

            reason = "";
            return text;
        }

        private static bool TryParse(string content, out string summary, out string note)
        {
            summary = note = "";
            try
            {
                using var doc = JsonDocument.Parse(CodeFence.Replace(content.Trim(), ""));
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty("summary", out var s) || s.ValueKind != JsonValueKind.String
                    || !root.TryGetProperty("confidence_note", out var n) || n.ValueKind != JsonValueKind.String)
                    return false;

                summary = s.GetString()!.Trim();
                note = n.GetString()!.Trim();
                return summary.Length > 0 && note.Length > 0;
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
