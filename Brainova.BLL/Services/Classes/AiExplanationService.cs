using Brainova.BLL.DTOs.Response;
using Brainova.BLL.Exceptions;
using Brainova.BLL.Explanation;
using Brainova.BLL.Options;
using Brainova.BLL.Services.Interface;
using Brainova.DAL.Modles;
using Brainova.DAL.Repositories.Interface;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Brainova.BLL.Services.Classes
{
    /// <summary>
    /// Turns a saved AI prediction into a few plain sentences for a student.
    /// It explains the classifier's output; it never changes or questions it.
    ///
    /// Flow: cached answer → else LLM summary (if enabled) → checked in code →
    /// plus the code-written confidence note and disclaimer → cached.
    /// Anything going wrong with the LLM gives the fixed template instead,
    /// which is not cached.
    /// </summary>
    public class AiExplanationService : IAiExplanationService
    {
        public const string SourceTemplate = "template";
        public const string SourceLlm = "llm";

        private readonly IUnitOfWork _uow;
        private readonly ILlmClient _llm;
        private readonly LlmOptions _options;
        private readonly ILogger<AiExplanationService> _logger;

        public AiExplanationService(
            IUnitOfWork uow,
            ILlmClient llm,
            IOptions<LlmOptions> options,
            ILogger<AiExplanationService> logger)
        {
            _uow = uow;
            _llm = llm;
            _options = options.Value;
            _logger = logger;
        }

        public async Task<ExplanationResponse> ExplainAsync(
            string studentId,
            Guid caseId,
            CancellationToken ct = default)
        {
            // 1) Ownership check (same rule and message as PredictAsync)
            var ownsCase = await _uow.Repo<MriCase>()
                .Query()
                .AnyAsync(x => x.Id == caseId && x.StudentId == studentId, ct);

            if (!ownsCase)
                throw new NotFoundException("Case not found.");

            // 2) There must be a prediction to explain
            var aiResult = await _uow.Repo<AiResult>()
                .Query()
                .FirstOrDefaultAsync(x => x.CaseId == caseId, ct);

            if (aiResult == null)
                throw new BadRequestException("No AI prediction exists for this case yet.");

            // 3) Cached LLM answer
            if (!string.IsNullOrEmpty(aiResult.ExplanationText))
            {
                return new ExplanationResponse
                {
                    Explanation = aiResult.ExplanationText,
                    Source = aiResult.ExplanationSource ?? SourceLlm,
                    Model = aiResult.ExplanationModel
                };
            }

            var facts = ExplanationFacts.From(aiResult.PredictionResult, aiResult.ProbabilitiesJson);

            // 4) LLM, only when enabled and there are numbers to check its answer against
            if (_options.Enabled && facts.HasNumbers)
            {
                var llmAnswer = await TryLlmAsync(caseId, facts, ct);
                if (llmAnswer != null)
                {
                    aiResult.ExplanationText = llmAnswer.Explanation;
                    aiResult.ExplanationSource = llmAnswer.Source;
                    aiResult.ExplanationModel = llmAnswer.Model;
                    _uow.Repo<AiResult>().Update(aiResult);
                    await _uow.SaveChangesAsync(ct);
                    return llmAnswer;
                }
            }

            // 5) Template (not cached)
            return new ExplanationResponse
            {
                Explanation = ExplanationTemplate.Build(facts),
                Source = SourceTemplate,
                Model = null
            };
        }

        private async Task<ExplanationResponse?> TryLlmAsync(Guid caseId, ExplanationFacts facts, CancellationToken ct)
        {
            try
            {
                var reply = await _llm.CompleteAsync(ExplanationPrompt.Build(facts), ct);

                var text = ExplanationValidator.TryAccept(reply.Content, facts, out var reason);
                if (text == null)
                {
                    _logger.LogWarning(
                        "LLM explanation rejected for case {CaseId} (model {Model}): {Reason}. Answer: {Answer}",
                        caseId, reply.Model, reason, Truncate(reply.Content, 500));
                    return null;
                }

                return new ExplanationResponse
                {
                    // The LLM writes only the summary. The confidence note and the
                    // disclaimer are always added here, never trusted to the model.
                    Explanation = $"{text} {ExplanationTemplate.ConfidenceNote(facts)} {ExplanationTemplate.Disclaimer}",
                    Source = SourceLlm,
                    Model = reply.Model
                };
            }
            catch (LlmClientException ex)
            {
                _logger.LogWarning(
                    "LLM explanation failed for case {CaseId}, using template: {Reason}",
                    caseId, ex.Message);
                return null;
            }
        }

        private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "...";
    }
}
