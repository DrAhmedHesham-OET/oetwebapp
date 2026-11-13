using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Library;

// Clinical currency review (F17, AT-X12). Assets are tagged with the guidelines and drugs their content depends on. A scan lists tagged assets whose
// guideline review date has passed, or whose tag is on the "changed guidance" list an admin maintains, and puts each one in a queue for a qualified
// reviewer. Nothing here rewrites, changes or unpublishes content: a flag only ever asks a person to check, and a person who finds the content out of
// date creates a new version through the normal review and approval path. A tag, an alert and a flag are AiccDocument rows (currency_tag,
// currency_alert, currency_flag).

public static class AiccLibCurrencyTagTypes
{
    public const string Guideline = "guideline";
    public const string Drug = "drug";
    public const string Other = "other";
    public static readonly string[] All = [Guideline, Drug, Other];
}

public sealed class AiccLibCurrencyTagBody
{
    public string VersionId { get; set; } = "";
    public string AssetId { get; set; } = "";
    public string Tag { get; set; } = "";
    public string TagType { get; set; } = AiccLibCurrencyTagTypes.Guideline;
    public string? SourceLabel { get; set; }
    public string ReviewedUntil { get; set; } = "";
    public string? Note { get; set; }
    public string AddedBy { get; set; } = "";
}

public sealed class AiccLibCurrencyAlertBody
{
    public string Tag { get; set; } = "";
    public string? TagType { get; set; }
    public string ChangedOn { get; set; } = "";
    public string? Note { get; set; }
    public string AddedBy { get; set; } = "";
}

public sealed class AiccLibCurrencyFlagBody
{
    public string VersionId { get; set; } = "";
    public string AssetId { get; set; } = "";
    public string? AssetTitle { get; set; }
    public string TagId { get; set; } = "";
    public string Tag { get; set; } = "";
    public string TagType { get; set; } = AiccLibCurrencyTagTypes.Guideline;
    public string ReasonKey { get; set; } = "";
    public string ReasonKind { get; set; } = "";
    public string Reason { get; set; } = "";
    public string? AlertId { get; set; }
    public DateTimeOffset RaisedAt { get; set; }
    public string? Outcome { get; set; }
    public string? ResolvedBy { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public string? ResolutionNote { get; set; }
}

public sealed record AiccLibCurrencyTagRequest(string VersionId, string Tag, string? TagType, string? SourceLabel, string? ReviewedUntil, string? Note);

public sealed record AiccLibCurrencyAlertRequest(string Tag, string? TagType, string? ChangedOn, string? Note);

public sealed record AiccLibCurrencyTagView(
    string Id, string VersionId, string AssetId, string? AssetTitle, int? VersionNumber, string Tag, string TagType, string? SourceLabel,
    string ReviewedUntil, string Status, string? Note, DateTimeOffset CreatedAt);

public sealed record AiccLibCurrencyAlertView(string Id, string Tag, string? TagType, string ChangedOn, string? Note, string Status, DateTimeOffset CreatedAt);

public sealed record AiccLibCurrencyFlagView(
    string Id, string VersionId, string AssetId, string? AssetTitle, string Tag, string TagType, string ReasonKind, string Reason, string Status,
    string? Outcome, string? ResolutionNote, string? ResolvedBy, DateTimeOffset RaisedAt, DateTimeOffset? ResolvedAt);

public sealed record AiccLibCurrencyDue(string TagId, string VersionId, string AssetId, string? AssetTitle, string Tag, string ReviewedUntil, int DaysLeft);

public sealed record AiccLibCurrencyScan(
    DateTimeOffset ScannedAt, int TagsChecked, int NewFlags, bool Persisted, IReadOnlyList<AiccLibCurrencyFlagView> Flags, IReadOnlyList<AiccLibCurrencyDue> DueSoon);

public interface IAiccLibCurrency
{
    Task<IReadOnlyList<AiccLibCurrencyTagView>> ListTagsAsync(string? versionId, string? tag, int take, CancellationToken ct);
    Task<AiccLibCurrencyTagView> AddTagAsync(AiccLibCurrencyTagRequest request, AiccActor actor, CancellationToken ct);
    Task RemoveTagAsync(string tagId, string reason, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccLibCurrencyAlertView>> ListAlertsAsync(bool activeOnly, CancellationToken ct);
    Task<AiccLibCurrencyAlertView> AddAlertAsync(AiccLibCurrencyAlertRequest request, AiccActor actor, CancellationToken ct);
    Task RetireAlertAsync(string alertId, string reason, AiccActor actor, CancellationToken ct);

    /// <summary>Lists what a qualified reviewer must look at. With <paramref name="persist"/> new flags are added to the queue; without it nothing is written.</summary>
    Task<AiccLibCurrencyScan> ScanAsync(AiccActor actor, bool persist, CancellationToken ct);

    Task<IReadOnlyList<AiccLibCurrencyFlagView>> QueueAsync(string? status, int take, CancellationToken ct);

    /// <summary>A qualified reviewer's decision on one flag. It never changes the asset: "still current" extends the tag's review date, "update required" keeps
    /// the flag visible for an editor, "dismissed" closes it.</summary>
    Task<AiccLibCurrencyFlagView> ResolveFlagAsync(string flagId, string outcome, string note, string? newReviewedUntil, AiccActor actor, CancellationToken ct);
}

public sealed class AiccLibCurrencyService(LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit) : IAiccLibCurrency
{
    private const string Active = "active";
    private const string Removed = "removed";
    private const string Retired = "retired";
    private const string Open = "open";
    private const string UpdateRequired = "update_required";
    private const string Resolved = "resolved";
    private const string Dismissed = "dismissed";

    public static readonly string[] Outcomes = ["still_current", UpdateRequired, Dismissed];

    internal sealed record VersionInfo(string VersionId, string AssetId, string Title, int Number, string Status);

    private async Task<Dictionary<string, VersionInfo>> VersionInfoAsync(IEnumerable<string> versionIds, CancellationToken ct)
    {
        var result = new Dictionary<string, VersionInfo>(StringComparer.Ordinal);
        var ids = versionIds.Where(i => !string.IsNullOrEmpty(i)).Distinct(StringComparer.Ordinal).ToList();
        for (var offset = 0; offset < ids.Count; offset += 500)
        {
            var chunk = ids.Skip(offset).Take(500).ToList();
            var rows = await (from v in db.AiccAssetVersions.AsNoTracking()
                              join a in db.AiccAssets.AsNoTracking() on v.AssetId equals a.Id
                              where chunk.Contains(v.Id)
                              select new VersionInfo(v.Id, a.Id, a.Title, v.VersionNumber, v.Status)).ToListAsync(ct);
            foreach (var row in rows) result[row.VersionId] = row;
        }

        return result;
    }

    // ── Tags ────────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<AiccLibCurrencyTagView>> ListTagsAsync(string? versionId, string? tag, int take, CancellationToken ct)
    {
        var query = db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccLibDocumentKinds.CurrencyTag && d.Status == Active);
        if (!string.IsNullOrWhiteSpace(versionId))
        {
            var wanted = versionId.Trim();
            query = query.Where(d => d.RefId == wanted);
        }

        var docs = await query.OrderByDescending(d => d.CreatedAt).Take(Math.Clamp(take, 1, 500)).ToListAsync(ct);
        var views = new List<(AiccDocument Doc, AiccLibCurrencyTagBody Body)>();
        var tagKey = AiccLibText.NormKey(tag);
        foreach (var doc in docs)
        {
            var body = AiccLibDocs.Read<AiccLibCurrencyTagBody>(doc);
            if (tagKey.Length > 0 && !AiccLibText.NormKey(body.Tag).Contains(tagKey, StringComparison.Ordinal)) continue;
            views.Add((doc, body));
        }

        var info = await VersionInfoAsync(views.Select(v => v.Body.VersionId), ct);
        return views.Select(v => ToTagView(v.Doc, v.Body, info.GetValueOrDefault(v.Body.VersionId))).ToList();
    }

    public async Task<AiccLibCurrencyTagView> AddTagAsync(AiccLibCurrencyTagRequest request, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Tagging content needs the Content Editor role.");
        var tagText = AiccLibText.Collapse(request.Tag);
        var tagType = string.IsNullOrWhiteSpace(request.TagType) ? AiccLibCurrencyTagTypes.Guideline : request.TagType.Trim().ToLowerInvariant();
        var problems = new List<ApiFieldError>();
        if (tagText.Length < 2 || tagText.Length > 120) problems.Add(new ApiFieldError("tag", "invalid", "A tag of 2 to 120 characters is required, for example a guideline or drug name."));
        if (!AiccLibCurrencyTagTypes.All.Contains(tagType, StringComparer.Ordinal)) problems.Add(new ApiFieldError("tagType", "invalid", "The tag type must be guideline, drug or other."));
        if ((request.SourceLabel?.Length ?? 0) > 200) problems.Add(new ApiFieldError("sourceLabel", "too_long", "At most 200 characters."));
        if ((request.Note?.Length ?? 0) > 500) problems.Add(new ApiFieldError("note", "too_long", "At most 500 characters."));
        DateOnly reviewedUntil;
        if (string.IsNullOrWhiteSpace(request.ReviewedUntil)) reviewedUntil = AiccLibDates.Today().AddDays(Tunables.AiccLibCurrencyDefaultReviewDays.Value);
        else if (!AiccLibDates.TryParse(request.ReviewedUntil, out reviewedUntil)) problems.Add(new ApiFieldError("reviewedUntil", "invalid", "Use the date format yyyy-MM-dd."));
        if (problems.Count > 0) throw ApiException.Validation("aicc_currency_tag_invalid", "The tag is not valid.", problems);

        var versionId = (request.VersionId ?? "").Trim();
        var info = (await VersionInfoAsync([versionId], ct)).GetValueOrDefault(versionId)
                   ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");

        return await tx.RunAsync(async () =>
        {
            var existing = await db.AiccDocuments.AsNoTracking()
                .Where(d => d.Kind == AiccLibDocumentKinds.CurrencyTag && d.RefId == versionId && d.Status == Active).ToListAsync(ct);
            var key = AiccLibText.NormKey(tagText);
            if (existing.Any(d => AiccLibText.NormKey(AiccLibDocs.Read<AiccLibCurrencyTagBody>(d).Tag) == key))
                throw ApiException.Conflict("aicc_currency_tag_exists", "This version already carries that tag.");

            var body = new AiccLibCurrencyTagBody
            {
                VersionId = versionId, AssetId = info.AssetId, Tag = tagText, TagType = tagType, SourceLabel = AiccLibText.Blank(request.SourceLabel),
                ReviewedUntil = AiccLibDates.Text(reviewedUntil), Note = AiccLibText.Blank(request.Note), AddedBy = actor.Name,
            };
            var doc = AiccLibDocs.Add(db, AiccLibDocumentKinds.CurrencyTag, versionId, Active, body, actor.Id);
            await audit.AppendAsync(actor, "currency.tag_added", "asset_version", versionId, null,
                new { tagId = doc.Id, body.Tag, body.TagType, body.ReviewedUntil }, null, ct);
            await db.SaveChangesAsync(ct);
            return ToTagView(doc, body, info);
        }, ct);
    }

    public async Task RemoveTagAsync(string tagId, string reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Removing a tag needs the Content Editor role.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3) throw ApiException.Validation("aicc_reason_required", "A reason is required.");

        await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == tagId && d.Kind == AiccLibDocumentKinds.CurrencyTag, ct)
                      ?? throw ApiException.NotFound("aicc_currency_tag_not_found", "That tag does not exist.");
            if (doc.Status != Active) throw ApiException.Conflict("aicc_currency_tag_removed", "That tag was already removed.");
            var body = AiccLibDocs.Read<AiccLibCurrencyTagBody>(doc);
            AiccLibDocs.Update(doc, body, Removed);
            await audit.AppendAsync(actor, "currency.tag_removed", "asset_version", body.VersionId, new { tagId, body.Tag }, null, reason.Trim(), ct);
            await db.SaveChangesAsync(ct);
        }, ct);
    }

    // ── Changed-guidance list ───────────────────────────────────────────────

    public async Task<IReadOnlyList<AiccLibCurrencyAlertView>> ListAlertsAsync(bool activeOnly, CancellationToken ct)
    {
        var query = db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccLibDocumentKinds.CurrencyAlert);
        if (activeOnly) query = query.Where(d => d.Status == Active);
        var docs = await query.OrderByDescending(d => d.CreatedAt).Take(500).ToListAsync(ct);
        return docs.Select(d => ToAlertView(d, AiccLibDocs.Read<AiccLibCurrencyAlertBody>(d))).ToList();
    }

    public async Task<AiccLibCurrencyAlertView> AddAlertAsync(AiccLibCurrencyAlertRequest request, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Maintaining the changed-guidance list needs the Content Editor role.");
        var tagText = AiccLibText.Collapse(request.Tag);
        var tagType = string.IsNullOrWhiteSpace(request.TagType) ? null : request.TagType.Trim().ToLowerInvariant();
        var problems = new List<ApiFieldError>();
        if (tagText.Length < 2 || tagText.Length > 120) problems.Add(new ApiFieldError("tag", "invalid", "A tag of 2 to 120 characters is required."));
        if (tagType is not null && !AiccLibCurrencyTagTypes.All.Contains(tagType, StringComparer.Ordinal)) problems.Add(new ApiFieldError("tagType", "invalid", "The tag type must be guideline, drug or other."));
        if ((request.Note?.Length ?? 0) > 500) problems.Add(new ApiFieldError("note", "too_long", "At most 500 characters."));
        DateOnly changedOn;
        if (string.IsNullOrWhiteSpace(request.ChangedOn)) changedOn = AiccLibDates.Today();
        else if (!AiccLibDates.TryParse(request.ChangedOn, out changedOn)) problems.Add(new ApiFieldError("changedOn", "invalid", "Use the date format yyyy-MM-dd."));
        if (problems.Count > 0) throw ApiException.Validation("aicc_currency_alert_invalid", "The entry is not valid.", problems);

        return await tx.RunAsync(async () =>
        {
            var body = new AiccLibCurrencyAlertBody
            {
                Tag = tagText, TagType = tagType, ChangedOn = AiccLibDates.Text(changedOn), Note = AiccLibText.Blank(request.Note), AddedBy = actor.Name,
            };
            var doc = AiccLibDocs.Add(db, AiccLibDocumentKinds.CurrencyAlert, null, Active, body, actor.Id);
            await audit.AppendAsync(actor, "currency.alert_added", "currency_alert", doc.Id, null, new { body.Tag, body.TagType, body.ChangedOn }, null, ct);
            await db.SaveChangesAsync(ct);
            return ToAlertView(doc, body);
        }, ct);
    }

    public async Task RetireAlertAsync(string alertId, string reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Maintaining the changed-guidance list needs the Content Editor role.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3) throw ApiException.Validation("aicc_reason_required", "A reason is required.");

        await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == alertId && d.Kind == AiccLibDocumentKinds.CurrencyAlert, ct)
                      ?? throw ApiException.NotFound("aicc_currency_alert_not_found", "That entry does not exist.");
            if (doc.Status != Active) throw ApiException.Conflict("aicc_currency_alert_retired", "That entry was already retired.");
            var body = AiccLibDocs.Read<AiccLibCurrencyAlertBody>(doc);
            AiccLibDocs.Update(doc, body, Retired);
            await audit.AppendAsync(actor, "currency.alert_retired", "currency_alert", doc.Id, new { body.Tag }, null, reason.Trim(), ct);
            await db.SaveChangesAsync(ct);
        }, ct);
    }

    // ── Scan and queue ──────────────────────────────────────────────────────

    public async Task<AiccLibCurrencyScan> ScanAsync(AiccActor actor, bool persist, CancellationToken ct)
    {
        if (persist && !actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Adding scan results to the review queue needs the Content Editor role.");
        var today = AiccLibDates.Today();
        var warnDays = Tunables.AiccLibCurrencyWarnDays.Value;

        var tagDocs = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccLibDocumentKinds.CurrencyTag && d.Status == Active).ToListAsync(ct);
        var tags = tagDocs.Select(d => (Doc: d, Body: AiccLibDocs.Read<AiccLibCurrencyTagBody>(d))).ToList();
        var alertDocs = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccLibDocumentKinds.CurrencyAlert && d.Status == Active).ToListAsync(ct);
        var alerts = alertDocs.Select(d => (Doc: d, Body: AiccLibDocs.Read<AiccLibCurrencyAlertBody>(d))).ToList();
        var flagDocs = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccLibDocumentKinds.CurrencyFlag).ToListAsync(ct);
        var existing = new Dictionary<string, (AiccDocument Doc, AiccLibCurrencyFlagBody Body)>(StringComparer.Ordinal);
        foreach (var flagDoc in flagDocs)
        {
            var flagBody = AiccLibDocs.Read<AiccLibCurrencyFlagBody>(flagDoc);
            existing[FlagKey(flagBody.VersionId, flagBody.TagId, flagBody.ReasonKey)] = (flagDoc, flagBody);
        }

        var info = await VersionInfoAsync(tags.Select(t => t.Body.VersionId), ct);
        var views = new List<AiccLibCurrencyFlagView>();
        var fresh = new List<AiccLibCurrencyFlagBody>();
        var dueSoon = new List<AiccLibCurrencyDue>();
        var checkedTags = 0;

        foreach (var (tagDoc, tagBody) in tags)
        {
            if (!info.TryGetValue(tagBody.VersionId, out var version)) continue;
            // Only content that is approved, staged or published is in use; a draft is reviewed before it is approved anyway.
            if (!AiccLibStatuses.IsExportable(version.Status)) continue;
            if (!AiccLibDates.TryParse(tagBody.ReviewedUntil, out var until)) continue;
            checkedTags++;

            var reasons = new List<(string Key, string Kind, string Reason, string? AlertId)>();
            if (until < today)
                reasons.Add(($"expired:{tagBody.ReviewedUntil}", "review_expired", $"The guideline review date ({tagBody.ReviewedUntil}) has passed for '{tagBody.Tag}'.", null));
            else if (warnDays > 0 && until.DayNumber - today.DayNumber <= warnDays)
                dueSoon.Add(new AiccLibCurrencyDue(tagDoc.Id, tagBody.VersionId, tagBody.AssetId, version.Title, tagBody.Tag, tagBody.ReviewedUntil, until.DayNumber - today.DayNumber));

            var tagKey = AiccLibText.NormKey(tagBody.Tag);
            foreach (var (alertDoc, alertBody) in alerts)
            {
                if (AiccLibText.NormKey(alertBody.Tag) != tagKey) continue;
                if (!string.IsNullOrEmpty(alertBody.TagType) && !string.Equals(alertBody.TagType, tagBody.TagType, StringComparison.Ordinal)) continue;
                var note = string.IsNullOrWhiteSpace(alertBody.Note) ? "" : $" ({alertBody.Note})";
                reasons.Add(($"alert:{alertDoc.Id}", "guidance_changed", $"Guidance for '{tagBody.Tag}' was marked as changed on {alertBody.ChangedOn}{note}.", alertDoc.Id));
            }

            foreach (var reason in reasons)
            {
                var key = FlagKey(tagBody.VersionId, tagDoc.Id, reason.Key);
                if (existing.TryGetValue(key, out var found))
                {
                    views.Add(ToFlagView(found.Doc, found.Body));
                    continue;
                }

                var body = new AiccLibCurrencyFlagBody
                {
                    VersionId = tagBody.VersionId, AssetId = tagBody.AssetId, AssetTitle = version.Title, TagId = tagDoc.Id, Tag = tagBody.Tag, TagType = tagBody.TagType,
                    ReasonKey = reason.Key, ReasonKind = reason.Kind, Reason = reason.Reason, AlertId = reason.AlertId, RaisedAt = DateTimeOffset.UtcNow,
                };
                fresh.Add(body);
            }
        }

        if (persist && fresh.Count > 0)
        {
            await tx.RunAsync(async () =>
            {
                foreach (var body in fresh)
                {
                    var doc = AiccLibDocs.Add(db, AiccLibDocumentKinds.CurrencyFlag, body.VersionId, Open, body, actor.Id);
                    views.Add(ToFlagView(doc, body));
                }

                await audit.AppendAsync(actor, "currency.scan", "currency_scan", "library", null,
                    new { tagsChecked = checkedTags, newFlags = fresh.Count }, "Clinical currency scan: flagged content goes to a qualified reviewer; nothing is changed or unpublished.", ct);
                await db.SaveChangesAsync(ct);
            }, ct);
        }
        else
        {
            // A dry run shows what would be queued, without ids.
            foreach (var body in fresh)
                views.Add(new AiccLibCurrencyFlagView("", body.VersionId, body.AssetId, body.AssetTitle, body.Tag, body.TagType, body.ReasonKind, body.Reason,
                    "would_open", null, null, null, body.RaisedAt, null));
        }

        return new AiccLibCurrencyScan(DateTimeOffset.UtcNow, checkedTags, fresh.Count, persist, views, dueSoon.OrderBy(d => d.DaysLeft).ToList());
    }

    public async Task<IReadOnlyList<AiccLibCurrencyFlagView>> QueueAsync(string? status, int take, CancellationToken ct)
    {
        var query = db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccLibDocumentKinds.CurrencyFlag);
        var wanted = (status ?? "").Trim().ToLowerInvariant();
        if (wanted == "all")
        {
            // every flag
        }
        else if (wanted.Length > 0)
        {
            query = query.Where(d => d.Status == wanted);
        }
        else
        {
            query = query.Where(d => d.Status == Open || d.Status == UpdateRequired);
        }

        var docs = await query.OrderByDescending(d => d.CreatedAt).Take(Math.Clamp(take, 1, 500)).ToListAsync(ct);
        return docs.Select(d => ToFlagView(d, AiccLibDocs.Read<AiccLibCurrencyFlagBody>(d))).ToList();
    }

    public async Task<AiccLibCurrencyFlagView> ResolveFlagAsync(
        string flagId, string outcome, string note, string? newReviewedUntil, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsHuman) throw ApiException.Forbidden("aicc_forbidden", "Only a person can resolve a currency flag.");
        var chosen = (outcome ?? "").Trim().ToLowerInvariant();
        if (!Outcomes.Contains(chosen, StringComparer.Ordinal))
            throw ApiException.Validation("aicc_currency_outcome_invalid", "The outcome must be still_current, update_required or dismissed.");
        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length < 10)
            throw ApiException.Validation("aicc_currency_note_required", "A note of at least 10 characters is required: say what you checked and against which guidance.");
        if (note.Length > 1000) throw ApiException.Validation("aicc_currency_note_long", "The note may be at most 1000 characters.");

        DateOnly extended = default;
        if (chosen == "still_current")
        {
            if (!AiccLibDates.TryParse(newReviewedUntil, out extended) || extended <= AiccLibDates.Today())
                throw ApiException.Validation("aicc_currency_date_required", "A 'still current' decision needs a new review-until date in the future (yyyy-MM-dd).");
        }

        return await tx.RunAsync(async () =>
        {
            var flagDoc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == flagId && d.Kind == AiccLibDocumentKinds.CurrencyFlag, ct)
                          ?? throw ApiException.NotFound("aicc_currency_flag_not_found", "That flag does not exist.");
            if (flagDoc.Status is not (Open or UpdateRequired))
                throw ApiException.Conflict("aicc_currency_flag_closed", $"That flag is already {flagDoc.Status}.");
            var body = AiccLibDocs.Read<AiccLibCurrencyFlagBody>(flagDoc);

            if (chosen == "still_current")
            {
                var tagDoc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == body.TagId && d.Kind == AiccLibDocumentKinds.CurrencyTag, ct);
                if (tagDoc is not null)
                {
                    var tagBody = AiccLibDocs.Read<AiccLibCurrencyTagBody>(tagDoc);
                    tagBody.ReviewedUntil = AiccLibDates.Text(extended);
                    AiccLibDocs.Update(tagDoc, tagBody, null);
                }
            }

            var status = chosen switch
            {
                "still_current" => Resolved,
                UpdateRequired => UpdateRequired,
                _ => Dismissed,
            };
            body.Outcome = chosen;
            body.ResolvedBy = actor.Name;
            body.ResolvedAt = DateTimeOffset.UtcNow;
            body.ResolutionNote = note.Trim();
            AiccLibDocs.Update(flagDoc, body, status);
            await audit.AppendAsync(actor, "currency.flag_resolved", "asset_version", body.VersionId, new { flagId, body.Tag },
                new { outcome = chosen, status, newReviewedUntil = chosen == "still_current" ? AiccLibDates.Text(extended) : null }, note.Trim(), ct);
            await db.SaveChangesAsync(ct);
            return ToFlagView(flagDoc, body);
        }, ct);
    }

    // ── views ───────────────────────────────────────────────────────────────

    private static string FlagKey(string versionId, string tagId, string reasonKey) => $"{versionId}|{tagId}|{reasonKey}";

    private static AiccLibCurrencyTagView ToTagView(AiccDocument doc, AiccLibCurrencyTagBody body, VersionInfo? info)
        => new(doc.Id, body.VersionId, body.AssetId, info?.Title, info?.Number, body.Tag, body.TagType, body.SourceLabel, body.ReviewedUntil,
            doc.Status ?? Active, body.Note, doc.CreatedAt);

    private static AiccLibCurrencyAlertView ToAlertView(AiccDocument doc, AiccLibCurrencyAlertBody body)
        => new(doc.Id, body.Tag, body.TagType, body.ChangedOn, body.Note, doc.Status ?? Active, doc.CreatedAt);

    private static AiccLibCurrencyFlagView ToFlagView(AiccDocument doc, AiccLibCurrencyFlagBody body)
        => new(doc.Id, body.VersionId, body.AssetId, body.AssetTitle, body.Tag, body.TagType, body.ReasonKind, body.Reason, doc.Status ?? Open,
            body.Outcome, body.ResolutionNote, body.ResolvedBy, body.RaisedAt, body.ResolvedAt);
}
