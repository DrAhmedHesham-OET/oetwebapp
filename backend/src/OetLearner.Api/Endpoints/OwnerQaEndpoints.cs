using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Security;
using OetLearner.Api.Services;
using OetLearner.Api.Services.OwnerAgent;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

public static partial class OwnerQaEndpoints
{
    public sealed record Manual(string Instructions);
    public sealed record Decision(Guid[] Ids, string Action);
    public sealed record Fix(string? SessionId);

    public static void MapOwnerQa(this WebApplication app)
    {
        var owner = app.MapGroup("/v1/admin/qa").RequireAuthorization(OwnerAgentPolicies.Owner)
            .WithTags("Owner QA").RequireRateLimiting("PerUser");
        owner.MapGet("", List);
        owner.MapGet("/models", Models);
        owner.MapGet("/zen-report", async (HttpContext ctx, CancellationToken ct) =>
        {
            ctx.Response.Headers.CacheControl = "private, no-store";
            const string report = "/run/oet-qa/reports/zen-report.json";
            const string history = "/run/oet-qa/zen-history.json";
            async Task<JsonElement?> Read(string path) => File.Exists(path)
                ? JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(path, ct)) : null;
            return Results.Ok(new { plan = await Read(report), previous = await Read(history) });
        });
        owner.MapPost("/models", SaveModel);
        owner.MapGet("/count", async (LearnerDbContext db, CancellationToken ct) =>
            (await db.Database.SqlQuery<int>($"SELECT count(*)::int FROM owner_qa WHERE state='pending'").ToListAsync(ct)).Single());
        owner.MapGet("/pending", async (LearnerDbContext db, string? search, CancellationToken ct) =>
        {
            var term = (search ?? "").Trim().ToLowerInvariant();
            if (term.Length > 150) return Results.BadRequest();
            return Results.Ok(await db.Database.SqlQuery<Guid>($"""
                SELECT id FROM owner_qa WHERE state='pending'
                  AND strpos(lower(concat_ws(' ',title,area,author,state,change_sha,instructions)),{term})>0
                """).ToListAsync(ct));
        });
        owner.MapGet("/{id:guid}", Detail);
        owner.MapGet("/images/{id:guid}", Image);
        owner.MapPost("", Create);
        owner.MapPost("/decide", Decide);
        owner.MapPost("/{id:guid}/rerun", Rerun);
        owner.MapGet("/fixes", Fixes);
        owner.MapPost("/{id:guid}/fix", ResolveFix).RequireAuthorization(OwnerAgentPolicies.Unlocked);
        app.MapPost("/v1/qa/intake", Intake).AllowAnonymous();
        MapWorker(app);
    }

    private static async Task<JsonElement[]> Rows(LearnerDbContext db, FormattableString sql, CancellationToken ct)
    {
        var rows = await db.Database.SqlQuery<string>(sql).ToListAsync(ct);
        return rows.Select(s => JsonSerializer.Deserialize<JsonElement>(s)).ToArray();
    }

    private static async Task<IResult> List(LearnerDbContext db, string? tab, string? search, int? page, CancellationToken ct)
    {
        var group = tab switch { "completed" => "completed", "running" => "running", _ => "pending" };
        var offset = Math.Clamp(page ?? 0, 0, 100000) * 40;
        var term = (search ?? "").Trim().ToLowerInvariant();
        if (term.Length > 150) return Results.BadRequest();
        var counts = (await Rows(db, $"""
            SELECT json_build_object('pending',count(*) FILTER(WHERE state='pending'),
                'running',count(*) FILTER(WHERE state IN ('queued','running')),
                'completed',count(ended),
                'runner',CASE WHEN count(*) FILTER(WHERE state='running' AND expires>now())>0 THEN 'QA worker active'
                  ELSE (SELECT detail FROM owner_qa_health WHERE seen>now()-interval '3 minutes') END)::text
            FROM owner_qa
            """, ct)).Single();
        var rows = await Rows(db, $"""
            SELECT json_build_object('id',id,'title',title,'area',area,'author',author,'state',state,
                'created',created,'progress',progress,'started',started,'ended',ended,'sha',change_sha,'total',count(*) OVER())::text
            FROM owner_qa
            WHERE (CASE WHEN state='pending' THEN 'pending' WHEN ended IS NULL THEN 'running' ELSE 'completed' END)={group}
              AND strpos(lower(concat_ws(' ',title,area,author,state,change_sha,instructions)),{term})>0
            ORDER BY (state='running') DESC, COALESCE(ended,created) DESC,id LIMIT 40 OFFSET {offset}
            """, ct);
        return Results.Ok(new { counts, rows, paused = Tunables.QaPause.Value });
    }

    private static async Task<IResult> Detail(Guid id, LearnerDbContext db, CancellationToken ct)
    {
        var rows = await Rows(db, $"""
            SELECT json_build_object('id',q.id,'title',title,'instructions',instructions,'area',area,'author',author,
                'created',created,'decided',decided,'started',started,'ended',ended,'sha',change_sha,'release',release,
                'state',state,'progress',progress,'attempts',attempts,'checks',checks,'model',model,'effort',effort,
                'parent',parent,'fix',fix,'session',session_id,'originFix',origin_fix,
                'images',ARRAY(SELECT id FROM owner_qa_images WHERE request_id=q.id ORDER BY created))::text
            FROM owner_qa q WHERE q.id={id}
            """, ct);
        return rows.Length == 0 ? Results.NotFound() : Results.Ok(rows[0]);
    }

    private static async Task<IResult> Image(Guid id, HttpContext http, LearnerDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        var data = await db.Database.SqlQuery<byte[]>($"SELECT jpeg FROM owner_qa_images WHERE id={id}").ToListAsync(ct);
        return data.Count == 0 ? Results.NotFound() : Results.Ok(new { jpeg = data[0] });
    }

    private static async Task<IResult> Create(Manual input, LearnerDbContext db, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.Instructions) || input.Instructions.Length > 6000)
            throw ApiException.Validation("qa_instructions", "Describe what to check in 1 to 6,000 characters.");
        var instructions = input.Instructions.Trim();
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO owner_qa(id,title,instructions,area,author)
            VALUES ({id},left(split_part({instructions},chr(10),1),120),{instructions},'Custom','Owner')
            """, ct);
        return Results.Ok(new { id });
    }

    private static async Task<IResult> Decide(Decision input, HttpContext http, LearnerDbContext db, CancellationToken ct)
    {
        if (input.Ids is not { Length: > 0 and <= 10000 } || input.Action is not ("allow" or "cancel" or "stop"))
            return Results.BadRequest();
        var actor = OwnerAgentIdentity.GetAuthAccountId(http.User);
        var allow = input.Action == "allow";
        var stop = input.Action == "stop";
        var state = allow ? "queued" : "cancelled";
        var count = await db.Database.ExecuteSqlAsync($"""
            UPDATE owner_qa SET state={state},actor={actor},decided=now(),
                ended=CASE WHEN {allow} THEN NULL ELSE now() END,lease=NULL,expires=NULL,
                progress=CASE WHEN {allow} THEN 'Waiting for a released build and server capacity' ELSE 'Cancelled by owner' END
            WHERE id=ANY({input.Ids}) AND (CASE WHEN {stop} THEN state IN ('queued','running') ELSE state='pending' END)
            """, ct);
        return Results.Ok(new { count });
    }

    private static async Task<IResult> Rerun(Guid id, LearnerDbContext db, CancellationToken ct)
    {
        var next = Guid.NewGuid();
        var count = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO owner_qa(id,parent,change_sha,title,instructions,area,author,origin_fix)
            SELECT {next},id,change_sha,title,instructions,area,author,origin_fix FROM owner_qa WHERE id={id} AND ended IS NOT NULL
            """, ct);
        return count == 0 ? Results.Conflict() : Results.Ok(new { id = next });
    }

    private static async Task<IResult> Fixes(LearnerDbContext db, CancellationToken ct)
        => Results.Ok(await Rows(db, $"""
            SELECT json_build_object('id',id,'title',title,'release',release,'progress',progress,'checks',checks)::text
            FROM owner_qa WHERE fix='pending' ORDER BY ended DESC
            """, ct));

    private static async Task<IResult> ResolveFix(Guid id, Fix input, LearnerDbContext db, CancellationToken ct)
    {
        if (input.SessionId is not null && !OwnerAgentIds.IsUlid(input.SessionId)) return Results.BadRequest();
        var state = input.SessionId is null ? "dismissed" : "started";
        var count = await db.Database.ExecuteSqlAsync($"""
            UPDATE owner_qa SET fix={state},session_id={input.SessionId} WHERE id={id} AND fix='pending'
            """, ct);
        return count == 0 ? Results.Conflict() : Results.Ok(new { count });
    }
}
