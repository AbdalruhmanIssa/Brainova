using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Brainova.BLL.DTOs.Llm;
using Brainova.BLL.Exceptions;
using Brainova.BLL.Options;
using Brainova.BLL.Services.Interface;
using Microsoft.Extensions.Options;

namespace Brainova.BLL.Services.Classes
{
    /// <summary>
    /// Talks to any OpenAI-compatible POST {BaseUrl}/chat/completions endpoint
    /// (Ollama, vLLM, Groq, Gemini). It only transports text: prompts and
    /// checking the answer belong to the caller.
    /// </summary>
    public class OpenAiCompatibleLlmClient : ILlmClient
    {
        public const string HttpClientName = "LlmClient";

        // Reasoning models (Qwen3, DeepSeek-R1) may prepend their thinking.
        private static readonly Regex ThinkBlock =
            new(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.Compiled);

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly LlmOptions _options;

        public OpenAiCompatibleLlmClient(IHttpClientFactory httpClientFactory, IOptions<LlmOptions> options)
        {
            _httpClientFactory = httpClientFactory;
            _options = options.Value;
        }

        public async Task<LlmReply> CompleteAsync(LlmRequest request, CancellationToken ct = default)
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);

            using var message = new HttpRequestMessage(HttpMethod.Post, $"{_options.BaseUrl.TrimEnd('/')}/chat/completions")
            {
                Content = JsonContent.Create(BuildBody(request))
            };
            if (!string.IsNullOrWhiteSpace(_options.ApiKey))
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);

            // Our own deadline, linked to the caller's token (student closed the page).
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));

            try
            {
                using var response = await client.SendAsync(message, timeout.Token);
                var json = await response.Content.ReadAsStringAsync(timeout.Token);

                if (!response.IsSuccessStatusCode)
                    throw new LlmClientException($"LLM returned HTTP {(int)response.StatusCode}: {Truncate(json, 200)}");

                return ParseReply(json);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new LlmClientException($"LLM did not answer within {_options.TimeoutSeconds}s.");
            }
            catch (HttpRequestException ex)
            {
                throw new LlmClientException($"Could not reach the LLM: {ex.Message}", ex);
            }
        }

        private JsonObject BuildBody(LlmRequest request)
        {
            var body = new JsonObject
            {
                ["model"] = _options.Model,
                ["messages"] = new JsonArray(
                    new JsonObject { ["role"] = "system", ["content"] = request.SystemPrompt },
                    new JsonObject { ["role"] = "user", ["content"] = request.UserPrompt }),
                ["temperature"] = _options.Temperature,
                ["max_tokens"] = _options.MaxTokens
            };

            switch (_options.JsonMode)
            {
                case LlmJsonMode.JsonSchema:
                    body["response_format"] = new JsonObject
                    {
                        ["type"] = "json_schema",
                        ["json_schema"] = new JsonObject
                        {
                            ["name"] = request.SchemaName,
                            ["strict"] = true,
                            // A JsonNode can only have one parent; the schema is usually shared.
                            ["schema"] = request.JsonSchema.DeepClone()
                        }
                    };
                    break;
                case LlmJsonMode.JsonObject:
                    body["response_format"] = new JsonObject { ["type"] = "json_object" };
                    break;
            }

            if (!string.IsNullOrWhiteSpace(_options.ReasoningEffort))
                body["reasoning_effort"] = _options.ReasoningEffort;

            if (_options.DisableThinking)
                body["chat_template_kwargs"] = new JsonObject { ["enable_thinking"] = false };

            return body;
        }

        private LlmReply ParseReply(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (!root.TryGetProperty("choices", out var choices)
                    || choices.ValueKind != JsonValueKind.Array
                    || choices.GetArrayLength() == 0)
                    throw new LlmClientException("LLM reply has no choices.");

                var content = choices[0].TryGetProperty("message", out var msg)
                              && msg.TryGetProperty("content", out var c)
                              && c.ValueKind == JsonValueKind.String
                    ? c.GetString()
                    : null;

                content = ThinkBlock.Replace(content ?? "", "").Trim();
                if (content.Length == 0)
                    throw new LlmClientException("LLM reply is empty.");

                var model = root.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String
                    ? m.GetString()
                    : null;

                return new LlmReply(content, string.IsNullOrWhiteSpace(model) ? _options.Model : model!);
            }
            catch (JsonException ex)
            {
                throw new LlmClientException("LLM reply is not valid JSON.", ex);
            }
        }

        private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "...";
    }
}
