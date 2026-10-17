using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;
using OetLearner.Api.Services.FreeSamples;

namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>
/// Admin-owned settings and access rules for the Paper-Based format. Resolution order for "may this
/// candidate use Paper-Based": user rule, then plan (package) rule, then profession rule, then the
/// global switch. A rule can switch the format on where the global switch is off and off where it is on.
/// </summary>
public interface IWritingPaperSettingsService
{
    Task<WritingPaperSettings> GetAsync(CancellationToken ct);
    Task<WritingPaperSettings> UpdateAsync(WritingPaperSettingsUpdateRequest request, string adminId, CancellationToken ct);
    Task<(bool Enabled, string? Reason)> ResolveAccessAsync(string userId, string profession, CancellationToken ct);
    Task<IReadOnlyList<WritingPaperAccessRule>> ListRulesAsync(CancellationToken ct);
    Task<WritingPaperAccessRule> UpsertRuleAsync(WritingPaperAccessRuleUpsertRequest request, string adminId, CancellationToken ct);
    Task<bool> DeleteRuleAsync(Guid id, string adminId, CancellationToken ct);
}

public sealed class WritingPaperSettingsService(
    LearnerDbContext db,
    IEffectiveEntitlementResolver entitlementResolver,
    TimeProvider clock) : IWritingPaperSettingsService
{
    public const string RuleProfession = "profession";
    public const string RulePlan = "plan";
    public const string RuleUser = "user";

    public async Task<WritingPaperSettings> GetAsync(CancellationToken ct)
    {
        var row = await db.WritingPaperSettingsRows.AsNoTracking().FirstOrDefaultAsync(x => x.Id == "default", ct);
        if (row is not null) return row;

        var created = new WritingPaperSettings { Id = "default", UpdatedAt = clock.GetUtcNow() };
        db.WritingPaperSettingsRows.Add(created);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two first reads raced: the other insert won.
            db.Entry(created).State = EntityState.Detached;
        }
        return await db.WritingPaperSettingsRows.AsNoTracking().FirstAsync(x => x.Id == "default", ct);
    }

    public async Task<WritingPaperSettings> UpdateAsync(WritingPaperSettingsUpdateRequest request, string adminId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        await GetAsync(ct); // make sure the singleton exists
        var row = await db.WritingPaperSettingsRows.FirstAsync(x => x.Id == "default", ct);
        var changed = new List<string>();

        void Set<T>(string name, T? incoming, T current, Action<T> apply) where T : struct
        {
            if (incoming is null || EqualityComparer<T>.Default.Equals(incoming.Value, current)) return;
            apply(incoming.Value);
            changed.Add(name);
        }

        Set("GlobalEnabled", request.GlobalEnabled, row.GlobalEnabled, v => row.GlobalEnabled = v);
        Set("UploadSeconds", Range(request.UploadSeconds, 300, 3600, "uploadSeconds"), row.UploadSeconds, v => row.UploadSeconds = v);
        Set("LateGraceMinutes", Range(request.LateGraceMinutes, 0, 10080, "lateGraceMinutes"), row.LateGraceMinutes, v => row.LateGraceMinutes = v);
        Set("MaxPages", Range(request.MaxPages, 1, 10, "maxPages"), row.MaxPages, v => row.MaxPages = v);
        Set("MaxTotalBytes", Range(request.MaxTotalBytes, 1L * 1024 * 1024, 100L * 1024 * 1024, "maxTotalBytes"), row.MaxTotalBytes, v => row.MaxTotalBytes = v);
        Set("OcrTimeoutSeconds", Range(request.OcrTimeoutSeconds, 10, 300, "ocrTimeoutSeconds"), row.OcrTimeoutSeconds, v => row.OcrTimeoutSeconds = v);
        Set("OcrMaxRetries", Range(request.OcrMaxRetries, 0, 5, "ocrMaxRetries"), row.OcrMaxRetries, v => row.OcrMaxRetries = v);
        Set("FallbackEnabled", request.FallbackEnabled, row.FallbackEnabled, v => row.FallbackEnabled = v);
        Set("SecondReadEnabled", request.SecondReadEnabled, row.SecondReadEnabled, v => row.SecondReadEnabled = v);
        Set("DriftThresholdPercent", Range(request.DriftThresholdPercent, 1, 50, "driftThresholdPercent"), row.DriftThresholdPercent, v => row.DriftThresholdPercent = v);
        Set("RetentionDays", Range(request.RetentionDays, 7, 3650, "retentionDays"), row.RetentionDays, v => row.RetentionDays = v);
        Set("HandoffTokenMinutes", Range(request.HandoffTokenMinutes, 5, 60, "handoffTokenMinutes"), row.HandoffTokenMinutes, v => row.HandoffTokenMinutes = v);

        if (changed.Count > 0)
        {
            row.UpdatedAt = clock.GetUtcNow();
            row.UpdatedBy = adminId;
            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"aud-{Guid.NewGuid():N}",
                OccurredAt = row.UpdatedAt,
                ActorId = adminId,
                ActorName = adminId,
                Action = "writing.paper.settings_updated",
                ResourceType = "WritingPaperSettings",
                ResourceId = "default",
                Details = "{\"changed\":[" + string.Join(",", changed.Select(c => "\"" + c + "\"")) + "]}",
            });
            await db.SaveChangesAsync(ct);
        }

        return await db.WritingPaperSettingsRows.AsNoTracking().FirstAsync(x => x.Id == "default", ct);
    }

    private static T? Range<T>(T? value, T min, T max, string field) where T : struct, IComparable<T>
    {
        if (value is null) return null;
        if (value.Value.CompareTo(min) < 0 || value.Value.CompareTo(max) > 0)
        {
            throw ApiException.Validation("writing_paper_setting_out_of_range", $"{field} must be between {min} and {max}.");
        }
        return value;
    }

    public async Task<(bool Enabled, string? Reason)> ResolveAccessAsync(string userId, string profession, CancellationToken ct)
    {
        var settings = await GetAsync(ct);
        var professionKey = FreeSampleService.NormalizeProfession(profession);

        string? planKey = null;
        try
        {
            var snapshot = await entitlementResolver.ResolveAsync(userId, ct);
            planKey = string.IsNullOrWhiteSpace(snapshot.PlanCode) ? null : snapshot.PlanCode.Trim().ToLowerInvariant();
        }
        catch (Exception)
        {
            // Entitlement lookup trouble must not hide the format from everyone: fall through to profession/global.
        }

        var keys = new List<string> { userId };
        if (planKey is not null) keys.Add(planKey);
        if (professionKey.Length > 0) keys.Add(professionKey);

        var rules = await db.WritingPaperAccessRules.AsNoTracking()
            .Where(r => keys.Contains(r.Key))
            .ToListAsync(ct);

        WritingPaperAccessRule? Pick(string scope, string? key)
            => key is null ? null : rules.FirstOrDefault(r => r.Scope == scope && string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase));

        var decision = Pick(RuleUser, userId) ?? Pick(RulePlan, planKey) ?? Pick(RuleProfession, professionKey);
        if (decision is not null)
        {
            return decision.Enabled
                ? (true, null)
                : (false, "Paper-Based Writing is not available for your account right now.");
        }

        return settings.GlobalEnabled
            ? (true, null)
            : (false, "Paper-Based Writing is not available right now.");
    }

    public async Task<IReadOnlyList<WritingPaperAccessRule>> ListRulesAsync(CancellationToken ct)
        => await db.WritingPaperAccessRules.AsNoTracking()
            .OrderBy(r => r.Scope).ThenBy(r => r.Key)
            .ToListAsync(ct);

    public async Task<WritingPaperAccessRule> UpsertRuleAsync(WritingPaperAccessRuleUpsertRequest request, string adminId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = (request.Scope ?? string.Empty).Trim().ToLowerInvariant();
        if (scope is not (RuleProfession or RulePlan or RuleUser))
        {
            throw ApiException.Validation("writing_paper_rule_scope_invalid", "Scope must be profession, plan or user.");
        }
        var rawKey = (request.Key ?? string.Empty).Trim();
        if (rawKey.Length == 0 || rawKey.Length > 128)
        {
            throw ApiException.Validation("writing_paper_rule_key_invalid", "Key is required (128 characters at most).");
        }
        var key = scope == RuleUser ? rawKey : scope == RuleProfession ? FreeSampleService.NormalizeProfession(rawKey) : rawKey.ToLowerInvariant();

        var now = clock.GetUtcNow();
        var existing = await db.WritingPaperAccessRules.FirstOrDefaultAsync(r => r.Scope == scope && r.Key == key, ct);
        var before = existing?.Enabled;
        if (existing is null)
        {
            existing = new WritingPaperAccessRule { Id = Guid.NewGuid(), Scope = scope, Key = key };
            db.WritingPaperAccessRules.Add(existing);
        }
        existing.Enabled = request.Enabled;
        existing.Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim()[..Math.Min(256, request.Note.Trim().Length)];
        existing.UpdatedAt = now;
        existing.UpdatedBy = adminId;

        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = adminId,
            ActorName = adminId,
            Action = "writing.paper.rule_upserted",
            ResourceType = "WritingPaperAccessRule",
            ResourceId = existing.Id.ToString("N"),
            Details = System.Text.Json.JsonSerializer.Serialize(new { scope, key, enabled = request.Enabled, before }),
        });
        await db.SaveChangesAsync(ct);
        return existing;
    }

    public async Task<bool> DeleteRuleAsync(Guid id, string adminId, CancellationToken ct)
    {
        var row = await db.WritingPaperAccessRules.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (row is null) return false;
        db.WritingPaperAccessRules.Remove(row);
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud-{Guid.NewGuid():N}",
            OccurredAt = clock.GetUtcNow(),
            ActorId = adminId,
            ActorName = adminId,
            Action = "writing.paper.rule_deleted",
            ResourceType = "WritingPaperAccessRule",
            ResourceId = id.ToString("N"),
            Details = System.Text.Json.JsonSerializer.Serialize(new { row.Scope, row.Key }),
        });
        await db.SaveChangesAsync(ct);
        return true;
    }
}
