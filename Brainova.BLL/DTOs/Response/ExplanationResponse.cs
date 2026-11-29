namespace Brainova.BLL.DTOs.Response
{
    public class ExplanationResponse
    {
        public string Explanation { get; set; } = default!;

        // "template" (fixed sentences) or "llm" (phase 2)
        public string Source { get; set; } = default!;

        // LLM model name; null for template answers
        public string? Model { get; set; }
    }
}
