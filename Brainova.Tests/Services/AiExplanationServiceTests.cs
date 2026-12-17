using System.Text.Json;
using Brainova.BLL.DTOs.Llm;
using Brainova.BLL.Exceptions;
using Brainova.BLL.Options;
using Brainova.BLL.Services.Classes;
using Brainova.BLL.Services.Interface;
using Brainova.DAL.Enums;
using Brainova.DAL.Modles;
using Brainova.DAL.Repositories.Interface;
using Brainova.Tests.TestSupport;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace Brainova.Tests.Services
{
    /// <summary>
    /// AiExplanationService.ExplainAsync = load the case (ownership check) →
    /// load its saved AI result → turn the class + probabilities into a few
    /// plain sentences for a student.
    ///
    /// LLM off (default here): fixed template. LLM on: the LLM writes the text,
    /// the service checks it, and anything wrong falls back to the template.
    /// ILlmClient is mocked, so no real LLM is called.
    /// Probabilities are stored in the classifier's class order:
    /// glioma, meningioma, notumor, pituitary.
    /// </summary>
    public class AiExplanationServiceTests
    {
        private const string StudentId = "stu-1";
        private const string Disclaimer = "AI-assisted result for learning; not a medical diagnosis.";

        private readonly Mock<IUnitOfWork> _uow = new();
        private readonly Mock<ILlmClient> _llm = new();
        private readonly CapturingLogger<AiExplanationService> _logger = new();
        private readonly LlmOptions _options = new() { Enabled = false };

        // Built on each use, so a test can flip _options.Enabled first.
        private AiExplanationService Sut =>
            new(_uow.Object, _llm.Object, MsOptions.Create(_options), _logger);

        // ---------------------------------------------------------------------
        // Access + preconditions
        // ---------------------------------------------------------------------

        [Fact]
        public async Task ExplainAsync_WhenCaseDoesNotExist_ThrowsNotFound()
        {
            _uow.SetupRepo(new List<MriCase>());
            _uow.SetupRepo(new List<AiResult>());

            var act = () => Sut.ExplainAsync(StudentId, Guid.NewGuid());

            await act.Should().ThrowAsync<NotFoundException>().WithMessage("Case not found.");
        }

        // Same rule as PredictAsync: another student's case looks "not found",
        // even when it already has an AI result.
        [Fact]
        public async Task ExplainAsync_WhenCaseBelongsToAnotherStudent_ThrowsNotFound()
        {
            var mriCase = MakeCase(studentId: "someone-else");
            _uow.SetupRepo(new List<MriCase> { mriCase });
            _uow.SetupRepo(new List<AiResult> { MakeResult(mriCase.Id, "glioma", 0.94f, 0.04f, 0.01f, 0.01f) });

            var act = () => Sut.ExplainAsync(StudentId, mriCase.Id);

            await act.Should().ThrowAsync<NotFoundException>().WithMessage("Case not found.");
        }

        [Fact]
        public async Task ExplainAsync_WhenCaseHasNoPredictionYet_ThrowsBadRequest()
        {
            var mriCase = MakeCase();
            _uow.SetupRepo(new List<MriCase> { mriCase });
            _uow.SetupRepo(new List<AiResult>());

            var act = () => Sut.ExplainAsync(StudentId, mriCase.Id);

            await act.Should().ThrowAsync<BadRequestException>()
                     .WithMessage("No AI prediction exists for this case yet.");
        }

        // ---------------------------------------------------------------------
        // Template content
        // ---------------------------------------------------------------------

        [Theory]
        [InlineData("glioma", "glioma", new[] { 0.94f, 0.04f, 0.01f, 0.01f }, "94%")]
        [InlineData("meningioma", "meningioma", new[] { 0.10f, 0.85f, 0.03f, 0.02f }, "85%")]
        [InlineData("notumor", "no tumor", new[] { 0.01f, 0.02f, 0.96f, 0.01f }, "96%")]
        [InlineData("pituitary", "pituitary", new[] { 0.05f, 0.05f, 0.10f, 0.80f }, "80%")]
        public async Task ExplainAsync_ForEveryClass_NamesTheClassAndConfidence(
            string label, string displayName, float[] probs, string expectedPercent)
        {
            var mriCase = ArrangeCaseWithResult(label, probs);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Explanation.Should().Contain($"The model predicted {displayName} with {expectedPercent} confidence.");
            result.Source.Should().Be("template");
            result.Model.Should().BeNull();
        }

        [Fact]
        public async Task ExplainAsync_ForNoTumor_NeverShowsTheRawLabel()
        {
            var mriCase = ArrangeCaseWithResult("notumor", 0.01f, 0.02f, 0.96f, 0.01f);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Explanation.Should().NotContain("notumor");
        }

        [Fact]
        public async Task ExplainAsync_NamesTheRunnerUpClass()
        {
            var mriCase = ArrangeCaseWithResult("glioma", 0.70f, 0.05f, 0.03f, 0.22f);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Explanation.Should().Contain("The next most likely class was pituitary at 22%.");
        }

        [Fact]
        public async Task ExplainAsync_WhenRunnerUpRoundsToZero_SaysUnderOnePercent()
        {
            var mriCase = ArrangeCaseWithResult("glioma", 0.994f, 0.003f, 0.002f, 0.001f);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Explanation.Should().Contain("The next most likely class was meningioma at under 1%.");
        }

        [Theory]
        [InlineData(0.95f, "This is a high-confidence result.")]
        [InlineData(0.75f, "This is a moderate-confidence result.")]
        [InlineData(0.45f, "This is a low-confidence result")]
        public async Task ExplainAsync_DescribesTheConfidenceLevel(float top, string expected)
        {
            var rest = (1f - top) / 3f;
            var mriCase = ArrangeCaseWithResult("glioma", top, rest, rest, rest);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Explanation.Should().Contain(expected);
        }

        [Fact]
        public async Task ExplainAsync_AlwaysEndsWithTheDisclaimer()
        {
            var mriCase = ArrangeCaseWithResult("meningioma", 0.10f, 0.85f, 0.03f, 0.02f);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Explanation.Should().EndWith(Disclaimer);
        }

        // Old or broken rows must still get an answer: name the class, skip the numbers.
        [Theory]
        [InlineData("")]
        [InlineData("not json")]
        [InlineData("[0.5, 0.5]")]
        public async Task ExplainAsync_WhenProbabilitiesAreUnusable_StillNamesTheClass(string probabilitiesJson)
        {
            var mriCase = MakeCase();
            _uow.SetupRepo(new List<MriCase> { mriCase });
            _uow.SetupRepo(new List<AiResult>
            {
                new() { CaseId = mriCase.Id, PredictionResult = "glioma", ProbabilitiesJson = probabilitiesJson }
            });

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Explanation.Should().StartWith("The model predicted glioma.");
            result.Explanation.Should().NotContain("%");
            result.Explanation.Should().EndWith(Disclaimer);
        }

        // Template answers are never cached, so a later LLM run can fill them.
        [Fact]
        public async Task ExplainAsync_DoesNotSaveAnything()
        {
            var mriCase = ArrangeCaseWithResult("glioma", 0.94f, 0.04f, 0.01f, 0.01f);

            await Sut.ExplainAsync(StudentId, mriCase.Id);

            _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task ExplainAsync_WhenLlmDisabled_NeverCallsTheLlm()
        {
            var mriCase = ArrangeCaseWithResult("glioma", 0.94f, 0.04f, 0.01f, 0.01f);

            await Sut.ExplainAsync(StudentId, mriCase.Id);

            VerifyLlmNeverCalled();
        }

        // ---------------------------------------------------------------------
        // Cache
        // ---------------------------------------------------------------------

        [Fact]
        public async Task ExplainAsync_WhenExplanationIsCached_ReturnsItWithoutCallingTheLlm()
        {
            _options.Enabled = true;
            var (mriCase, aiResult, _) = ArrangeGlioma();
            aiResult.ExplanationText = "Cached text.";
            aiResult.ExplanationSource = "llm";
            aiResult.ExplanationModel = "qwen3:4b";

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Explanation.Should().Be("Cached text.");
            result.Source.Should().Be("llm");
            result.Model.Should().Be("qwen3:4b");
            VerifyLlmNeverCalled();
            _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        // ---------------------------------------------------------------------
        // LLM: accepted answers
        // ---------------------------------------------------------------------

        [Fact]
        public async Task ExplainAsync_WhenLlmAnswersWell_ReturnsLlmTextWithDisclaimer()
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmReturns(GoodSummary, GoodNote);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Explanation.Should().Be($"{GoodSummary} {GoodNote} {Disclaimer}");
            result.Source.Should().Be("llm");
            result.Model.Should().Be("qwen3:4b");
        }

        [Fact]
        public async Task ExplainAsync_WhenLlmAnswersWell_CachesTheAnswerOnTheAiResult()
        {
            _options.Enabled = true;
            var (mriCase, aiResult, aiRepo) = ArrangeGlioma();
            LlmReturns(GoodSummary, GoodNote);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            aiResult.ExplanationText.Should().Be(result.Explanation);
            aiResult.ExplanationSource.Should().Be("llm");
            aiResult.ExplanationModel.Should().Be("qwen3:4b");
            aiRepo.Verify(r => r.Update(aiResult), Times.Once);
            _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }

        // Rounding and format differences of the same input numbers are fine.
        [Theory]
        [InlineData("The model predicted glioma with 94.0% confidence; meningioma followed at 4%.")]
        [InlineData("The model predicted glioma with a probability of 0.94, ahead of meningioma.")]
        [InlineData("Of the 4 classes, the model chose glioma at 94%.")]
        public async Task ExplainAsync_AcceptsInputNumbersInOtherFormats(string summary)
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmReturns(summary, GoodNote);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Source.Should().Be("llm");
        }

        // Only the whole word "certain(ly)" is banned; honest wording stays allowed.
        [Theory]
        [InlineData("This is a high score, but it does not represent medical certainty.")]
        [InlineData("With high confidence, the classifier is less uncertain here than for a close call.")]
        public async Task ExplainAsync_AllowsCertaintyAndUncertain(string note)
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmReturns(GoodSummary, note);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Source.Should().Be("llm");
        }

        // Some models wrap JSON in a markdown code fence even when asked not to.
        [Fact]
        public async Task ExplainAsync_AcceptsJsonInsideACodeFence()
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmReturnsRaw("```json\n" + ReplyJson(GoodSummary, GoodNote) + "\n```");

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Source.Should().Be("llm");
        }

        [Fact]
        public async Task ExplainAsync_AddsMissingFinalFullStops()
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmReturns("The model predicted glioma at 94%", "That is a high score");

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Explanation.Should().Be($"The model predicted glioma at 94%. That is a high score. {Disclaimer}");
        }

        // ---------------------------------------------------------------------
        // LLM: what it is told
        // ---------------------------------------------------------------------

        [Fact]
        public async Task ExplainAsync_SendsOnlyTheNumbers_WithReadableClassNames()
        {
            _options.Enabled = true;
            var mriCase = ArrangeCaseWithResult("notumor", 0.01f, 0.03f, 0.95f, 0.01f);
            LlmRequest? sent = null;
            _llm.Setup(l => l.CompleteAsync(It.IsAny<LlmRequest>(), It.IsAny<CancellationToken>()))
                .Callback<LlmRequest, CancellationToken>((r, _) => sent = r)
                .ReturnsAsync(new LlmReply(ReplyJson("The model predicted no tumor at 95%.", GoodNote), "qwen3:4b"));

            await Sut.ExplainAsync(StudentId, mriCase.Id);

            sent.Should().NotBeNull();
            sent!.UserPrompt.Should().Contain("\"prediction\":\"no tumor\"")
                 .And.Contain("\"confidence_pct\":95")
                 .And.Contain("\"runner_up\":{\"class\":\"meningioma\",\"pct\":3}")
                 .And.NotContain("notumor");
            sent.SystemPrompt.Should().Contain("Do not give medical advice");
            sent.JsonSchema["required"]!.AsArray().Select(n => n!.GetValue<string>())
                .Should().BeEquivalentTo("summary", "confidence_note");
        }

        // Rounded to a whole 100%, Qwen3 4B kept writing "101% confidence" and
        // "certain". One decimal (99.7) keeps it honest.
        [Fact]
        public async Task ExplainAsync_SendsPercentagesWithOneDecimal()
        {
            _options.Enabled = true;
            var mriCase = ArrangeCaseWithResult("meningioma", 0.0f, 0.997f, 0.0f, 0.003f);
            LlmRequest? sent = null;
            _llm.Setup(l => l.CompleteAsync(It.IsAny<LlmRequest>(), It.IsAny<CancellationToken>()))
                .Callback<LlmRequest, CancellationToken>((r, _) => sent = r)
                .ReturnsAsync(new LlmReply(ReplyJson("The model predicted meningioma at 99.7%.", GoodNote), "qwen3:4b"));

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            sent!.UserPrompt.Should().Contain("\"confidence_pct\":99.7")
                 .And.Contain("\"runner_up\":{\"class\":\"pituitary\",\"pct\":0.3}");
            result.Source.Should().Be("llm");
        }

        // Fewer numbers in the note = fewer chances to invent one.
        [Fact]
        public async Task ExplainAsync_TellsTheLlmToKeepNumbersOutOfTheConfidenceNote()
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmRequest? sent = null;
            _llm.Setup(l => l.CompleteAsync(It.IsAny<LlmRequest>(), It.IsAny<CancellationToken>()))
                .Callback<LlmRequest, CancellationToken>((r, _) => sent = r)
                .ReturnsAsync(new LlmReply(ReplyJson(GoodSummary, GoodNote), "qwen3:4b"));

            await Sut.ExplainAsync(StudentId, mriCase.Id);

            sent!.SystemPrompt.Should().Contain("\"confidence_note\": 1 sentence, with no numbers")
                 .And.Contain("never certainty")
                 // The validator bans "certain"; telling the model too took Qwen3 4B
                 // from 18/32 to 30/32 accepted answers.
                 .And.Contain("do not use the word \"certain\"");
        }

        // Left to judge the score itself, gpt-oss-20b called a 48% vs 41% near-tie
        // "fairly sure". It gets the same level the template uses and only rewords it.
        [Theory]
        [InlineData(0.95f, "high")]
        [InlineData(0.90f, "high")]
        [InlineData(0.75f, "moderate")]
        [InlineData(0.60f, "moderate")]
        [InlineData(0.48f, "low")]
        public async Task ExplainAsync_SendsTheConfidenceLevel(float top, string level)
        {
            _options.Enabled = true;
            var mriCase = ArrangeCaseWithResult("glioma", top, 1 - top, 0f, 0f);
            LlmRequest? sent = null;
            _llm.Setup(l => l.CompleteAsync(It.IsAny<LlmRequest>(), It.IsAny<CancellationToken>()))
                .Callback<LlmRequest, CancellationToken>((r, _) => sent = r)
                .ReturnsAsync(new LlmReply(ReplyJson(GoodSummary, GoodNote), "qwen3:4b"));

            await Sut.ExplainAsync(StudentId, mriCase.Id);

            sent!.UserPrompt.Should().Contain($"\"confidence_level\":\"{level}\"");
        }

        [Fact]
        public async Task ExplainAsync_TellsTheLlmToUseTheGivenLevel_AndNotToSayDiagnosis()
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmRequest? sent = null;
            _llm.Setup(l => l.CompleteAsync(It.IsAny<LlmRequest>(), It.IsAny<CancellationToken>()))
                .Callback<LlmRequest, CancellationToken>((r, _) => sent = r)
                .ReturnsAsync(new LlmReply(ReplyJson(GoodSummary, GoodNote), "qwen3:4b"));

            await Sut.ExplainAsync(StudentId, mriCase.Id);

            sent!.SystemPrompt.Should().Contain("exactly what confidence_level says")
                 .And.Contain("do not use the word \"diagnosis\"");
        }

        // The level word may be inflected ("highly", "moderately"); any wording
        // works as long as it matches the given level.
        [Theory]
        [InlineData(0.94f, 0.04f, "The model is highly confident in this prediction.")]
        [InlineData(0.75f, 0.20f, "This is moderate confidence, so other classes stay plausible.")]
        [InlineData(0.75f, 0.20f, "The model is moderately confident here.")]
        [InlineData(0.48f, 0.41f, "Confidence is low and the scores are close, so compare the classes carefully.")]
        public async Task ExplainAsync_AcceptsANoteThatMatchesTheLevel(float top, float runnerUp, string note)
        {
            _options.Enabled = true;
            var mriCase = ArrangeCaseWithResult("glioma", top, runnerUp, 1 - top - runnerUp, 0f);
            var pct = (int)Math.Round(top * 100);
            LlmReturns($"The model predicted glioma with {pct}% confidence.", note);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Source.Should().Be("llm");
        }

        // The exact failure seen with gpt-oss-20b on a near-tie.
        [Fact]
        public async Task ExplainAsync_WhenNoteOverstatesALowLevel_FallsBackToTemplate()
        {
            _options.Enabled = true;
            var mriCase = ArrangeCaseWithResult("glioma", 0.48f, 0.41f, 0.06f, 0.05f);
            LlmReturns("The classifier predicts glioma with 48% confidence, with meningioma at 41%.",
                       "This confidence level indicates that the model is fairly sure of its prediction.");

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Source.Should().Be("template");
            result.Explanation.Should().Contain("low-confidence");
        }

        // ---------------------------------------------------------------------
        // LLM: rejected answers → template, nothing cached
        // ---------------------------------------------------------------------

        [Theory]
        // not usable JSON
        [InlineData(null, null, "not json")]
        [InlineData(null, null, "{}")]
        [InlineData(null, null, "{\"summary\":\"The model predicted glioma at 94%.\"}")]
        [InlineData("", "High confidence.", null)]
        // does not name the predicted class
        [InlineData("The model is very sure about this scan at 94%.", "High confidence.", null)]
        // a number that is not in the input
        [InlineData("The model predicted glioma with 87% confidence.", "High confidence.", null)]
        [InlineData("The model predicted glioma at 94%, which is above the usual 80% threshold.", "High confidence.", null)]
        // medical advice / prognosis
        [InlineData("The model predicted glioma at 94%.", "High confidence; treatment usually starts with surgery.", null)]
        [InlineData("The model predicted glioma at 94%.", "High confidence, but the prognosis depends on grade.", null)]
        [InlineData("The model predicted glioma at 94%.", "High confidence, so you should consult an oncologist.", null)]
        // invented location (it has no location data)
        [InlineData("The model predicted glioma at 94%, located in the frontal lobe.", "High confidence.", null)]
        // overclaiming: a classifier score is never "certain"
        [InlineData("The model predicted glioma at 94%.", "With high confidence, the classifier is certain the scan shows glioma.", null)]
        [InlineData("The model predicted glioma at 94%.", "High confidence: it is certainly glioma.", null)]
        [InlineData("The model predicted glioma at 94%.", "Certain, as the confidence is high.", null)]
        // "diagnosis" turns a learning aid into a clinical claim
        [InlineData("The model predicted glioma at 94%.", "High confidence, but not a definitive diagnosis.", null)]
        [InlineData("The model predicted glioma at 94%.", "With high confidence, it helps diagnose glioma.", null)]
        // the note must call a 94% result "high", and nothing else
        [InlineData("The model predicted glioma at 94%.", "A score this strong means the model saw clear glioma-like patterns.", null)]
        [InlineData("The model predicted glioma at 94%.", "This is a low-confidence result.", null)]
        [InlineData("The model predicted glioma at 94%.", "This is a moderately confident result.", null)]
        [InlineData("The model predicted glioma at 94%.", "Confidence is high, not low.", null)]
        public async Task ExplainAsync_WhenLlmAnswerFailsAnyCheck_FallsBackToTemplate(
            string? summary, string? note, string? raw)
        {
            _options.Enabled = true;
            var (mriCase, aiResult, _) = ArrangeGlioma();
            if (raw != null) LlmReturnsRaw(raw);
            else LlmReturns(summary!, note!);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            AssertTemplateFallback(result, aiResult);
        }

        [Fact]
        public async Task ExplainAsync_WhenLlmAnswerIsTooLong_FallsBackToTemplate()
        {
            _options.Enabled = true;
            var (mriCase, aiResult, _) = ArrangeGlioma();
            LlmReturns("The model predicted glioma at 94%. " + string.Concat(Enumerable.Repeat("It is glioma. ", 40)), GoodNote);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            AssertTemplateFallback(result, aiResult);
        }

        [Fact]
        public async Task ExplainAsync_WhenLlmFails_FallsBackToTemplate_AndLogsAWarning()
        {
            _options.Enabled = true;
            var (mriCase, aiResult, _) = ArrangeGlioma();
            _llm.Setup(l => l.CompleteAsync(It.IsAny<LlmRequest>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new LlmClientException("LLM did not answer within 20s."));

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            AssertTemplateFallback(result, aiResult);
            _logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("20s"));
        }

        [Fact]
        public async Task ExplainAsync_WhenLlmAnswerIsRejected_LogsWhy()
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmReturns("The model predicted glioma with 87% confidence.", GoodNote);

            await Sut.ExplainAsync(StudentId, mriCase.Id);

            _logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("87"));
        }

        // The rejected text itself is logged, so a bad answer can be diagnosed from the log alone.
        [Fact]
        public async Task ExplainAsync_WhenLlmAnswerIsRejected_LogsTheRejectedText()
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmReturns(GoodSummary, "This 101% confidence level means it is certain.");

            await Sut.ExplainAsync(StudentId, mriCase.Id);

            _logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning
                                               && e.Message.Contains("This 101% confidence level"));
        }

        // No numbers to check against → do not even ask the LLM.
        [Fact]
        public async Task ExplainAsync_WhenProbabilitiesAreUnusable_UsesTemplateWithoutCallingTheLlm()
        {
            _options.Enabled = true;
            var mriCase = MakeCase();
            _uow.SetupRepo(new List<MriCase> { mriCase });
            _uow.SetupRepo(new List<AiResult>
            {
                new() { CaseId = mriCase.Id, PredictionResult = "glioma", ProbabilitiesJson = "not json" }
            });

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Source.Should().Be("template");
            VerifyLlmNeverCalled();
        }

        // The student left: stop, do not answer with a fallback, do not save.
        [Fact]
        public async Task ExplainAsync_WhenCallerCancels_DoesNotFallBack()
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            _llm.Setup(l => l.CompleteAsync(It.IsAny<LlmRequest>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException());

            var act = () => Sut.ExplainAsync(StudentId, mriCase.Id);

            await act.Should().ThrowAsync<OperationCanceledException>();
            _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        // ---------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------

        private const string GoodSummary =
            "The model predicted glioma with 94% confidence, and meningioma was a distant second at 4%.";
        private const string GoodNote =
            "A score this high means the model saw strong glioma-like patterns in this scan.";

        // glioma 94%, runner-up meningioma 4%
        private (MriCase, AiResult, Mock<Brainova.DAL.Repositories.Interface.IGenericRepository<AiResult>>) ArrangeGlioma()
        {
            var mriCase = MakeCase();
            var aiResult = MakeResult(mriCase.Id, "glioma", 0.94f, 0.04f, 0.01f, 0.01f);
            _uow.SetupRepo(new List<MriCase> { mriCase });
            var aiRepo = _uow.SetupRepo(new List<AiResult> { aiResult });
            return (mriCase, aiResult, aiRepo);
        }

        private static string ReplyJson(string summary, string note)
            => JsonSerializer.Serialize(new { summary, confidence_note = note });

        private void LlmReturns(string summary, string note) => LlmReturnsRaw(ReplyJson(summary, note));

        private void LlmReturnsRaw(string content)
            => _llm.Setup(l => l.CompleteAsync(It.IsAny<LlmRequest>(), It.IsAny<CancellationToken>()))
                   .ReturnsAsync(new LlmReply(content, "qwen3:4b"));

        private void VerifyLlmNeverCalled()
            => _llm.Verify(l => l.CompleteAsync(It.IsAny<LlmRequest>(), It.IsAny<CancellationToken>()), Times.Never);

        private void AssertTemplateFallback(Brainova.BLL.DTOs.Response.ExplanationResponse result, AiResult aiResult)
        {
            result.Source.Should().Be("template");
            result.Model.Should().BeNull();
            result.Explanation.Should().StartWith("The model predicted glioma with 94% confidence.");
            aiResult.ExplanationText.Should().BeNull();
            _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }

        private MriCase ArrangeCaseWithResult(string label, params float[] probs)
        {
            var mriCase = MakeCase();
            _uow.SetupRepo(new List<MriCase> { mriCase });
            _uow.SetupRepo(new List<AiResult> { MakeResult(mriCase.Id, label, probs) });
            return mriCase;
        }

        private static MriCase MakeCase(string studentId = StudentId)
            => new()
            {
                Id = Guid.NewGuid(),
                StudentId = studentId,
                StoredFileName = "scan.jpg",
                Status = CaseStatus.Predicted
            };

        private static AiResult MakeResult(Guid caseId, string label, params float[] probs)
            => new()
            {
                CaseId = caseId,
                PredictionResult = label,
                ProbabilitiesJson = System.Text.Json.JsonSerializer.Serialize(probs),
                GradcamFileName = "cam.jpg"
            };
    }
}
