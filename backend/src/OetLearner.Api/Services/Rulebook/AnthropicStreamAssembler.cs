using System.Text;
using System.Text.Json;

namespace OetLearner.Api.Services.Rulebook;

/// <summary>
/// Turns an Anthropic <c>/v1/messages</c> server-sent-event stream into the JSON body a non-streamed
/// call would have returned, handing every text delta to the caller as it arrives. The rest of
/// <see cref="AnthropicProvider"/> then parses it unchanged (text, tool_use blocks, usage, stop
/// reason), so streaming adds no second parsing path. Used only for the OpenCode gateway's
/// re-hosted messages-protocol models when a live-delta callback is wired.
/// </summary>
internal static class AnthropicStreamAssembler
{
    private sealed class Block
    {
        public string Type = "text";
        public readonly StringBuilder Text = new();
        public readonly StringBuilder Json = new();
        public string? Id;
        public string? Name;
        public string? Signature;
    }

    private static int Int(JsonElement parent, string name)
        => parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) ? n : 0;

    // The part of the cache write that used the 1-hour lifetime (usage.cache_creation.ephemeral_1h_input_tokens).
    private static int OneHourWrite(JsonElement usage)
        => usage.TryGetProperty("cache_creation", out var created) && created.ValueKind == JsonValueKind.Object
            ? Int(created, "ephemeral_1h_input_tokens")
            : 0;

    public static async Task<string> AssembleAsync(
        HttpResponseMessage response, Func<string, CancellationToken, Task> onText, CancellationToken ct)
    {
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMinutes(10));

        var blocks = new SortedDictionary<int, Block>();
        string? model = null;
        string? stopReason = null;
        int inputTokens = 0, outputTokens = 0, cacheWrite = 0, cacheRead = 0, cacheWrite1h = 0;

        while (await reader.ReadLineAsync(deadline.Token) is { } line)
        {
            if (line.Length > 1_048_576) throw new InvalidOperationException("The provider's message stream event exceeded its limit.");
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var data = line["data:".Length..].Trim();
            if (data.Length == 0) continue;

            JsonDocument doc;
            try { doc = JsonDocument.Parse(data); }
            catch (JsonException) { throw new InvalidOperationException("The provider returned a malformed message stream."); }

            using (doc)
            {
                var root = doc.RootElement;
                var type = root.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
                var index = root.TryGetProperty("index", out var ix) && ix.TryGetInt32(out var i) ? i : 0;

                switch (type)
                {
                    case "message_start":
                        if (root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object)
                        {
                            if (message.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String) model = m.GetString();
                            if (message.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object)
                            {
                                inputTokens = Int(u, "input_tokens");
                                outputTokens = Int(u, "output_tokens");
                                cacheWrite = Int(u, "cache_creation_input_tokens");
                                cacheRead = Int(u, "cache_read_input_tokens");
                                cacheWrite1h = OneHourWrite(u);
                            }
                        }
                        break;

                    case "content_block_start":
                    {
                        var block = new Block();
                        if (root.TryGetProperty("content_block", out var cb) && cb.ValueKind == JsonValueKind.Object)
                        {
                            block.Type = cb.TryGetProperty("type", out var bt) && bt.ValueKind == JsonValueKind.String ? bt.GetString()! : "text";
                            if (cb.TryGetProperty("id", out var bid) && bid.ValueKind == JsonValueKind.String) block.Id = bid.GetString();
                            if (cb.TryGetProperty("name", out var bn) && bn.ValueKind == JsonValueKind.String) block.Name = bn.GetString();
                            if (cb.TryGetProperty("text", out var tx) && tx.ValueKind == JsonValueKind.String) block.Text.Append(tx.GetString());
                        }

                        blocks[index] = block;
                        break;
                    }

                    case "content_block_delta":
                    {
                        if (!blocks.TryGetValue(index, out var block)) blocks[index] = block = new Block();
                        if (!root.TryGetProperty("delta", out var delta) || delta.ValueKind != JsonValueKind.Object) break;
                        var deltaType = delta.TryGetProperty("type", out var dt) && dt.ValueKind == JsonValueKind.String ? dt.GetString() : null;
                        switch (deltaType)
                        {
                            case "text_delta":
                                if (delta.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String
                                    && text.GetString() is { Length: > 0 } piece)
                                {
                                    block.Text.Append(piece);
                                    await onText(piece, ct);
                                }
                                break;
                            case "input_json_delta":
                                if (delta.TryGetProperty("partial_json", out var pj) && pj.ValueKind == JsonValueKind.String)
                                    block.Json.Append(pj.GetString());
                                break;
                            case "thinking_delta":
                                if (delta.TryGetProperty("thinking", out var th) && th.ValueKind == JsonValueKind.String)
                                    block.Text.Append(th.GetString());
                                break;
                            case "signature_delta":
                                if (delta.TryGetProperty("signature", out var sg) && sg.ValueKind == JsonValueKind.String)
                                    block.Signature = (block.Signature ?? string.Empty) + sg.GetString();
                                break;
                        }

                        break;
                    }

                    case "message_delta":
                        if (root.TryGetProperty("delta", out var md) && md.ValueKind == JsonValueKind.Object
                            && md.TryGetProperty("stop_reason", out var sr) && sr.ValueKind == JsonValueKind.String)
                            stopReason = sr.GetString();
                        if (root.TryGetProperty("usage", out var mu) && mu.ValueKind == JsonValueKind.Object)
                        {
                            var o = Int(mu, "output_tokens");
                            if (o > 0) outputTokens = o;
                            var inT = Int(mu, "input_tokens");
                            if (inT > 0) inputTokens = inT;
                            // The closing usage is cumulative and some gateways report the cache buckets only there.
                            var cw = Int(mu, "cache_creation_input_tokens");
                            if (cw > 0) cacheWrite = cw;
                            var cr = Int(mu, "cache_read_input_tokens");
                            if (cr > 0) cacheRead = cr;
                            var cw1h = OneHourWrite(mu);
                            if (cw1h > 0) cacheWrite1h = cw1h;
                        }
                        break;

                    case "error":
                        // Provider text never enters the exception message.
                        throw new InvalidOperationException("The provider reported a message stream failure.");
                }
            }
        }

        if (blocks.Count == 0) throw new InvalidOperationException("The provider's message stream ended before any content.");

        var content = new List<Dictionary<string, object?>>();
        foreach (var block in blocks.Values)
        {
            switch (block.Type)
            {
                case "tool_use":
                    content.Add(new Dictionary<string, object?>
                    {
                        ["type"] = "tool_use",
                        ["id"] = block.Id ?? ("toolu_" + Guid.NewGuid().ToString("N")[..20]),
                        ["name"] = block.Name ?? string.Empty,
                        ["input"] = ParseObject(block.Json.ToString()),
                    });
                    break;
                case "thinking":
                    content.Add(new Dictionary<string, object?>
                    {
                        ["type"] = "thinking",
                        ["thinking"] = block.Text.ToString(),
                        ["signature"] = block.Signature ?? string.Empty,
                    });
                    break;
                default:
                    content.Add(new Dictionary<string, object?> { ["type"] = "text", ["text"] = block.Text.ToString() });
                    break;
            }
        }

        var usageBody = new Dictionary<string, object?>
        {
            ["input_tokens"] = inputTokens,
            ["output_tokens"] = outputTokens,
            ["cache_creation_input_tokens"] = cacheWrite,
            ["cache_read_input_tokens"] = cacheRead,
        };
        if (cacheWrite1h > 0)
            usageBody["cache_creation"] = new Dictionary<string, object?> { ["ephemeral_1h_input_tokens"] = cacheWrite1h };

        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["model"] = model,
            ["content"] = content,
            ["stop_reason"] = stopReason,
            ["usage"] = usageBody,
        });
    }

    private static object ParseObject(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new Dictionary<string, object?>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                ? doc.RootElement.Clone()
                : new Dictionary<string, object?>();
        }
        catch (JsonException)
        {
            return new Dictionary<string, object?>();
        }
    }
}
