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

        // A classifier score is never exactly 100%: 99.7% must not round up to it.
        [Theory]
        [InlineData(new[] { 0.997f, 0.002f, 0.0005f, 0.0005f })]
        [InlineData(new[] { 1f, 3.2e-15f, 0f, 0f })]
        public async Task ExplainAsync_WhenTopRoundsTo100_SaysOver99Percent(float[] probs)
        {
            var mriCase = ArrangeCaseWithResult("glioma", probs);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Explanation.Should().Contain("The model predicted glioma with over 99% confidence.")
                  .And.NotContain("100%");
        }

        // Each level tells the student what to do next, not just its name.
        [Theory]
        [InlineData(new[] { 0.95f, 0.03f, 0.01f, 0.01f },
            "This is a high-confidence result, but a score is not proof, so still check the scan yourself.")]
        [InlineData(new[] { 0.75f, 0.20f, 0.03f, 0.02f },
            "This is a moderate-confidence result, so compare the scan against meningioma as well.")]
        [InlineData(new[] { 0.48f, 0.06f, 0.05f, 0.41f },
            "This is a low-confidence result: no class clearly stands out, so compare the scan against both glioma and pituitary.")]
        public async Task ExplainAsync_DescribesTheConfidenceLevel(float[] probs, string expected)
        {
            var mriCase = ArrangeCaseWithResult("glioma", probs);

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

        // The LLM writes the summary only. The confidence note and the disclaimer
        // always come from code: an LLM-written note failed the level check 12/12
        // times on moderate and low results.
        [Fact]
        public async Task ExplainAsync_WhenLlmAnswersWell_ReturnsLlmSummary_ThenTheTemplateNote_ThenTheDisclaimer()
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmReturns(GoodSummary);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Explanation.Should().Be($"{GoodSummary} {HighNote} {Disclaimer}");
            result.Source.Should().Be("llm");
            result.Model.Should().Be("qwen3:4b");
        }

        // The real scan that fell back to the template: pituitary 64%, glioma 31%.
        [Fact]
        public async Task ExplainAsync_ForAModerateResult_AddsTheModerateNoteNamingTheRunnerUp()
        {
            _options.Enabled = true;
            var mriCase = ArrangeCaseWithResult("pituitary", 0.31f, 0.03f, 0.02f, 0.64f);
            LlmReturns("The classifier predicts pituitary with 64% confidence, while glioma is the runner-up at 31%.");

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Source.Should().Be("llm");
            result.Explanation.Should().Be(
                "The classifier predicts pituitary with 64% confidence, while glioma is the runner-up at 31%. " +
                "This is a moderate-confidence result, so compare the scan against glioma as well. " +
                Disclaimer);
        }

        // A model that ignores the schema and adds its own note: the note is never shown.
        [Fact]
        public async Task ExplainAsync_IgnoresAConfidenceNoteFromTheLlm()
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmReturnsRaw(JsonSerializer.Serialize(new { summary = GoodSummary, confidence_note = "Fairly sure." }));

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Source.Should().Be("llm");
            result.Explanation.Should().Be($"{GoodSummary} {HighNote} {Disclaimer}");
        }

        // The summary does not have to name the level, but if it does, it must
        // be the real one; the note after it says the level too.
        [Fact]
        public async Task ExplainAsync_AcceptsASummaryThatNamesTheRightLevel()
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmReturns("The model predicted glioma with a high 94% confidence.");

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Source.Should().Be("llm");
        }

        [Fact]
        public async Task ExplainAsync_WhenSummaryCallsAModerateResultHigh_FallsBackToTemplate()
        {
            _options.Enabled = true;
            var mriCase = ArrangeCaseWithResult("pituitary", 0.31f, 0.03f, 0.02f, 0.64f);
            LlmReturns("The classifier predicts pituitary with high confidence (64%), ahead of glioma at 31%.");

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Source.Should().Be("template");
            result.Explanation.Should().Contain("moderate-confidence");
        }

        [Fact]
        public async Task ExplainAsync_WhenLlmAnswersWell_CachesTheAnswerOnTheAiResult()
        {
            _options.Enabled = true;
            var (mriCase, aiResult, aiRepo) = ArrangeGlioma();
            LlmReturns(GoodSummary);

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
            LlmReturns(summary);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Source.Should().Be("llm");
        }

        // Only the whole word "certain(ly)" is banned; honest wording stays allowed.
        [Theory]
        [InlineData("The model predicted glioma at 94%, which does not represent medical certainty.")]
        [InlineData("The model predicted glioma at 94%, so it is less uncertain here than for a close call.")]
        public async Task ExplainAsync_AllowsCertaintyAndUncertain(string summary)
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmReturns(summary);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Source.Should().Be("llm");
        }

        // Some models wrap JSON in a markdown code fence even when asked not to.
        [Fact]
        public async Task ExplainAsync_AcceptsJsonInsideACodeFence()
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmReturnsRaw("```json\n" + ReplyJson(GoodSummary) + "\n```");

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Source.Should().Be("llm");
        }

        [Fact]
        public async Task ExplainAsync_AddsMissingFinalFullStops()
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmReturns("The model predicted glioma at 94%");

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Explanation.Should().Be($"The model predicted glioma at 94%. {HighNote} {Disclaimer}");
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
                .ReturnsAsync(new LlmReply(ReplyJson("The model predicted no tumor at 95%."), "qwen3:4b"));

            await Sut.ExplainAsync(StudentId, mriCase.Id);

            sent.Should().NotBeNull();
            sent!.UserPrompt.Should().Contain("\"prediction\":\"no tumor\"")
                 .And.Contain("\"confidence_pct\":95")
                 .And.Contain("\"runner_up\":{\"class\":\"meningioma\",\"pct\":3}")
                 .And.NotContain("notumor");
            sent.SystemPrompt.Should().Contain("Do not give medical advice");
            sent.JsonSchema["required"]!.AsArray().Select(n => n!.GetValue<string>())
                .Should().BeEquivalentTo("summary");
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
                .ReturnsAsync(new LlmReply(ReplyJson("The model predicted meningioma at 99.7%."), "qwen3:4b"));

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            sent!.UserPrompt.Should().Contain("\"confidence_pct\":99.7")
                 .And.Contain("\"runner_up\":{\"class\":\"pituitary\",\"pct\":0.3}");
            result.Source.Should().Be("llm");
        }

        // Sent as 100.0 / 0.0, gpt-oss-20b wrote "100% confidence ... at 0%".
        // At the extremes the LLM gets text instead of a rounded number.
        [Fact]
        public async Task ExplainAsync_WhenScoresRoundTo100And0_SendsOverAndUnderInstead()
        {
            _options.Enabled = true;
            var mriCase = ArrangeCaseWithResult("glioma", 1f, 3.2e-15f, 0f, 0f);
            LlmRequest? sent = null;
            _llm.Setup(l => l.CompleteAsync(It.IsAny<LlmRequest>(), It.IsAny<CancellationToken>()))
                .Callback<LlmRequest, CancellationToken>((r, _) => sent = r)
                .ReturnsAsync(new LlmReply(ReplyJson("The model predicted glioma with over 99.9% confidence."), "qwen3:4b"));

            await Sut.ExplainAsync(StudentId, mriCase.Id);

            sent!.UserPrompt.Should().Contain("\"confidence_pct\":\"over 99.9\"")
                 .And.Contain("\"runner_up\":{\"class\":\"meningioma\",\"pct\":\"under 0.1\"}");
            sent.SystemPrompt.Should().Contain("never write 100% or 0%");
        }

        [Fact]
        public async Task ExplainAsync_AcceptsOverAndUnderWording()
        {
            _options.Enabled = true;
            var mriCase = ArrangeCaseWithResult("glioma", 1f, 3.2e-15f, 0f, 0f);
            LlmReturns("The model predicted glioma with over 99.9% confidence, and meningioma was under 0.1%.");

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Source.Should().Be("llm");
        }

        // Rejected even when the real score rounds to it: a classifier score is
        // never certainty, and "0%" says a class was ruled out.
        [Theory]
        [InlineData("The model predicted glioma with 100% confidence.")]
        [InlineData("The model predicted glioma with 100.0% confidence.")]
        [InlineData("The model predicted glioma with 100 percent confidence.")]
        [InlineData("The model predicted glioma with over 99.9% confidence, and meningioma was 0%.")]
        [InlineData("The model predicted glioma with over 99.9% confidence, and meningioma was 0.0%.")]
        public async Task ExplainAsync_WhenSummarySays100Or0Percent_FallsBackToTemplate(string summary)
        {
            _options.Enabled = true;
            var mriCase = ArrangeCaseWithResult("glioma", 1f, 3.2e-15f, 0f, 0f);
            LlmReturns(summary);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Source.Should().Be("template");
        }

        // The LLM writes only the summary; the code adds the confidence note.
        [Fact]
        public async Task ExplainAsync_TellsTheLlmToWriteOnlyTheSummary()
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmRequest? sent = null;
            _llm.Setup(l => l.CompleteAsync(It.IsAny<LlmRequest>(), It.IsAny<CancellationToken>()))
                .Callback<LlmRequest, CancellationToken>((r, _) => sent = r)
                .ReturnsAsync(new LlmReply(ReplyJson(GoodSummary), "qwen3:4b"));

            await Sut.ExplainAsync(StudentId, mriCase.Id);

            sent!.SystemPrompt.Should().Contain("exactly one string field")
                 .And.Contain("Do not describe the confidence level in words")
                 .And.NotContain("confidence_note");
        }

        [Fact]
        public async Task ExplainAsync_TellsTheLlmNotToSayCertainOrDiagnosis()
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmRequest? sent = null;
            _llm.Setup(l => l.CompleteAsync(It.IsAny<LlmRequest>(), It.IsAny<CancellationToken>()))
                .Callback<LlmRequest, CancellationToken>((r, _) => sent = r)
                .ReturnsAsync(new LlmReply(ReplyJson(GoodSummary), "qwen3:4b"));

            await Sut.ExplainAsync(StudentId, mriCase.Id);

            sent!.SystemPrompt.Should().Contain("never certainty")
                 // The validator bans "certain"; telling the model too took Qwen3 4B
                 // from 18/32 to 30/32 accepted answers.
                 .And.Contain("do not use the word \"certain\"")
                 .And.Contain("do not use the word \"diagnosis\"");
        }

        // Left to judge the score itself, gpt-oss-20b called a 48% vs 41% near-tie
        // "fairly sure". It still gets the level, so any level word it uses matches.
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
                .ReturnsAsync(new LlmReply(ReplyJson(GoodSummary), "qwen3:4b"));

            await Sut.ExplainAsync(StudentId, mriCase.Id);

            sent!.UserPrompt.Should().Contain($"\"confidence_level\":\"{level}\"");
        }

        // The exact overclaim seen with gpt-oss-20b on a near-tie, now in the summary.
        [Fact]
        public async Task ExplainAsync_WhenSummaryCallsALowResultHigh_FallsBackToTemplate()
        {
            _options.Enabled = true;
            var mriCase = ArrangeCaseWithResult("glioma", 0.48f, 0.41f, 0.06f, 0.05f);
            LlmReturns("The classifier predicts glioma with high confidence at 48%, with meningioma at 41%.");

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            result.Source.Should().Be("template");
            result.Explanation.Should().Contain("low-confidence");
        }

        // ---------------------------------------------------------------------
        // LLM: rejected answers → template, nothing cached
        // ---------------------------------------------------------------------

        [Theory]
        [InlineData("not json")]
        [InlineData("{}")]
        [InlineData("{\"confidence_note\":\"High confidence.\"}")]
        [InlineData("{\"summary\":94}")]
        [InlineData("{\"summary\":\"  \"}")]
        public async Task ExplainAsync_WhenLlmReplyIsNotUsableJson_FallsBackToTemplate(string raw)
        {
            _options.Enabled = true;
            var (mriCase, aiResult, _) = ArrangeGlioma();
            LlmReturnsRaw(raw);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            AssertTemplateFallback(result, aiResult);
        }

        [Theory]
        // does not name the predicted class
        [InlineData("The model is very sure about this scan at 94%.")]
        // a number that is not in the input
        [InlineData("The model predicted glioma with 87% confidence.")]
        [InlineData("The model predicted glioma at 94%, which is above the usual 80% threshold.")]
        // medical advice / prognosis
        [InlineData("The model predicted glioma at 94%; treatment usually starts with surgery.")]
        [InlineData("The model predicted glioma at 94%, but the prognosis depends on grade.")]
        [InlineData("The model predicted glioma at 94%, so you should consult an oncologist.")]
        // invented location (it has no location data)
        [InlineData("The model predicted glioma at 94%, located in the frontal lobe.")]
        // overclaiming: a classifier score is never "certain"
        [InlineData("The model predicted glioma at 94%, so the classifier is certain.")]
        [InlineData("The model predicted glioma at 94%: it is certainly glioma.")]
        // "diagnosis" turns a learning aid into a clinical claim
        [InlineData("The model predicted glioma at 94%, but this is not a definitive diagnosis.")]
        [InlineData("The model's 94% score helps diagnose glioma.")]
        // a level word other than the real one (94% is "high")
        [InlineData("The model predicted glioma at 94%, a low-confidence result.")]
        [InlineData("The model is moderately confident in glioma at 94%.")]
        [InlineData("The model predicted glioma at 94%: high, not low.")]
        public async Task ExplainAsync_WhenLlmSummaryFailsAnyCheck_FallsBackToTemplate(string summary)
        {
            _options.Enabled = true;
            var (mriCase, aiResult, _) = ArrangeGlioma();
            LlmReturns(summary);

            var result = await Sut.ExplainAsync(StudentId, mriCase.Id);

            AssertTemplateFallback(result, aiResult);
        }

        [Fact]
        public async Task ExplainAsync_WhenLlmAnswerIsTooLong_FallsBackToTemplate()
        {
            _options.Enabled = true;
            var (mriCase, aiResult, _) = ArrangeGlioma();
            LlmReturns("The model predicted glioma at 94%. " + string.Concat(Enumerable.Repeat("It is glioma. ", 40)));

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
            LlmReturns("The model predicted glioma with 87% confidence.");

            await Sut.ExplainAsync(StudentId, mriCase.Id);

            _logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("87"));
        }

        // The rejected text itself is logged, so a bad answer can be diagnosed from the log alone.
        [Fact]
        public async Task ExplainAsync_WhenLlmAnswerIsRejected_LogsTheRejectedText()
        {
            _options.Enabled = true;
            var (mriCase, _, _) = ArrangeGlioma();
            LlmReturns("The model predicted glioma at 94%, so this 101% confidence level means it is certain.");

            await Sut.ExplainAsync(StudentId, mriCase.Id);

            _logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning
                                               && e.Message.Contains("this 101% confidence level"));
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
        // What the code adds after the summary for a high (>= 90%) result.
        private const string HighNote =
            "This is a high-confidence result, but a score is not proof, so still check the scan yourself.";

        // glioma 94%, runner-up meningioma 4%
        private (MriCase, AiResult, Mock<Brainova.DAL.Repositories.Interface.IGenericRepository<AiResult>>) ArrangeGlioma()
        {
            var mriCase = MakeCase();
            var aiResult = MakeResult(mriCase.Id, "glioma", 0.94f, 0.04f, 0.01f, 0.01f);
            _uow.SetupRepo(new List<MriCase> { mriCase });
            var aiRepo = _uow.SetupRepo(new List<AiResult> { aiResult });
            return (mriCase, aiResult, aiRepo);
        }

        private static string ReplyJson(string summary)
            => JsonSerializer.Serialize(new { summary });

        private void LlmReturns(string summary) => LlmReturnsRaw(ReplyJson(summary));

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
