using System.Globalization;
using System.Text.Json;

namespace Brainova.BLL.Explanation
{
    /// <summary>
    /// The facts an explanation may state, read from a saved AiResult.
    /// Both the template and the LLM prompt are built from this, and the LLM's
    /// answer is checked against it.
    /// </summary>
    internal sealed class ExplanationFacts
    {
        // Same order as CLASS_NAMES in Brainova_AI; ProbabilitiesJson follows it.
        public static readonly string[] ClassNames = { "glioma", "meningioma", "notumor", "pituitary" };

        public string DisplayName { get; private init; } = default!;

        // False when the probabilities are missing/broken or the label is unknown:
        // then only the class may be stated, with no numbers.
        public bool HasNumbers { get; private init; }

        public float TopProbability { get; private init; }
        public string RunnerUpDisplayName { get; private init; } = "";
        public float RunnerUpProbability { get; private init; }

        // "high" (>= 90%), "moderate" (>= 60%) or "low". The template and the
        // LLM both use this, so the LLM never judges the score on its own.
        public string ConfidenceLevel => TopProbability switch
        {
            >= 0.90f => "high",
            >= 0.60f => "moderate",
            _ => "low"
        };

        public int TopPercent => RoundPercent(TopProbability);
        public int RunnerUpPercent => RoundPercent(RunnerUpProbability);

        // One decimal (99.7, 0.3): what the LLM is given. A rounded "100" made
        // small models write "101%" and "certain".
        public double TopPercentPrecise => Math.Round((double)TopProbability * 100, 1, MidpointRounding.AwayFromZero);
        public double RunnerUpPercentPrecise => Math.Round((double)RunnerUpProbability * 100, 1, MidpointRounding.AwayFromZero);

        public static ExplanationFacts From(string label, string? probabilitiesJson)
        {
            var probs = TryParseProbabilities(probabilitiesJson);
            var topIndex = Array.IndexOf(ClassNames, label);

            if (probs == null || topIndex < 0)
                return new ExplanationFacts { DisplayName = Display(label), HasNumbers = false };

            var runnerUp = Enumerable.Range(0, probs.Length)
                .Where(i => i != topIndex)
                .OrderByDescending(i => probs[i])
                .First();

            return new ExplanationFacts
            {
                DisplayName = Display(label),
                HasNumbers = true,
                TopProbability = probs[topIndex],
                RunnerUpDisplayName = Display(ClassNames[runnerUp]),
                RunnerUpProbability = probs[runnerUp]
            };
        }

        // "94%", or "under 1%" when it rounds to zero.
        public static string FormatPercent(float p)
        {
            var rounded = RoundPercent(p);
            return rounded < 1 ? "under 1%" : rounded.ToString(CultureInfo.InvariantCulture) + "%";
        }

        public static string Display(string label) => label == "notumor" ? "no tumor" : label;

        private static int RoundPercent(float p) => (int)Math.Round(p * 100, MidpointRounding.AwayFromZero);

        private static float[]? TryParseProbabilities(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;

            try
            {
                var probs = JsonSerializer.Deserialize<float[]>(json);
                return probs != null && probs.Length == ClassNames.Length ? probs : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}
