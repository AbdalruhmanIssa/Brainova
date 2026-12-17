using Brainova.BLL.DTOs.Response;

namespace Brainova.BLL.Services.Interface
{
    public interface IAiExplanationService
    {
        Task<ExplanationResponse> ExplainAsync(string studentId, Guid caseId, CancellationToken ct = default);
    }
}
