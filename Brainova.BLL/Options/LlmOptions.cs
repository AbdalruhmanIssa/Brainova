using System.ComponentModel.DataAnnotations;

namespace Brainova.BLL.Options
{
    /// <summary>
    /// "Llm" config section. Any OpenAI-compatible /chat/completions server works:
    /// Ollama (http://localhost:11434/v1), vLLM (http://localhost:8000/v1), Groq, Gemini.
    /// Switching provider is a config change only.
    /// Checked at startup (ValidateOnStart), so a bad config fails fast.
    /// </summary>
    public class LlmOptions : IValidatableObject
    {
        public const string SectionName = "Llm";

        // Off = every explanation is the fixed template.
        public bool Enabled { get; set; }

        // Up to and including /v1, e.g. http://localhost:11434/v1
        public string BaseUrl { get; set; } = "";

        public string Model { get; set; } = "";

        // Hosted providers only. Never put it in a tracked appsettings file.
        public string? ApiKey { get; set; }

        [Range(0.0, 2.0)]
        public double Temperature { get; set; } = 0.2;

        [Range(16, 2000)]
        public int MaxTokens { get; set; } = 200;

        // Slower than this = template answer instead.
        [Range(1, 120)]
        public int TimeoutSeconds { get; set; } = 20;

        // How strictly the server is told to answer in JSON.
        public LlmJsonMode JsonMode { get; set; } = LlmJsonMode.JsonSchema;

        // Reasoning models (Qwen3, gpt-oss) "think" first, which can eat the whole
        // token cap and leave the answer empty. Two switches, per server:

        // Sent as the standard OpenAI "reasoning_effort" field when set.
        // Ollama: "none" turns Qwen3 thinking off. Empty = not sent.
        public string? ReasoningEffort { get; set; }

        // vLLM + Qwen3: sends chat_template_kwargs.enable_thinking=false.
        // Leave false elsewhere (hosted providers may reject unknown fields).
        public bool DisableThinking { get; set; }

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (!Enabled)
                yield break;

            var isHttpUrl = Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri)
                            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
            if (!isHttpUrl)
                yield return new ValidationResult("Llm:BaseUrl must be an http(s) URL when Llm:Enabled is true.", new[] { nameof(BaseUrl) });

            if (string.IsNullOrWhiteSpace(Model))
                yield return new ValidationResult("Llm:Model is required when Llm:Enabled is true.", new[] { nameof(Model) });
        }
    }

    public enum LlmJsonMode
    {
        // response_format json_schema: the server forces the exact shape (vLLM, Ollama, Gemini, some Groq models)
        JsonSchema,

        // response_format json_object: any valid JSON; the prompt describes the shape
        JsonObject,

        // no response_format; rely on the prompt only
        None
    }
}
