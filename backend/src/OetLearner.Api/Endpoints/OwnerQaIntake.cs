using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using OetLearner.Api.Data;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

public static partial class OwnerQaEndpoints
{
    private const string Issuer = "https://token.actions.githubusercontent.com";
    private const string Workflow = "DrAhmedHesham-OET/oetwebapp/.github/workflows/qa-intake.yml@refs/heads/main";
    private static readonly ConfigurationManager<OpenIdConnectConfiguration> Keys =
        new(Issuer + "/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever());

    public sealed record Change(string Sha, string Title, string Area, string Author, string Instructions, Guid? Fix);
    public sealed record Delivery(string[]? Ancestors, string? Release, Change[]? Changes);

    private static bool IsSha(string? value) => value is { Length: 40 } && Regex.IsMatch(value, "^[0-9a-f]+$");

    private static async Task<IResult> Intake(HttpContext http, Delivery input, LearnerDbContext db, CancellationToken ct)
    {
        var token = http.Request.Headers["X-QA-Identity"].ToString();
        if (token.Length is < 100 or > 16000) return Results.Unauthorized();
        try
        {
            var config = await Keys.GetConfigurationAsync(ct);
            var principal = new JwtSecurityTokenHandler { MapInboundClaims = false }.ValidateToken(token, new TokenValidationParameters
            {
                ValidIssuer = Issuer, ValidAudience = "oet-owner-qa", IssuerSigningKeys = config.SigningKeys,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256], ClockSkew = TimeSpan.FromSeconds(30)
            }, out _);
            string? Claim(string name) => principal.FindFirst(name)?.Value;
            if (Claim("repository_id") != "1189062241" || Claim("ref") != "refs/heads/main" ||
                !string.Equals(Claim("workflow_ref"), Workflow, StringComparison.OrdinalIgnoreCase) ||
                Claim("event_name") is not ("push" or "workflow_run" or "workflow_dispatch"))
                return Results.Unauthorized();
        }
        catch (SecurityTokenSignatureKeyNotFoundException) { Keys.RequestRefresh(); return Results.Unauthorized(); }
        catch (Exception e) when (e is SecurityTokenException or ArgumentException) { return Results.Unauthorized(); }

        if (input.Changes is { Length: > 50 } || input.Ancestors is { Length: > 100000 }
            || input.Ancestors?.Any(s => !IsSha(s)) == true) return Results.BadRequest();
        foreach (var c in input.Changes ?? [])
        {
            if (!IsSha(c.Sha) || c.Title is not { Length: > 0 and <= 200 } || c.Area is not { Length: <= 80 }
                || c.Author is not { Length: <= 100 } || c.Instructions is not { Length: > 0 and <= 6000 })
                return Results.BadRequest();
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO owner_qa(id,source,change_sha,title,area,author,instructions,origin_fix)
                VALUES ({Guid.NewGuid()},{c.Sha},{c.Sha},{c.Title},{c.Area},{c.Author},{c.Instructions},{c.Fix})
                ON CONFLICT (source) DO NOTHING
                """, ct);
        }

        if (input.Release is not null)
        {
            if (!IsSha(input.Release) || input.Ancestors?.FirstOrDefault() != input.Release) return Results.BadRequest();
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO owner_qa_releases(sha,ancestors) VALUES ({input.Release},{input.Ancestors})
                ON CONFLICT (sha) DO UPDATE SET recorded=now(),ancestors=excluded.ancestors
                """, ct);
            // Report deployment readiness to the signed workflow without calling a model or claiming work.
            var connected = (await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS (SELECT 1 FROM owner_qa_health WHERE seen>now()-interval '90 seconds')
                """).ToListAsync(ct)).Single();
            var row = await db.AiProviders.AsNoTracking().FirstOrDefaultAsync(p => p.Code == "opencode", ct);
            return Results.Ok(new { accepted = true, connected, configured = GoConfigured(row, Tunables.QaModel.Value) });
        }
        if (input.Ancestors is { Length: > 0 } && input.Release is null)
        {
            var known = await db.Database.SqlQuery<string>($"SELECT source FROM owner_qa WHERE source=ANY({input.Ancestors})").ToListAsync(ct);
            return Results.Ok(new { known });
        }
        return Results.Ok(new { accepted = true });
    }
}
