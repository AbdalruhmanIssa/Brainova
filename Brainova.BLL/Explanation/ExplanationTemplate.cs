namespace Brainova.BLL.Explanation
{
    /// <summary>
    /// The fixed-sentence explanation: used when the LLM is off, fails, or
    /// gives an answer that does not pass the checks.
    /// </summary>
    internal static class ExplanationTemplate
    {
        public const string Disclaimer = "AI-assisted result for learning; not a medical diagnosis.";

        public static string Build(ExplanationFacts facts)
        {
            var sentences = new List<string>();

            if (!facts.HasNumbers)
            {
                // Missing or broken numbers: state the class only, never guess numbers.
                sentences.Add($"The model predicted {facts.DisplayName}.");
            }
            else
            {
                sentences.Add($"The model predicted {facts.DisplayName} with {ExplanationFacts.FormatPercent(facts.TopProbability)} confidence.");
                sentences.Add($"The next most likely class was {facts.RunnerUpDisplayName} at {ExplanationFacts.FormatPercent(facts.RunnerUpProbability)}.");
                sentences.Add(ConfidenceNote(facts.ConfidenceLevel));
            }

            sentences.Add(Disclaimer);
            return string.Join(" ", sentences);
        }

        private static string ConfidenceNote(string level) => level switch
        {
            "high" => "This is a high-confidence result.",
            "moderate" => "This is a moderate-confidence result.",
            _ => "This is a low-confidence result: the scores are close, so compare the image carefully against each class."
        };
    }
}
