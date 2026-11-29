using System.Text.Json.Nodes;

namespace Brainova.BLL.DTOs.Llm
{
    // One chat call: a system prompt, a user prompt, and the JSON shape the answer must have.
    public sealed record LlmRequest(
        string SystemPrompt,
        string UserPrompt,
        string SchemaName,
        JsonObject JsonSchema);

    // The raw text the model returned, and which model actually answered.
    public sealed record LlmReply(string Content, string Model);
}
