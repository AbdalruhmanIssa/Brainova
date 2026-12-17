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
                sentences.Add(ConfidenceNote(facts));
            }

            sentences.Add(Disclaimer);
            return string.Join(" ", sentences);
        }

        // Each level says what the student should do next. Used by the template
        // and after every LLM summary, so the note is always the same per level.
        public static string ConfidenceNote(ExplanationFacts facts) => facts.ConfidenceLevel switch
        {
            "high" => "This is a high-confidence result, but a score is not proof, so still check the scan yourself.",
            "moderate" => $"This is a moderate-confidence result, so compare the scan against {facts.RunnerUpDisplayName} as well.",
            _ => $"This is a low-confidence result: no class clearly stands out, so compare the scan against both {facts.DisplayName} and {facts.RunnerUpDisplayName}."
        };
    }
}
