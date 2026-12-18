using System.Text.Json;

namespace OetLearner.Api.Services.Rulebook;

internal sealed class QaGoogleProvider : IAiModelProvider
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false });
    public string Name => "opencode-google";

    public async Task<AiProviderCompletion> CompleteAsync(AiProviderRequest request, CancellationToken ct)
    {
        var payload = new Dictionary<string, object>
        {
            ["systemInstruction"] = new { parts = new[] { new { text = request.SystemPrompt } } },
            ["contents"] = new[] { new { role = "user", parts = new[] { new { text = request.UserPrompt } } } }
        };
        if (request.ThinkingEffort is { } effort)
            payload["generationConfig"] = new { thinkingConfig = new { thinkingLevel = effort.ToUpperInvariant() } };
        using var message = new HttpRequestMessage(HttpMethod.Post,
            "https://opencode.ai/inference/go/google/v1beta/models/" + Uri.EscapeDataString(request.Model) + ":generateContent");
        message.Headers.Add("x-goog-api-key", request.ApiKeyOverride!);
        message.Content = JsonContent.Create(payload);
        using var response = await Client.SendAsync(message, ct);
        response.EnsureSuccessStatusCode();
        using var result = await response.Content.ReadFromJsonAsync<JsonDocument>(ct);
        var root = result!.RootElement;
        var parts = root.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts");
        var output = string.Concat(parts.EnumerateArray().Where(p => !p.TryGetProperty("thought", out var t) || !t.GetBoolean())
            .Select(p => p.GetProperty("text").GetString()));
        return new AiProviderCompletion { Text = output, Usage = root.TryGetProperty("usageMetadata", out var usage)
            ? new AiUsage { PromptTokens = usage.GetProperty("promptTokenCount").GetInt32(),
                CompletionTokens = usage.GetProperty("candidatesTokenCount").GetInt32() } : null };
    }
}
