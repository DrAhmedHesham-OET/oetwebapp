using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin API behind Admin &gt; Settings &gt; All backend tunables (owner directive 2026-10-23: every backend tunable is
/// admin-configurable). GET lists every declared tunable with its default, the stored admin value and the effective value;
/// PUT sets or (blank) resets one tunable, validated against its definition, audited. Requires <c>AdminSystemAdmin</c>.
/// </summary>
public static class AdminTunablesEndpoints
{
    public sealed record TunableUpdateRequest(string? Value);

    public static IEndpointRouteBuilder MapAdminTunables(this IEndpointRouteBuilder admin)
    {
        admin.MapGet("/tunables", async (LearnerDbContext db, CancellationToken ct) =>
            {
                var stored = await db.AdminTunables.AsNoTracking().ToDictionaryAsync(x => x.Key, StringComparer.Ordinal, ct);
                var items = TunableRegistry.All
                    .OrderBy(d => d.Area, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(d => d.Label, StringComparer.OrdinalIgnoreCase)
                    .Select(d => ToItem(d, stored.GetValueOrDefault(d.Key)))
                    .ToList();
                return Results.Ok(new { items, duplicates = TunableRegistry.Duplicates });
            })
            .WithAdminRead("AdminSystemAdmin");

        admin.MapPut("/tunables/{key}", async Task<IResult> (
                string key,
                TunableUpdateRequest request,
                HttpContext http,
                LearnerDbContext db,
                ITunableStore store,
                CancellationToken ct) =>
            {
                var definition = TunableRegistry.Find(key);
                if (definition is null) return new ApiErrorResult(404, "tunable_not_found", "That setting does not exist.");

                var row = await db.AdminTunables.FirstOrDefaultAsync(x => x.Key == key, ct);
                var previous = row?.ValueJson;
                var now = DateTimeOffset.UtcNow;
                var actorId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
                var actorName = http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";

                string action;
                if (string.IsNullOrWhiteSpace(request.Value))
                {
                    if (row is not null) db.AdminTunables.Remove(row);
                    action = "TunableReset";
                    row = null;
                }
                else
                {
                    var value = definition.Kind is TunableKind.Text or TunableKind.Csv ? request.Value : request.Value.Trim();
                    var problem = definition.Validate(value);
                    if (problem is not null) return new ApiErrorResult(400, "tunable_invalid", $"{definition.Label}: {problem}");
                    if (row is null)
                    {
                        row = new AdminTunable { Key = key };
                        db.AdminTunables.Add(row);
                    }
                    row.ValueJson = value;
                    row.UpdatedBy = actorName;
                    row.UpdatedAt = now;
                    action = "TunableUpdated";
                }

                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ActorId = actorId,
                    ActorName = actorName,
                    Action = action,
                    ResourceType = "Tunable",
                    ResourceId = key.Length <= 64 ? key : key[..64],
                    Details = JsonSupport.Serialize(new { key, previous, value = row?.ValueJson }),
                    OccurredAt = now,
                });

                await db.SaveChangesAsync(ct);
                await store.RefreshAsync(ct);
                return Results.Ok(ToItem(definition, row?.ValueJson, row?.UpdatedBy, row?.UpdatedAt));
            })
            .WithAdminWrite("AdminSystemAdmin");

        return admin;
    }

    private static object ToItem(TunableDefinition d, AdminTunable? stored)
        => ToItem(d, stored?.ValueJson, stored?.UpdatedBy, stored?.UpdatedAt);

    private static object ToItem(TunableDefinition d, string? stored, string? updatedBy = null, DateTimeOffset? updatedAt = null)
    {
        var valid = stored is not null && d.Validate(stored) is null;
        return new
        {
            key = d.Key,
            area = d.Area,
            label = d.Label,
            hint = d.Hint,
            kind = d.Kind.ToString().ToLowerInvariant(),
            unit = d.Unit,
            min = d.Min,
            max = d.Max,
            choices = d.Choices,
            restartRequired = d.RestartRequired,
            defaultValue = d.Default,
            storedValue = stored,
            deploymentValue = Tunables.ConfigFallback(d),
            effectiveValue = valid ? stored : Tunables.ConfigFallback(d) ?? d.Default,
            updatedBy,
            updatedAt,
        };
    }
}
