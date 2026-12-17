using System.Text.Json;
using System.Text.Json.Nodes;
using Brainova.BLL.DTOs.Llm;

namespace Brainova.BLL.Explanation
{
    /// <summary>
    /// What the LLM is told. It gets the numbers only, never the MRI image.
    /// </summary>
    internal static class ExplanationPrompt
    {
        public const string SchemaName = "explanation";

        public const string SystemPrompt =
            "You explain outputs from a brain MRI classifier to a medical student.\n" +
            "Use ONLY the data provided. Do not change or question the predicted class.\n" +
            "Do not give medical advice, treatment suggestions, or prognosis.\n" +
            "Do not say where in the brain anything is; you have no location data.\n" +
            "Use only the numbers in the data, written as percentages. " +
            "A value given as text, like \"over 99.9\" or \"under 0.1\", is written the same way (\"over 99.9%\"); never write 100% or 0%.\n" +
            "Answer with a JSON object with exactly one string field:\n" +
            "\"summary\": 1-2 sentences stating the predicted class, its confidence and the runner-up class. " +
            "Do not describe the confidence level in words (such as high or low); the app adds a note about it. " +
            "A classifier score is never certainty: do not use the word \"certain\"; say \"confident\" instead. " +
            "This is a learning aid, not a clinical tool: do not use the word \"diagnosis\".";

        // { "summary": string }, nothing else. The confidence note is written in
        // code (ExplanationTemplate.ConfidenceNote): an LLM-written note failed
        // the level check on 12 of 12 moderate and low results.
        public static readonly JsonObject Schema = new()
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["summary"] = new JsonObject { ["type"] = "string" }
            },
            ["required"] = new JsonArray("summary"),
            ["additionalProperties"] = false
        };

        public static LlmRequest Build(ExplanationFacts facts)
        {
            var data = new
            {
                prediction = facts.DisplayName,
                confidence_pct = facts.TopPercentForLlm,
                confidence_level = facts.ConfidenceLevel,
                runner_up = new { @class = facts.RunnerUpDisplayName, pct = facts.RunnerUpPercentForLlm },
                classes = ExplanationFacts.ClassNames.Select(ExplanationFacts.Display)
            };

            return new LlmRequest(
                SystemPrompt,
                "Data: " + JsonSerializer.Serialize(data),
                SchemaName,
                Schema);
        }
    }
}
