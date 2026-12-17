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
            "Use only the numbers in the data, written as percentages.\n" +
            "Answer with a JSON object with exactly two string fields:\n" +
            "\"summary\": 1-2 sentences stating the predicted class, its confidence and the runner-up class.\n" +
            "\"confidence_note\": 1 sentence, with no numbers, on what this confidence level means for a student reviewing the scan. " +
            "Call the confidence exactly what confidence_level says (\"high\", \"moderate\" or \"low\") and use none of the other two words. " +
            "A classifier score is never certainty: do not use the word \"certain\"; say \"confident\" instead. " +
            "This is a learning aid, not a clinical tool: do not use the word \"diagnosis\".";

        // { "summary": string, "confidence_note": string }, nothing else.
        public static readonly JsonObject Schema = new()
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["summary"] = new JsonObject { ["type"] = "string" },
                ["confidence_note"] = new JsonObject { ["type"] = "string" }
            },
            ["required"] = new JsonArray("summary", "confidence_note"),
            ["additionalProperties"] = false
        };

        public static LlmRequest Build(ExplanationFacts facts)
        {
            var data = new
            {
                prediction = facts.DisplayName,
                confidence_pct = facts.TopPercentPrecise,
                confidence_level = facts.ConfidenceLevel,
                runner_up = new { @class = facts.RunnerUpDisplayName, pct = facts.RunnerUpPercentPrecise },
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
