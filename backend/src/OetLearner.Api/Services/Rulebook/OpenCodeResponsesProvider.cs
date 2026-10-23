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

    // Same admin tunables as the OpenCode chat path (ai.opencode_call_timeout_seconds / ai.opencode_min_output_tokens).
    private static TimeSpan Timeout => TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.AiOpenCodeCallTimeoutSeconds.Value);

    /// <summary>Reasoning models spend part of <c>max_output_tokens</c> thinking; the floor matches the
    /// OpenCode chat path so an answer survives the thinking budget.</summary>
    private static int MinOutputTokens => OetLearner.Api.Services.TunableConfig.Tunables.AiOpenCodeMinOutputTokens.Value;

    public async Task<AiProviderCompletion> CompleteAsync(AiProviderRequest request, CancellationToken ct)
    {
        var baseUrl = request.BaseUrlOverride;
        var apiKey = request.ApiKeyOverride;
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("The OpenCode responses adapter needs the OpenCode row's base URL and key.");
        if (!OpenCodeProviderDefaults.IsDirectGatewayBaseUrl(baseUrl))
            throw new InvalidOperationException("The OpenCode responses adapter only talks to the OpenCode gateway.");

        if (request.OnBeforeInference is { } authorize) await authorize(ct);

        using var client = httpClientFactory.CreateClient("AiRegistryClient");
        client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
        client.Timeout = Timeout;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        OpenCodeGatewayHeaders.Apply(client.DefaultRequestHeaders, request.SessionKey);

        // Live streaming when the caller wants deltas; a 400/422 to the streaming request (a model or
        // gateway that does not stream) is retried ONCE buffered, which is safe because nothing was
        // produced. Anything else surfaces exactly as before.
        var wantStream = request.OnTextDelta is not null;
        for (var streaming = wantStream; ; streaming = false)
        {
            var payload = BuildPayload(request);
            if (streaming) payload["stream"] = true;
            using var message = new HttpRequestMessage(HttpMethod.Post, "responses")
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
            };
            using var response = await client.SendAsync(
                message, streaming ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead, ct);

            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                var errorBody = await response.Content.ReadAsStringAsync(ct);
                if (streaming && status is 400 or 422) continue;
                // Parsed into allow-listed tokens plus a redacted, capped text; the body never enters
                // the exception message.
                throw new AiProviderHttpException(
                    "OpenCode",
                    status,
                    response.ReasonPhrase,
                    null,
                    AiProviderErrorParser.Parse(AiProviderErrorDialect.OpenAi, status, errorBody, response.Headers, apiKey, retainProviderText: true));
            }

            var isEventStream = string.Equals(response.Content.Headers.ContentType?.MediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase);
            if (streaming && isEventStream)
                return await ReadStreamAsync(response, request, ct);

            return Parse(await response.Content.ReadAsStringAsync(ct), request.Model);
        }
    }

    /// <summary>
    /// Reads an OpenAI responses event stream: each <c>response.output_text.delta</c> goes to the
    /// caller's callback immediately, and the terminal <c>response.completed</c> event carries the
    /// full response (output items, usage) that is parsed exactly like a buffered answer. If the stream
    /// ends without a terminal event it is rebuilt from the text deltas and finished function calls.
    /// </summary>
    private static async Task<AiProviderCompletion> ReadStreamAsync(
        HttpResponseMessage response, AiProviderRequest request, CancellationToken ct)
    {
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMinutes(10));

        string? finalResponse = null;
        var text = new StringBuilder();
        var calls = new List<AiToolCall>();

        while (await reader.ReadLineAsync(deadline.Token) is { } line)
        {
            if (line.Length > 1_048_576) throw new InvalidOperationException("OpenCode responses stream event exceeded its limit.");
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var data = line["data:".Length..].Trim();
            if (data.Length == 0 || data == "[DONE]") continue;

            JsonDocument doc;
            try { doc = JsonDocument.Parse(data); }
            catch (JsonException) { throw new InvalidOperationException("OpenCode returned a malformed responses stream."); }

            using (doc)
            {
                var root = doc.RootElement;
                var type = root.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
                switch (type)
                {
                    case "response.output_text.delta":
                        if (root.TryGetProperty("delta", out var d) && d.ValueKind == JsonValueKind.String && d.GetString() is { Length: > 0 } piece)
                        {
                            text.Append(piece);
                            if (request.OnTextDelta is { } onText) await onText(piece, ct);
                        }
                        break;
                    case "response.output_item.added":
                        // A second message item (a preamble before the answer, or the answer after one) starts a
                        // new paragraph; without a break the two read as one run-on sentence.
                        if (text.Length > 0
                            && root.TryGetProperty("item", out var started)
                            && started.TryGetProperty("type", out var startedType) && startedType.GetString() == "message")
                        {
                            text.Append("\n\n");
                            if (request.OnTextDelta is { } onBreak) await onBreak("\n\n", ct);
                        }
                        break;
                    case "response.output_item.done":
                        if (root.TryGetProperty("item", out var item)
                            && item.TryGetProperty("type", out var itemType) && itemType.GetString() == "function_call"
                            && item.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } toolName)
                        {
                            var id = (item.TryGetProperty("call_id", out var c) ? c.GetString() : null) ?? Guid.NewGuid().ToString("N");
                            var args = item.TryGetProperty("arguments", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
                            calls.Add(new AiToolCall { Id = id, ToolCode = toolName, ArgsJson = string.IsNullOrWhiteSpace(args) ? "{}" : args! });
                        }
                        break;
                    case "response.completed":
                    case "response.incomplete":
                        if (root.TryGetProperty("response", out var r)) finalResponse = r.GetRawText();
                        break;
                    case "response.failed":
                    case "error":
                        // Provider text never enters the exception message.
                        throw new InvalidOperationException("OpenCode responses stream reported a failure.");
                }
            }
        }

        if (finalResponse is not null) return Parse(finalResponse, request.Model);
        if (text.Length == 0 && calls.Count == 0)
            throw new InvalidOperationException("OpenCode responses stream ended before completion.");
        return new AiProviderCompletion
        {
            Text = text.ToString(),
            ToolCalls = calls.Count > 0 ? calls : null,
            FinishReason = calls.Count > 0 ? "tool_calls" : "stop",
            ServedModel = request.Model,
        };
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
                    var messageText = new StringBuilder();
                    foreach (var part in parts.EnumerateArray())
                    {
                        if (part.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
                            messageText.Append(textProp.GetString());
                    }

                    // One paragraph per message item: a preamble and the answer must not run together.
                    if (messageText.Length > 0)
                    {
                        if (text.Length > 0) text.Append("\n\n");
                        text.Append(messageText);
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
