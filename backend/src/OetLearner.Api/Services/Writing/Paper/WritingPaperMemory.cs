using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>
/// The verified handwriting memory (owner directive 13 Nov 2026). It is a reviewed image-to-transcription example library, never a dictionary
/// autocorrect rule: an entry says "on THIS photograph, in THIS place, the owner decided the word is X", with the readings the reads gave.
/// Three layers, strongest first:
/// <list type="bullet">
/// <item><b>Exact</b>: the same photograph and the same crop is settled from the entry, so the owner is never asked twice for identical evidence.</item>
/// <item><b>Writer</b>: the same candidate's earlier verified words with the same readings are supporting evidence for the blind re-read only.</item>
/// <item><b>Global</b>: another candidate's entry is compared in SHADOW mode (each later owner decision on the same readings counts as agreeing or
/// not) and settles a word only when the admin has switched reuse on, the entry has enough agreements and none against, the word is not a date, dose,
/// frequency, ratio, number or negation, and the blind re-read of THIS photograph gives the same word.</item>
/// </list>
/// Nothing here changes what a word is called by its meaning, and nothing writes a letter or an image: only the short word, one or two
/// neighbouring words and a fingerprint of the page photograph.
/// </summary>
public sealed class WritingPaperVerifiedWordStore(LearnerDbContext db, TimeProvider clock)
{
    private const int MaxHitIds = 30;
    private const int MaxHistoryChars = 1800;

    public async Task<WritingPaperVerifiedWord?> FindExactAsync(string pageSha, string boxKey, string altKey, string context, CancellationToken ct)
    {
        var rows = await db.WritingPaperVerifiedWords
            .Where(w => w.Status == "active" && w.PageSha256 == pageSha && w.BoxKey == boxKey && w.AltKey == altKey)
            .OrderByDescending(w => w.ReviewedAt)
            .Take(5)
            .ToListAsync(ct);
        // When the crop position was unknown, the neighbouring words must match as well.
        return rows.FirstOrDefault(w => boxKey != "none" || string.Equals(w.Context, context, StringComparison.Ordinal));
    }

    public Task<WritingPaperVerifiedWord?> FindWriterAsync(string userId, string altKey, CancellationToken ct)
        => db.WritingPaperVerifiedWords
            .Where(w => w.Status == "active" && w.UserId == userId && w.AltKey == altKey
                && w.Decision != "illegible" && w.Decision != "remove" && w.Decision != "crossed_out")
            .OrderByDescending(w => w.ReviewedAt)
            .FirstOrDefaultAsync(ct);

    public Task<WritingPaperVerifiedWord?> FindGlobalAsync(string altKey, string excludeUserId, CancellationToken ct)
        => db.WritingPaperVerifiedWords
            .Where(w => w.Status == "active" && w.AltKey == altKey && w.UserId != excludeUserId && !w.HighRisk
                && w.Decision != "illegible" && w.Decision != "remove" && w.Decision != "crossed_out")
            .OrderByDescending(w => w.ShadowAgreements)
            .ThenByDescending(w => w.ReviewedAt)
            .FirstOrDefaultAsync(ct);

    public async Task RecordHitAsync(WritingPaperVerifiedWord entry, string layer, Guid attemptId, CancellationToken ct)
    {
        if (layer == "global") entry.GlobalAutoHits++;
        else entry.ExactHits++;
        AppendHit(entry, attemptId);
        await db.SaveChangesAsync(ct);
    }

    public async Task RecordWriterHitAsync(string userId, string altKey, Guid attemptId, CancellationToken ct)
    {
        var entry = await FindWriterAsync(userId, altKey, ct);
        if (entry is null) return;
        entry.WriterHits++;
        AppendHit(entry, attemptId);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Saves the owner's decision on one word as a verified example, and, in shadow mode, scores the other candidate's entry that this
    /// word matched (agreed or disagreed with the owner). Returns null when the memory is off or the word has no key.
    /// </summary>
    public async Task<WritingPaperVerifiedWord?> SaveDecisionAsync(
        WritingPaperAttempt attempt, WordReviewItem item, string decision, string reviewerId, string pipelineVersion, CancellationToken ct, bool save = true)
    {
        if (!Tunables.WritingPaperMemoryEnabled.Value || string.IsNullOrWhiteSpace(item.AltKey)) return null;
        var now = clock.GetUtcNow();
        var ownerText = decision is "confirm" or "enter" ? (item.ResolvedText ?? string.Empty) : string.Empty;
        // A decision longer than the stored word is never saved truncated: a later exact match would write the cut text into a letter.
        if (ownerText.Length > 300) return null;

        if (item.ShadowMemoryId is { } shadowId)
        {
            var shadow = await db.WritingPaperVerifiedWords.FirstOrDefaultAsync(w => w.Id == shadowId, ct);
            if (shadow is not null && shadow.Status == "active")
            {
                var agrees = WritingPaperWordRules.Same(shadow.ConfirmedText, ownerText);
                if (agrees) shadow.ShadowAgreements++;
                else shadow.ShadowDisagreements++;
                shadow.HistoryJson = AppendHistory(shadow.HistoryJson, $"{now:yyyy-MM-dd HH:mm} shadow test: the owner's later decision on the same readings {(agrees ? "agreed" : "disagreed")}");
            }
        }

        var row = new WritingPaperVerifiedWord
        {
            Id = Guid.NewGuid(),
            UserId = attempt.UserId,
            AttemptId = attempt.Id,
            PageNo = item.Page,
            PageSha256 = item.PageSha256 ?? string.Empty,
            BoxKey = string.IsNullOrWhiteSpace(item.BoxKey) ? "none" : item.BoxKey,
            Kind = Clip(item.Kind, 24),
            HighRisk = item.HighRisk,
            AltKey = Clip(item.AltKey, 200),
            AlternativesJson = Clip(JsonSerializer.Serialize(new[] { item.Text }.Concat(item.Alternatives).Take(6).Select(a => Clip(a, 80))), 1000),
            Context = Clip(WritingPaperWordRules.ContextOf(item.Before, item.After), 200),
            ConfirmedText = Clip(ownerText, 300),
            Decision = Clip(decision, 16),
            ReviewerId = Clip(reviewerId, 64),
            ReviewedAt = now,
            PipelineVersion = Clip(pipelineVersion, 64),
            Status = "active",
            HistoryJson = AppendHistory("[]", $"{now:yyyy-MM-dd HH:mm} owner {decision}"),
            RetentionStatus = "retained",
        };
        db.WritingPaperVerifiedWords.Add(row);
        if (save) await db.SaveChangesAsync(ct);
        return row;
    }

    /// <summary>
    /// Retracts an entry (the owner changed or withdrew the decision): it stops matching at once and is kept for the audit trail. Returns
    /// the attempts it had settled, so they can be re-checked.
    /// </summary>
    public async Task<(WritingPaperVerifiedWord? Entry, IReadOnlyList<Guid> Impacted)> DisableAsync(Guid id, string adminId, string? reason, CancellationToken ct)
    {
        var entry = await db.WritingPaperVerifiedWords.FirstOrDefaultAsync(w => w.Id == id, ct);
        if (entry is null) return (null, []);
        if (entry.Status != "disabled")
        {
            var now = clock.GetUtcNow();
            entry.Status = "disabled";
            entry.DisabledAt = now;
            entry.DisabledBy = Clip(adminId, 64);
            entry.DisabledReason = string.IsNullOrWhiteSpace(reason) ? null : Clip(reason.Trim(), 300);
            entry.HistoryJson = AppendHistory(entry.HistoryJson, $"{now:yyyy-MM-dd HH:mm} disabled{(string.IsNullOrWhiteSpace(reason) ? string.Empty : ": " + Clip(reason.Trim(), 120))}");
            await db.SaveChangesAsync(ct);
        }
        return (entry, ParseIds(entry.HitAttemptsJson));
    }

    public static IReadOnlyList<Guid> ParseIds(string? json)
    {
        try
        {
            return (JsonSerializer.Deserialize<List<string>>(string.IsNullOrWhiteSpace(json) ? "[]" : json) ?? [])
                .Select(s => Guid.TryParse(s, out var g) ? g : Guid.Empty)
                .Where(g => g != Guid.Empty)
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static void AppendHit(WritingPaperVerifiedWord entry, Guid attemptId)
    {
        var ids = ParseIds(entry.HitAttemptsJson).ToList();
        if (!ids.Contains(attemptId)) ids.Add(attemptId);
        entry.HitAttemptsJson = JsonSerializer.Serialize(ids.Skip(Math.Max(0, ids.Count - MaxHitIds)).Select(g => g.ToString("N")));
    }

    private static string AppendHistory(string? json, string line)
    {
        List<string> lines;
        try
        {
            lines = JsonSerializer.Deserialize<List<string>>(string.IsNullOrWhiteSpace(json) ? "[]" : json) ?? [];
        }
        catch (JsonException)
        {
            lines = [];
        }
        lines.Add(Clip(line, 160));
        var text = JsonSerializer.Serialize(lines);
        while (text.Length > MaxHistoryChars && lines.Count > 1)
        {
            lines.RemoveAt(0);
            text = JsonSerializer.Serialize(lines);
        }
        return text;
    }

    private static string Clip(string? text, int max)
    {
        var t = text ?? string.Empty;
        return t.Length <= max ? t : t[..max];
    }
}

/// <summary>
/// Tells the owner, once per letter and round, that words are waiting (owner directive 13 Nov 2026). Only Super Admins can open or decide a task;
/// the alert goes to them (or to the addresses an admin chose), never to other staff by substitution. The message carries a count and a link, never
/// the candidate, the letter or a crop.
/// </summary>
public sealed class WritingPaperWordReviewNotifier(
    LearnerDbContext db,
    NotificationService notifications,
    ILogger<WritingPaperWordReviewNotifier> logger)
{
    /// <summary>True when at least one alert was created. Duplicate alerts for the same letter and round are suppressed by the notification dedupe key.</summary>
    public async Task<bool> NotifyAsync(Guid attemptId, int words, int round, bool reminder, CancellationToken ct)
    {
        try
        {
            var ids = await OwnerAccountIdsAsync(ct);
            if (ids.Count == 0)
            {
                logger.LogWarning("Paper word review {AttemptId}: no administrator could be told.", attemptId);
                return false;
            }
            var any = false;
            foreach (var id in ids)
            {
                var created = await notifications.CreateForAuthAccountAsync(
                    NotificationEventKey.AdminWritingPaperWordReview,
                    id,
                    ApplicationUserRoles.Admin,
                    "writing_paper_attempt",
                    attemptId.ToString("N"),
                    reminder ? $"reminder-{round}" : $"request-{round}",
                    new Dictionary<string, object?>
                    {
                        ["words"] = words,
                        ["attemptId"] = attemptId.ToString(),
                        ["reminder"] = reminder ? "yes" : "no",
                    },
                    true,
                    ct);
                any |= !string.IsNullOrWhiteSpace(created);
            }
            return any;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not alert the owner about paper word review {AttemptId}.", attemptId);
            return false;
        }
    }

    public async Task<IReadOnlyList<string>> OwnerAccountIdsAsync(CancellationToken ct)
    {
        var superIds = await db.AdminPermissionGrants.AsNoTracking()
            .Where(g => g.Permission == AdminPermissions.SystemAdmin)
            .Select(g => g.AdminUserId)
            .Distinct()
            .ToListAsync(ct);
        var accounts = db.ApplicationUserAccounts.AsNoTracking()
            .Where(a => a.Role == ApplicationUserRoles.Admin && a.DeletedAt == null && superIds.Contains(a.Id));
        var emails = Tunables.WritingPaperWordReviewOwnerEmails.Value;
        if (emails.Count > 0)
        {
            var wanted = emails.Select(e => e.Trim().ToUpperInvariant()).Where(e => e.Length > 0).ToList();
            accounts = accounts.Where(a => wanted.Contains(a.NormalizedEmail));
        }
        return await accounts.Select(a => a.Id).ToListAsync(ct);
    }
}
