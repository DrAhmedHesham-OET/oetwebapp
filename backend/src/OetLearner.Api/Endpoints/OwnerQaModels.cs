using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using OetLearner.Api.Data;
using OetLearner.Api.Security;
using OetLearner.Api.Services.AiAssistant;
using OetLearner.Api.Services.Seeding;

namespace OetLearner.Api.Endpoints;

public static partial class OwnerQaEndpoints
{
    public sealed record Selection(string Model, string Effort, string Channel);
    private sealed record Option(string Id, string Label, string Channel, bool Free, string[] Efforts, string Protocol);
    private static readonly Option Automatic = new("auto", "Latest DeepSeek Flash", "auto", false, ["high"], "chat-completions");

    private static bool ZeroPrice(JsonElement item)
    {
        static bool AllZero(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetDecimal(out var amount) && amount == 0,
            JsonValueKind.Object => value.EnumerateObject().All(pair => AllZero(pair.Value)),
            _ => false
        };
        return item.TryGetProperty("cost", out var cost) && cost.ValueKind == JsonValueKind.Object
            && cost.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.Object
            && text.TryGetProperty("input", out var input) && input.ValueKind == JsonValueKind.Object
            && input.TryGetProperty("price", out var ip) && ip.ValueKind == JsonValueKind.Number
            && text.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Object
            && output.TryGetProperty("price", out var op) && op.ValueKind == JsonValueKind.Number && AllZero(cost);
    }

    private static async Task<Option[]> Catalog(HttpContext ctx, LearnerDbContext db, CancellationToken ct, bool verifyZen = false)
    {
        var cache = ctx.RequestServices.GetRequiredService<IMemoryCache>();
        var factory = ctx.RequestServices.GetRequiredService<IHttpClientFactory>();
        async Task<Option[]> Load(string channel, string url)
        {
            if (ctx.Request.Query["refresh"] != "1" && !(verifyZen && channel == "zen")
                && cache.TryGetValue<Option[]>("qa-models-" + channel, out var saved)) return saved!;
            var result = new List<Option>();
            using var client = factory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(9);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("OET-QA/1.0");
            try
            {
                using var document = await client.GetFromJsonAsync<JsonDocument>(url + "/models", ct);
                foreach (var item in document!.RootElement.GetProperty("data").EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("id", out var key)
                        || key.ValueKind != JsonValueKind.String || !item.TryGetProperty("type", out var type) || type.ToString() != "chat") continue;
                    var id = key.GetString()!;
                    if (!OpenCodeGoCatalog.IsPlausibleModelId(id)) continue;
                    var free = ZeroPrice(item);
                    if (channel == "zen" && !free) continue;
                    if (!item.TryGetProperty("recommended_api", out var recommended)) continue;
                    var protocol = recommended.ToString();
                    if (protocol == "interactions" && item.TryGetProperty("api", out var apis) && apis.ValueKind == JsonValueKind.Object && apis.TryGetProperty("generate-content", out _))
                        protocol = "generate-content";
                    if (protocol is not ("messages" or "responses" or "chat-completions" or "generate-content")) continue;
                    var efforts = item.TryGetProperty("capabilities", out var caps) && caps.ValueKind == JsonValueKind.Object
                        && caps.TryGetProperty("reasoning", out var reasoning) && reasoning.ValueKind == JsonValueKind.Object
                        && reasoning.TryGetProperty("effort", out var levels) && levels.ValueKind == JsonValueKind.Array
                        ? levels.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.ToString()).Distinct().ToArray() : [];
                    result.Add(new(id, item.TryGetProperty("name", out var name) ? name.ToString() : id, channel, free,
                        efforts.Length == 0 ? ["default"] : efforts, protocol));
                }
                if (result.Count > 0) cache.Set("qa-models-" + channel, result.ToArray(), TimeSpan.FromMinutes(2));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
            {
                ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("QA").LogWarning("Could not refresh {Channel} models", channel);
            }
            return result.ToArray();
        }
        var lists = await Task.WhenAll(Load("go", OpenCodeProviderDefaults.GoBaseUrl), Load("zen", OpenCodeProviderDefaults.ZenBaseUrl));
        var allowed = await db.AiProviders.Where(p => p.Code == "opencode").Select(p => p.AllowedModelsCsv).FirstOrDefaultAsync(ct);
        var ids = (allowed ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return [Automatic, .. lists.SelectMany(list => list).Where(x => ids.Length == 0 || ids.Contains(x.Id))
            .DistinctBy(x => x.Id).OrderByDescending(x => x.Free).ThenBy(x => x.Label)];
    }

    private static async Task<Selection> Preference(LearnerDbContext db, CancellationToken ct)
    {
        var rows = await db.Database.SqlQuery<Selection>($"""SELECT model AS "Model",effort AS "Effort",channel AS "Channel" FROM owner_qa_choice""").ToListAsync(ct);
        return rows.FirstOrDefault() ?? new("auto","high","auto");
    }

    private static async Task<IResult> Models(HttpContext ctx, LearnerDbContext db, CancellationToken ct)
        => Results.Ok(new { selection = await Preference(db, ct), models = await Catalog(ctx, db, ct) });

    private static async Task<IResult> SaveModel(Selection value, HttpContext ctx, LearnerDbContext db, CancellationToken ct)
    {
        if (!(await Catalog(ctx, db, ct, verifyZen: value.Channel == "zen")).Any(x => x.Id == value.Model && x.Channel == value.Channel && x.Efforts.Contains(value.Effort)))
            return Results.BadRequest();
        var actor = OwnerAgentIdentity.GetAuthAccountId(ctx.User);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO owner_qa_choice(singleton,model,effort,channel,actor)
            VALUES(true,{value.Model},{value.Effort},{value.Channel},{actor})
            ON CONFLICT(singleton) DO UPDATE SET model=excluded.model,effort=excluded.effort,
                channel=excluded.channel,actor=excluded.actor,updated=now()
            """, ct);
        return Results.Ok(value);
    }
}
