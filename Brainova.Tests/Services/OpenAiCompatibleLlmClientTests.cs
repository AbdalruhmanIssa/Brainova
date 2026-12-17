using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Brainova.BLL.DTOs.Llm;
using Brainova.BLL.Exceptions;
using Brainova.BLL.Options;
using Brainova.BLL.Services.Classes;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Brainova.Tests.Services
{
    /// <summary>
    /// OpenAiCompatibleLlmClient = one POST to {BaseUrl}/chat/completions, the same
    /// request shape Ollama, vLLM, Groq and Gemini all accept.
    ///
    /// No real LLM is called: the HttpClient gets a fake HttpMessageHandler, the same
    /// trick AiTumorServiceTests uses for the Python API.
    /// </summary>
    public class OpenAiCompatibleLlmClientTests
    {
        private const string OkReply =
            "{\"model\":\"qwen3:4b\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"{\\\"summary\\\":\\\"hi\\\"}\"}}]}";

        private readonly Mock<IHttpClientFactory> _httpFactory = new();
        private readonly StubHandler _handler = new();

        public OpenAiCompatibleLlmClientTests()
        {
            _httpFactory.Setup(f => f.CreateClient("LlmClient")).Returns(() => new HttpClient(_handler));
        }

        // ---------------------------------------------------------------------
        // Request shape
        // ---------------------------------------------------------------------

        [Fact]
        public async Task CompleteAsync_PostsToChatCompletions_UnderTheBaseUrl()
        {
            _handler.Respond(HttpStatusCode.OK, OkReply);

            await MakeClient(o => o.BaseUrl = "http://localhost:11434/v1/").CompleteAsync(MakeRequest());

            _handler.LastMethod.Should().Be(HttpMethod.Post);
            _handler.LastUri!.ToString().Should().Be("http://localhost:11434/v1/chat/completions");
        }

        [Fact]
        public async Task CompleteAsync_SendsModelMessagesTemperatureAndTokenCap()
        {
            _handler.Respond(HttpStatusCode.OK, OkReply);

            await MakeClient().CompleteAsync(MakeRequest());

            var body = _handler.LastBody!;
            body["model"]!.GetValue<string>().Should().Be("qwen3:4b");
            body["temperature"]!.GetValue<double>().Should().Be(0.2);
            body["max_tokens"]!.GetValue<int>().Should().Be(200);

            var messages = body["messages"]!.AsArray();
            messages.Should().HaveCount(2);
            messages[0]!["role"]!.GetValue<string>().Should().Be("system");
            messages[0]!["content"]!.GetValue<string>().Should().Be("system text");
            messages[1]!["role"]!.GetValue<string>().Should().Be("user");
            messages[1]!["content"]!.GetValue<string>().Should().Be("user text");
        }

        [Fact]
        public async Task CompleteAsync_InJsonSchemaMode_SendsTheSchemaAsResponseFormat()
        {
            _handler.Respond(HttpStatusCode.OK, OkReply);

            await MakeClient(o => o.JsonMode = LlmJsonMode.JsonSchema).CompleteAsync(MakeRequest());

            var format = _handler.LastBody!["response_format"]!;
            format["type"]!.GetValue<string>().Should().Be("json_schema");
            format["json_schema"]!["name"]!.GetValue<string>().Should().Be("explanation");
            format["json_schema"]!["strict"]!.GetValue<bool>().Should().BeTrue();
            format["json_schema"]!["schema"]!["type"]!.GetValue<string>().Should().Be("object");
        }

        // For providers/models without json_schema support (e.g. some Groq models).
        [Fact]
        public async Task CompleteAsync_InJsonObjectMode_AsksForPlainJsonObject()
        {
            _handler.Respond(HttpStatusCode.OK, OkReply);

            await MakeClient(o => o.JsonMode = LlmJsonMode.JsonObject).CompleteAsync(MakeRequest());

            _handler.LastBody!["response_format"]!["type"]!.GetValue<string>().Should().Be("json_object");
        }

        [Fact]
        public async Task CompleteAsync_InNoneMode_SendsNoResponseFormat()
        {
            _handler.Respond(HttpStatusCode.OK, OkReply);

            await MakeClient(o => o.JsonMode = LlmJsonMode.None).CompleteAsync(MakeRequest());

            _handler.LastBody!.ContainsKey("response_format").Should().BeFalse();
        }

        // Qwen3 on vLLM: without this its "thinking" text eats the token cap.
        [Fact]
        public async Task CompleteAsync_WhenDisableThinking_SendsChatTemplateKwargs()
        {
            _handler.Respond(HttpStatusCode.OK, OkReply);

            await MakeClient(o => o.DisableThinking = true).CompleteAsync(MakeRequest());

            _handler.LastBody!["chat_template_kwargs"]!["enable_thinking"]!.GetValue<bool>().Should().BeFalse();
        }

        // Ollama ignores chat_template_kwargs and "/no_think"; it honours reasoning_effort.
        // Without it, Qwen3 thinks for the whole 200-token cap and the answer is empty.
        [Fact]
        public async Task CompleteAsync_WhenReasoningEffortSet_SendsIt()
        {
            _handler.Respond(HttpStatusCode.OK, OkReply);

            await MakeClient(o => o.ReasoningEffort = "none").CompleteAsync(MakeRequest());

            _handler.LastBody!["reasoning_effort"]!.GetValue<string>().Should().Be("none");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public async Task CompleteAsync_WhenReasoningEffortEmpty_DoesNotSendIt(string? effort)
        {
            _handler.Respond(HttpStatusCode.OK, OkReply);

            await MakeClient(o => o.ReasoningEffort = effort).CompleteAsync(MakeRequest());

            _handler.LastBody!.ContainsKey("reasoning_effort").Should().BeFalse();
        }

        // The prompt is the caller's: the client never edits it.
        [Fact]
        public async Task CompleteAsync_NeverChangesThePrompts()
        {
            _handler.Respond(HttpStatusCode.OK, OkReply);

            await MakeClient(o => { o.DisableThinking = true; o.ReasoningEffort = "none"; }).CompleteAsync(MakeRequest());

            _handler.LastBody!["messages"]![1]!["content"]!.GetValue<string>().Should().Be("user text");
        }

        // Hosted providers (Groq, Gemini) may reject unknown fields, so it is opt-in.
        [Fact]
        public async Task CompleteAsync_ByDefault_SendsNoChatTemplateKwargs()
        {
            _handler.Respond(HttpStatusCode.OK, OkReply);

            await MakeClient().CompleteAsync(MakeRequest());

            _handler.LastBody!.ContainsKey("chat_template_kwargs").Should().BeFalse();
        }

        [Fact]
        public async Task CompleteAsync_WhenApiKeySet_SendsBearerToken()
        {
            _handler.Respond(HttpStatusCode.OK, OkReply);

            await MakeClient(o => o.ApiKey = "test-key").CompleteAsync(MakeRequest());

            _handler.LastAuthorization.Should().Be("Bearer test-key");
        }

        [Fact]
        public async Task CompleteAsync_WhenNoApiKey_SendsNoAuthorizationHeader()
        {
            _handler.Respond(HttpStatusCode.OK, OkReply);

            await MakeClient().CompleteAsync(MakeRequest());

            _handler.LastAuthorization.Should().BeNull();
        }

        // ---------------------------------------------------------------------
        // Reply parsing
        // ---------------------------------------------------------------------

        [Fact]
        public async Task CompleteAsync_ReturnsContentAndTheModelTheServerReports()
        {
            _handler.Respond(HttpStatusCode.OK,
                "{\"model\":\"llama-3.1-8b-instant\",\"choices\":[{\"message\":{\"content\":\"hello\"}}]}");

            var reply = await MakeClient().CompleteAsync(MakeRequest());

            reply.Content.Should().Be("hello");
            reply.Model.Should().Be("llama-3.1-8b-instant");
        }

        [Fact]
        public async Task CompleteAsync_WhenServerOmitsModel_FallsBackToConfiguredModel()
        {
            _handler.Respond(HttpStatusCode.OK, "{\"choices\":[{\"message\":{\"content\":\"hello\"}}]}");

            var reply = await MakeClient().CompleteAsync(MakeRequest());

            reply.Model.Should().Be("qwen3:4b");
        }

        [Fact]
        public async Task CompleteAsync_StripsThinkBlocks()
        {
            _handler.Respond(HttpStatusCode.OK,
                "{\"choices\":[{\"message\":{\"content\":\"<think>\\nlet me see\\n</think>\\n{\\\"a\\\":1}\"}}]}");

            var reply = await MakeClient().CompleteAsync(MakeRequest());

            reply.Content.Should().Be("{\"a\":1}");
        }

        // ---------------------------------------------------------------------
        // Failures: always LlmClientException, so the caller can fall back
        // ---------------------------------------------------------------------

        [Theory]
        [InlineData(HttpStatusCode.TooManyRequests)]
        [InlineData(HttpStatusCode.InternalServerError)]
        [InlineData(HttpStatusCode.Unauthorized)]
        public async Task CompleteAsync_WhenServerReturnsError_ThrowsLlmClientException(HttpStatusCode status)
        {
            _handler.Respond(status, "{\"error\":\"nope\"}");

            var act = () => MakeClient().CompleteAsync(MakeRequest());

            await act.Should().ThrowAsync<LlmClientException>();
        }

        [Theory]
        [InlineData("not json")]
        [InlineData("{\"choices\":[]}")]
        [InlineData("{\"choices\":[{\"message\":{\"content\":\"\"}}]}")]
        [InlineData("{\"choices\":[{\"message\":{\"content\":null}}]}")]
        public async Task CompleteAsync_WhenReplyIsUnusable_ThrowsLlmClientException(string body)
        {
            _handler.Respond(HttpStatusCode.OK, body);

            var act = () => MakeClient().CompleteAsync(MakeRequest());

            await act.Should().ThrowAsync<LlmClientException>();
        }

        [Fact]
        public async Task CompleteAsync_WhenServerIsUnreachable_ThrowsLlmClientException()
        {
            _handler.Throw(new HttpRequestException("connection refused"));

            var act = () => MakeClient().CompleteAsync(MakeRequest());

            await act.Should().ThrowAsync<LlmClientException>();
        }

        [Fact]
        public async Task CompleteAsync_WhenServerIsTooSlow_ThrowsLlmClientException()
        {
            _handler.Respond(HttpStatusCode.OK, OkReply);
            _handler.Delay = TimeSpan.FromSeconds(10);

            var act = () => MakeClient(o => o.TimeoutSeconds = 1).CompleteAsync(MakeRequest());

            await act.Should().ThrowAsync<LlmClientException>().WithMessage("*1s*");
        }

        // The student closed the page: that is not an LLM failure, so it must
        // not turn into a fallback answer. It bubbles up as cancellation.
        [Fact]
        public async Task CompleteAsync_WhenCallerCancels_ThrowsOperationCanceled()
        {
            _handler.Respond(HttpStatusCode.OK, OkReply);
            _handler.Delay = TimeSpan.FromSeconds(10);
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

            var act = () => MakeClient().CompleteAsync(MakeRequest(), cts.Token);

            await act.Should().ThrowAsync<OperationCanceledException>();
        }

        // ---------------------------------------------------------------------
        // LlmOptions validation (runs at startup via ValidateOnStart)
        // ---------------------------------------------------------------------

        [Fact]
        public void LlmOptions_WhenDisabled_IsValidWithoutUrlOrModel()
        {
            Validate(new LlmOptions { Enabled = false }).Should().BeEmpty();
        }

        [Theory]
        [InlineData("", "qwen3:4b")]
        [InlineData("not a url", "qwen3:4b")]
        [InlineData("ftp://host/v1", "qwen3:4b")]
        [InlineData("http://localhost:11434/v1", "")]
        public void LlmOptions_WhenEnabled_RequiresHttpUrlAndModel(string baseUrl, string model)
        {
            Validate(new LlmOptions { Enabled = true, BaseUrl = baseUrl, Model = model }).Should().NotBeEmpty();
        }

        [Fact]
        public void LlmOptions_WhenEnabledWithUrlAndModel_IsValid()
        {
            Validate(new LlmOptions { Enabled = true, BaseUrl = "http://localhost:11434/v1", Model = "qwen3:4b" })
                .Should().BeEmpty();
        }

        [Theory]
        [InlineData(0)]
        [InlineData(121)]
        public void LlmOptions_RejectsTimeoutOutOfRange(int seconds)
        {
            Validate(new LlmOptions { TimeoutSeconds = seconds }).Should().NotBeEmpty();
        }

        // ---------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------

        private OpenAiCompatibleLlmClient MakeClient(Action<LlmOptions>? configure = null)
        {
            var options = new LlmOptions
            {
                Enabled = true,
                BaseUrl = "http://llm.test/v1",
                Model = "qwen3:4b",
                Temperature = 0.2,
                MaxTokens = 200,
                TimeoutSeconds = 20
            };
            configure?.Invoke(options);
            return new OpenAiCompatibleLlmClient(_httpFactory.Object, Options.Create(options));
        }

        private static LlmRequest MakeRequest()
            => new(
                SystemPrompt: "system text",
                UserPrompt: "user text",
                SchemaName: "explanation",
                JsonSchema: new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject { ["summary"] = new JsonObject { ["type"] = "string" } }
                });

        private static List<ValidationResult> Validate(LlmOptions options)
        {
            var results = new List<ValidationResult>();
            Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);
            return results;
        }

        /// <summary>
        /// Fake HttpMessageHandler: records the request (body parsed as JSON) and
        /// returns the canned response, optionally after a delay or by throwing.
        /// </summary>
        private sealed class StubHandler : HttpMessageHandler
        {
            private HttpStatusCode _status = HttpStatusCode.OK;
            private string _body = "{}";
            private Exception? _throw;

            public TimeSpan Delay { get; set; } = TimeSpan.Zero;
            public HttpMethod? LastMethod { get; private set; }
            public Uri? LastUri { get; private set; }
            public string? LastAuthorization { get; private set; }
            public JsonObject? LastBody { get; private set; }

            public void Respond(HttpStatusCode status, string body)
            {
                _status = status;
                _body = body;
            }

            public void Throw(Exception ex) => _throw = ex;

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                LastMethod = request.Method;
                LastUri = request.RequestUri;
                LastAuthorization = request.Headers.Authorization?.ToString();
                if (request.Content != null)
                    LastBody = JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken))!.AsObject();

                if (Delay > TimeSpan.Zero)
                    await Task.Delay(Delay, cancellationToken);

                if (_throw != null)
                    throw _throw;

                return new HttpResponseMessage(_status)
                {
                    Content = new StringContent(_body, Encoding.UTF8, "application/json")
                };
            }
        }
    }
}
