using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services;

public sealed record ResolvedExamVersion(
    string ExamTypeCode,
    string VersionCode,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string SourceUrl);

public interface IExamVersionResolver
{
    /// <summary>
    /// The approved exam version in force on <paramref name="onDate"/>, or null when
    /// no approved row covers it. Never extrapolates: a gap between windows is
    /// "unknown", not the nearest version.
    /// </summary>
    Task<ResolvedExamVersion?> ResolveAsync(string examTypeCode, DateOnly onDate, CancellationToken ct);

    Task<IReadOnlyList<ExamVersion>> ListAsync(string? examTypeCode, CancellationToken ct);

    /// <summary>
    /// Upserts one approved version. Requires evidence: a non-empty source URL and
    /// verifier — an effective date nobody checked is a guessed official fact.
    /// </summary>
    Task<ExamVersion> UpsertAsync(ExamVersion version, string approverUserId, CancellationToken ct);

    Task<bool> DeleteAsync(Guid id, CancellationToken ct);
}

/// <summary>
/// F-004 (completion plan P04): effective-dated resolution of exam versions, shared
/// substrate for future exam packs (F-172). The teaching rule the plan sets is that
/// official effective dates are never guessed: this class only ever reports what an
/// approved, sourced row says, and "unknown" everywhere else.
/// </summary>
public sealed class ExamVersionResolver(LearnerDbContext db, TimeProvider clock) : IExamVersionResolver
{
    public async Task<ResolvedExamVersion?> ResolveAsync(string examTypeCode, DateOnly onDate, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(examTypeCode)) return null;

        var row = await db.ExamVersions.AsNoTracking()
            .Where(v => v.ExamTypeCode == examTypeCode
                        && v.EffectiveFrom <= onDate
                        && (v.EffectiveTo == null || v.EffectiveTo >= onDate))
            .OrderByDescending(v => v.EffectiveFrom)
            .Select(v => new ResolvedExamVersion(
                v.ExamTypeCode, v.VersionCode, v.EffectiveFrom, v.EffectiveTo, v.SourceUrl))
            .FirstOrDefaultAsync(ct);
        return row;
    }

    public async Task<IReadOnlyList<ExamVersion>> ListAsync(string? examTypeCode, CancellationToken ct)
    {
        var query = db.ExamVersions.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(examTypeCode)) query = query.Where(v => v.ExamTypeCode == examTypeCode);
        return await query
            .OrderBy(v => v.ExamTypeCode).ThenByDescending(v => v.EffectiveFrom)
            .Take(200)
            .ToListAsync(ct);
    }

    public async Task<ExamVersion> UpsertAsync(ExamVersion version, string approverUserId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version.ExamTypeCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(version.VersionCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(version.SourceUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(version.VerifiedByUserId);
        if (version.EffectiveTo is { } to && to < version.EffectiveFrom)
            throw ApiException.Validation("exam_version_window_invalid", "EffectiveTo cannot be before EffectiveFrom.");

        var now = clock.GetUtcNow();
        var existing = await db.ExamVersions
            .FirstOrDefaultAsync(v => v.ExamTypeCode == version.ExamTypeCode && v.VersionCode == version.VersionCode, ct);
        if (existing is null)
        {
            version.Id = Guid.NewGuid();
            version.CreatedAt = now;
            db.ExamVersions.Add(version);
        }
        else
        {
            existing.ExamFamilyCode = version.ExamFamilyCode;
            existing.EffectiveFrom = version.EffectiveFrom;
            existing.EffectiveTo = version.EffectiveTo;
            existing.SourceUrl = version.SourceUrl;
            existing.VerifiedByUserId = version.VerifiedByUserId;
            existing.VerifiedAt = version.VerifiedAt == default ? now : version.VerifiedAt;
            existing.Notes = version.Notes;
            existing.UpdatedAt = now;
            version = existing;
        }
        version.ApprovedByUserId = approverUserId;
        version.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return version;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct) =>
        await db.ExamVersions.Where(v => v.Id == id).ExecuteDeleteAsync(ct) > 0;
}
