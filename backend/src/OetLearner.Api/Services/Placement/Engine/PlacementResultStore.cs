using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Placement.Engine;

/// <summary>
/// Persists the OET-owned result history row (<see cref="PlacementResult"/>) of a placement session. Two callers
/// write it: the candidate reading the full result, and (owner order 2026-10-21) the rating pipeline itself the moment
/// the last Speaking or Writing rating lands, so a candidate who left the page still finds a finished result in the
/// dashboard and history. One row per session; the freshest assembly wins.
/// </summary>
public static class PlacementResultStore
{
    public static async Task UpsertAsync(
        LearnerDbContext db, string learnerId, string sessionId, JsonElement report, CancellationToken ct)
    {
        var resultJson = report.GetRawText();
        var allSkillsMeasured = true;
        if (report.TryGetProperty("skills", out var skills) && skills.ValueKind == JsonValueKind.Array)
        {
            foreach (var skill in skills.EnumerateArray())
            {
                if (skill.TryGetProperty("status", out var status)
                    && !string.Equals(status.GetString(), "measured", StringComparison.Ordinal))
                {
                    allSkillsMeasured = false;
                    break;
                }
            }
        }
        // A report whose Speaking or Writing is still being assessed is stored as
        // "processing" and replaced by the final report the next time the full
        // result is read or the last rating lands.
        var processing = report.TryGetProperty("processing", out var proc) && proc.ValueKind == JsonValueKind.True;

        // The routing-ruleset version the attempt was measured under rides on the
        // report; older reports fall back to the wording version.
        var rulesetVersion = StringProperty(report, "rulesetVersion")
            ?? StringProperty(report, "wordingVersion")
            ?? StringProperty(report, "wording_version")
            ?? "unknown";
        if (rulesetVersion.Length > 32)
        {
            rulesetVersion = rulesetVersion.Substring(0, 32);
        }

        var rowStatus = processing ? "processing" : allSkillsMeasured ? "completed" : "partial";
        var now = DateTime.UtcNow;
        var existing = await db.PlacementResults
            .SingleOrDefaultAsync(r => r.SessionId == sessionId, ct);
        if (existing is not null)
        {
            existing.ResultJson = resultJson;
            existing.RulesetVersion = rulesetVersion;
            existing.Status = rowStatus;
            existing.UpdatedAt = now;
        }
        else
        {
            db.PlacementResults.Add(new PlacementResult
            {
                Id = $"place_{Guid.NewGuid():N}",
                LearnerUserId = learnerId,
                SessionId = sessionId,
                RulesetVersion = rulesetVersion,
                ResultJson = resultJson,
                Status = rowStatus,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }
        await db.SaveChangesAsync(ct);
    }

    private static string? StringProperty(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object
           && element.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
