using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using OetLearner.Api.Services.Seeding;

namespace OetLearner.Api.Services.Rulebook;

/// <summary>
/// OpenAI <c>/responses</c> adapter for the OpenCode Go models that are served on that protocol
/// instead of chat-completions (GPT 5.6/6 Luna, Grok 4.6/4.7, Muse Spark). Which models those are is
/// MEASURED by the admin live check (a chat-completions call to them fails, a responses call answers),
/// not assumed; the assistant gateway selects this provider per model from that recorded protocol.
///
/// <para>
/// Credentials arrive on the request (<see cref="AiProviderRequest.BaseUrlOverride"/> and
/// <see cref="AiProviderRequest.ApiKeyOverride"/>): the gateway reads the active, encrypted
/// <c>opencode</c> row, exactly as the chat-completions path does, so there is one key and one row.
/// Text, tools and tool results, images and a reasoning effort are supported; the call is buffered
/// (not streamed) and bounded by the same timeout as the OpenCode chat path.
/// </para>
/// </summary>
public sealed class OpenCodeResponsesProvider(IHttpClientFactory httpClientFactory) : IAiModelProvider
{
    public string Name => "opencode-responses";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(100);

    /// <summary>Reasoning models spend part of <c>max_output_tokens</c> thinking; the floor matches the
    /// OpenCode chat path so an answer survives the thinking budget.</summary>
    private const int MinOutputTokens = 16384;

    public async Task<AiProviderCompletion> CompleteAsync(AiProviderRequest request, CancellationToken ct)
    {
        var baseUrl = request.BaseUrlOverride;
        var apiKey = request.ApiKeyOverride;
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("The OpenCode responses adapter needs the OpenCode row's base URL and key.");
        if (!OpenCodeProviderDefaults.IsDirectGatewayBaseUrl(baseUrl))
            throw new InvalidOperationException("The OpenCode responses adapter only talks to the OpenCode gateway.");

        if (request.OnBeforeInference is { } authorize) await authorize(ct);

        var payload = BuildPayload(request);
        using var client = httpClientFactory.CreateClient("AiRegistryClient");
        client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
        client.Timeout = Timeout;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        OpenCodeGatewayHeaders.Apply(client.DefaultRequestHeaders, request.SessionKey);

        using var message = new HttpRequestMessage(HttpMethod.Post, "responses")
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };
        using var response = await client.SendAsync(message, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            var status = (int)response.StatusCode;
            // Parsed into allow-listed tokens plus a redacted, capped text; the body never enters the
            // exception message.
            throw new AiProviderHttpException(
                "OpenCode",
                status,
                response.ReasonPhrase,
                null,
                AiProviderErrorParser.Parse(AiProviderErrorDialect.OpenAi, status, body, response.Headers, apiKey, retainProviderText: true));
        }

        return Parse(body, request.Model);
    }

    internal static Dictionary<string, object?> BuildPayload(AiProviderRequest request)
    {
        var instructions = new StringBuilder();
        var input = new List<object?>();
        var history = request.Messages;

        if (history is not { Count: > 0 })
        {
            if (!string.IsNullOrWhiteSpace(request.SystemPrompt)) instructions.Append(request.SystemPrompt);
            input.Add(new Dictionary<string, object?> { ["role"] = "user", ["content"] = request.UserPrompt });
        }
        else
        {
            var documentFold = AiProviderPayloadBuilder.BuildDocumentFold(request.DocumentAttachment);
            var lastUser = -1;
            for (var i = 0; i < history.Count; i++)
                if (string.Equals(history[i].Role, "user", StringComparison.OrdinalIgnoreCase)) lastUser = i;

            for (var i = 0; i < history.Count; i++)
            {
                var m = history[i];
                var role = (m.Role ?? "user").Trim().ToLowerInvariant();
                var text = i == lastUser ? (m.Content ?? string.Empty) + documentFold : m.Content ?? string.Empty;
                switch (role)
                {
                    case "system":
                        if (instructions.Length > 0) instructions.Append("\n\n");
                        instructions.Append(text);
                        break;
                    case "tool":
                        input.Add(new Dictionary<string, object?>
                        {
                            ["type"] = "function_call_output",
                            ["call_id"] = m.ToolCallId,
                            ["output"] = text,
                        });
                        break;
                    case "assistant":
                        if (!string.IsNullOrWhiteSpace(text))
                            input.Add(new Dictionary<string, object?> { ["role"] = "assistant", ["content"] = text });
                        foreach (var call in m.ToolCalls ?? Array.Empty<AiToolCall>())
                        {
                            input.Add(new Dictionary<string, object?>
                            {
                                ["type"] = "function_call",
                                ["call_id"] = call.Id,
                                ["name"] = call.ToolCode,
                                ["arguments"] = string.IsNullOrWhiteSpace(call.ArgsJson) ? "{}" : call.ArgsJson,
                            });
                        }
                        break;
                    default:
                        if (m.ImageAttachments is { Count: > 0 })
                        {
                            var parts = new List<object?>();
                            if (!string.IsNullOrWhiteSpace(text))
                                parts.Add(new Dictionary<string, object?> { ["type"] = "input_text", ["text"] = text });
                            foreach (var image in m.ImageAttachments)
                            {
                                if (image.Data is not { Length: > 0 }) continue;
                                parts.Add(new Dictionary<string, object?>
                                {
                                    ["type"] = "input_image",
                                    ["image_url"] = $"data:{image.MimeType};base64,{Convert.ToBase64String(image.Data)}",
                                });
                            }
                            input.Add(new Dictionary<string, object?> { ["role"] = "user", ["content"] = parts });
                        }
                        else
                        {
                            input.Add(new Dictionary<string, object?> { ["role"] = "user", ["content"] = text });
                        }
                        break;
                }
            }

            if (instructions.Length == 0 && !string.IsNullOrWhiteSpace(request.SystemPrompt))
                instructions.Append(request.SystemPrompt);
        }

        var payload = new Dictionary<string, object?>
        {
            ["model"] = request.Model,
            ["input"] = input,
            ["max_output_tokens"] = Math.Max(request.MaxTokens ?? 4096, MinOutputTokens),
            ["store"] = false,
        };
        if (instructions.Length > 0) payload["instructions"] = instructions.ToString();

        if (!string.IsNullOrWhiteSpace(request.ThinkingEffort))
            payload["reasoning"] = new Dictionary<string, object?> { ["effort"] = request.ThinkingEffort!.Trim().ToLowerInvariant() };

        var tools = AiProviderPayloadBuilder.BuildOpenAiTools(request.Tools);
        if (tools.Count > 0)
        {
            // /responses takes the function definition flat, not nested under "function".
            payload["tools"] = tools.Select(tool =>
            {
                var fn = (Dictionary<string, object?>)tool["function"]!;
                return new Dictionary<string, object?>
                {
                    ["type"] = "function",
                    ["name"] = fn["name"],
                    ["description"] = fn["description"],
                    ["parameters"] = fn["parameters"],
                };
            }).ToList();
            payload["tool_choice"] = "auto";
        }

        return payload;
    }

    internal static AiProviderCompletion Parse(string body, string requestedModel)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var text = new StringBuilder();
        var calls = new List<AiToolCall>();

        if (root.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in output.EnumerateArray())
            {
                var type = item.TryGetProperty("type", out var t) ? t.GetString() : null;
                if (type == "message" && item.TryGetProperty("content", out var parts) && parts.ValueKind == JsonValueKind.Array)
                {
                    foreach (var part in parts.EnumerateArray())
                    {
                        if (part.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
                            text.Append(textProp.GetString());
                    }
                }
                else if (type == "function_call")
                {
                    var name = item.TryGetProperty("name", out var n) ? n.GetString() : null;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var id = (item.TryGetProperty("call_id", out var c) ? c.GetString() : null)
                             ?? (item.TryGetProperty("id", out var i2) ? i2.GetString() : null)
                             ?? Guid.NewGuid().ToString("N");
                    var args = item.TryGetProperty("arguments", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
                    calls.Add(new AiToolCall { Id = id, ToolCode = name!, ArgsJson = string.IsNullOrWhiteSpace(args) ? "{}" : args! });
                }
            }
        }

        AiUsage? usage = null;
        if (root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object)
        {
            usage = new AiUsage
            {
                PromptTokens = u.TryGetProperty("input_tokens", out var it) && it.TryGetInt32(out var inTok) ? inTok : 0,
                CompletionTokens = u.TryGetProperty("output_tokens", out var ot) && ot.TryGetInt32(out var outTok) ? outTok : 0,
            };
        }

        var finish = calls.Count > 0
            ? "tool_calls"
            : root.TryGetProperty("status", out var st) && st.GetString() == "incomplete" ? "length" : "stop";
        return new AiProviderCompletion
        {
            Text = text.ToString(),
            ToolCalls = calls.Count > 0 ? calls : null,
            Usage = usage,
            FinishReason = finish,
            ServedModel = root.TryGetProperty("model", out var model) && model.ValueKind == JsonValueKind.String ? model.GetString() : requestedModel,
        };
    }
}
