using Brainova.BLL.DTOs.Llm;

namespace Brainova.BLL.Services.Interface
{
    public interface ILlmClient
    {
        /// <summary>
        /// Sends one chat request. Throws LlmClientException on any LLM failure
        /// (including timeout); throws OperationCanceledException only when
        /// <paramref name="ct"/> itself is cancelled.
        /// </summary>
        Task<LlmReply> CompleteAsync(LlmRequest request, CancellationToken ct = default);
    }
}
