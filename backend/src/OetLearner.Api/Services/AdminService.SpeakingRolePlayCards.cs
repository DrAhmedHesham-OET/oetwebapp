using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiCommandCentre.Speaking;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Speaking;

namespace OetLearner.Api.Services;

// Phase 1 (B.1) of the OET Speaking module roadmap.
//
// Admin CRUD for the typed `RolePlayCard` entity. Each card is paired 1:1
// with both an underlying `ContentItem` (so the existing publish/audit
// pipeline still applies) and an `InterlocutorScript` (the hidden patient
// persona that learners must never see).
//
// Publish gate (mirrors the discipline of
// `AdminService.SpeakingMockSets.PublishSpeakingMockSetAsync` and the
// content publish gate at `IContentPaperService.RequiredRolesFor`):
//   - The card must have a linked InterlocutorScript.
//   - At least 3 task bullets must be present (an OET role-play is
//     typically four-five tasks; three is the minimum that constitutes a
//     usable card).
//   - Background must be non-empty.
// All three are enforced in one place — `EvaluatePublishGate` — shared by the
// per-card publish endpoint and the bulk publish action. Publishing an ARCHIVED
// card is allowed on purpose: there is no separate restore endpoint and updates
// are refused while archived, so publish is the only way back; it clears
// ArchivedAt.
//
// Permissions reuse the existing AdminContent grants: read for list/get,
// write for create/update/archive/duplicate, publish for the publish
// transition. Wired in `AdminSpeakingContentEndpoints.cs`.
public partial class AdminService
{
    public async Task<object> ListSpeakingRolePlayCardsAsync(
        string? professionId,
        string? primaryCategory,
        string? status,
        CancellationToken ct)
    {
        var q = db.RolePlayCards.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(professionId))
        {
            var normalised = professionId.Trim().ToLowerInvariant();
            q = q.Where(x => x.ProfessionId == normalised);
        }
        // FINAL 2026-09-09 — primaryCategory is now the active catalogue
        // filter; Difficulty was removed from the Speaking UI (§9 guardrail)
        // and no longer filters this list.
        if (!string.IsNullOrWhiteSpace(primaryCategory))
        {
            var normalised = NormalisePrimaryCategory(primaryCategory);
            q = q.Where(x => x.PrimaryCategory == normalised);
        }
        if (!string.IsNullOrWhiteSpace(status)
            && Enum.TryParse<ContentStatus>(status, ignoreCase: true, out var parsed))
        {
            q = q.Where(x => x.Status == parsed);
        }

        var rows = await q
            .OrderByDescending(x => x.UpdatedAt)
            .ToListAsync(ct);

        var cardIds = rows.Select(r => r.Id).ToArray();
        var scriptCardIds = await db.InterlocutorScripts.AsNoTracking()
            .Where(s => cardIds.Contains(s.RolePlayCardId))
            .Select(s => s.RolePlayCardId)
            .ToListAsync(ct);
        var hasScript = new HashSet<string>(scriptCardIds, StringComparer.Ordinal);

        // Resolve hidden card-type names for the admin list (admin-only).
        var typeIds = rows.Where(r => !string.IsNullOrWhiteSpace(r.CardTypeId))
            .Select(r => r.CardTypeId!).Distinct().ToArray();
        var typeNames = typeIds.Length == 0
            ? new Dictionary<string, string>()
            : await db.SpeakingCardTypes.AsNoTracking()
                .Where(t => typeIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => t.Name, ct);

        return new
        {
            rolePlayCards = rows
                .Select(r => new AdminRolePlayCardSummary(
                    CardId: r.Id,
                    ContentItemId: r.ContentItemId,
                    ProfessionId: r.ProfessionId,
                    ScenarioTitle: r.ScenarioTitle,
                    Setting: r.Setting,
                    CandidateRole: r.CandidateRole,
                    InterlocutorRole: r.InterlocutorRole,
                    Difficulty: r.Difficulty,
                    Status: r.Status.ToString().ToLowerInvariant(),
                    HasInterlocutorScript: hasScript.Contains(r.Id),
                    IsLiveTutorEligible: r.IsLiveTutorEligible,
                    CreatedAt: r.CreatedAt,
                    UpdatedAt: r.UpdatedAt,
                    PublishedAt: r.PublishedAt,
                    ArchivedAt: r.ArchivedAt,
                    PrimaryCategory: string.IsNullOrWhiteSpace(r.PrimaryCategory) ? "Other Cards" : r.PrimaryCategory,
                    SecondaryTags: DeserializeSecondaryTags(r.SecondaryTagsJson),
                    CategoryNeedsReview: r.CategoryNeedsReview,
                    CategorySource: r.CategorySource,
                    CategoryClassifierVersion: r.CategoryClassifierVersion,
                    CategoryClassifiedAt: r.CategoryClassifiedAt,
                    CardTypeId: r.CardTypeId,
                    CardTypeName: r.CardTypeId is not null && typeNames.TryGetValue(r.CardTypeId, out var tn) ? tn : null,
                    SourceAttribution: r.SourceAttribution))
                .ToArray(),
        };
    }

    public async Task<AdminRolePlayCardDetail> GetSpeakingRolePlayCardAsync(
        string cardId,
        CancellationToken ct)
    {
        var card = await db.RolePlayCards.AsNoTracking()
            .Include(x => x.ContentItem)
            .FirstOrDefaultAsync(x => x.Id == cardId, ct)
            ?? throw ApiException.NotFound("role_play_card_not_found",
                "That role-play card does not exist.");

        var script = await db.InterlocutorScripts.AsNoTracking()
            .FirstOrDefaultAsync(x => x.RolePlayCardId == cardId, ct);

        var cardTypeName = string.IsNullOrWhiteSpace(card.CardTypeId)
            ? null
            : await db.SpeakingCardTypes.AsNoTracking()
                .Where(t => t.Id == card.CardTypeId)
                .Select(t => t.Name)
                .FirstOrDefaultAsync(ct);

        return ProjectCardDetail(card, script, cardTypeName);
    }

    public async Task<AdminRolePlayCardDetail> CreateSpeakingRolePlayCardAsync(
        string adminId,
        string adminName,
        AdminRolePlayCardCreateRequest req,
        CancellationToken ct)
    {
        ValidateCreateRequest(req);

        var now = DateTimeOffset.UtcNow;
        var profession = NormaliseProfession(req.ProfessionId);
        var contentItemId = $"ci-{Guid.NewGuid():N}";
        var cardId = $"rpc-{Guid.NewGuid():N}";

        var content = new ContentItem
        {
            Id = contentItemId,
            ContentType = "speaking_roleplay",
            SubtestCode = "speaking",
            ProfessionId = profession,
            Title = req.ScenarioTitle.Trim(),
            Difficulty = NormaliseDifficulty(req.Difficulty),
            EstimatedDurationMinutes = ComputeEstimatedMinutes(req.PrepTimeSeconds, req.RolePlayTimeSeconds),
            CriteriaFocusJson = SerializeCriteriaFocus(req.CriteriaFocus),
            PublishedRevisionId = $"{contentItemId}-r1",
            Status = ContentStatus.Draft,
            DetailJson = "{}",
            ModelAnswerJson = "{}",
            CreatedBy = adminId,
            CreatedAt = now,
            UpdatedAt = now,
            SourceType = "manual",
            QaStatus = "approved",
        };

        var cardTasks = req.Tasks
            ?? new[] { req.Task1, req.Task2, req.Task3, req.Task4, req.Task5 }
                .Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!).ToArray();

        SpeakingCardClassification? classification = null;
        // Provenance turns on whether the CATEGORY itself was supplied, not
        // on classificationNeeded below (that also fires when only
        // SecondaryTags/CategoryNeedsReview are omitted, to fill in those
        // two — an explicit PrimaryCategory still wins for the persisted
        // category either way, so it must still count as "manual").
        var categoryWasExplicit = !string.IsNullOrWhiteSpace(req.PrimaryCategory);
        var classificationNeeded = string.IsNullOrWhiteSpace(req.PrimaryCategory)
            || req.SecondaryTags is null
            || !req.CategoryNeedsReview.HasValue;
        if (classificationNeeded)
        {
            classification = SpeakingCardClassifier.Classify(new SpeakingCardClassifiable(
                ScenarioTitle: req.ScenarioTitle,
                Setting: req.Setting,
                Background: req.Background,
                Tasks: cardTasks,
                ClinicalTopic: req.ClinicalTopic,
                PatientEmotion: req.PatientEmotion,
                PatientName: req.PatientName,
                CandidateRole: req.CandidateRole,
                InterlocutorRole: req.InterlocutorRole,
                CommunicationGoal: req.CommunicationGoal));
        }

        var primaryCategory = !string.IsNullOrWhiteSpace(req.PrimaryCategory)
            ? NormalisePrimaryCategory(req.PrimaryCategory)
            : classification!.Primary;

        var secondaryTagsJson = req.SecondaryTags is not null
            ? SerializeSecondaryTags(req.SecondaryTags)
            : SerializeSecondaryTags(classification?.SecondaryTags);

        var categoryNeedsReview = req.CategoryNeedsReview.HasValue
            ? req.CategoryNeedsReview.Value
            : (classification?.NeedsReview ?? false);

        var card = new RolePlayCard
        {
            Id = cardId,
            ContentItemId = contentItemId,
            ProfessionId = profession,
            ScenarioTitle = req.ScenarioTitle.Trim(),
            Setting = req.Setting.Trim(),
            CandidateRole = req.CandidateRole.Trim(),
            InterlocutorRole = string.IsNullOrWhiteSpace(req.InterlocutorRole)
                ? "Patient"
                : req.InterlocutorRole.Trim(),
            // A blank name is no name: stored as "" it slipped past the live patient's "not supplied" fallback.
            PatientName = string.IsNullOrWhiteSpace(req.PatientName) ? null : req.PatientName.Trim(),
            PatientAge = req.PatientAge?.Trim(),
            Background = req.Background?.Trim() ?? string.Empty,
            Tasks = cardTasks,
            AllowedNotes = req.AllowedNotes ?? true,
            PrepTimeSeconds = req.PrepTimeSeconds ?? 180,
            RolePlayTimeSeconds = req.RolePlayTimeSeconds ?? 300,
            PatientEmotion = string.IsNullOrWhiteSpace(req.PatientEmotion)
                ? "neutral"
                : req.PatientEmotion.Trim(),
            CommunicationGoal = string.IsNullOrWhiteSpace(req.CommunicationGoal)
                ? "Inform"
                : req.CommunicationGoal.Trim(),
            ClinicalTopic = string.IsNullOrWhiteSpace(req.ClinicalTopic)
                ? "general"
                : req.ClinicalTopic.Trim(),
            Difficulty = NormaliseDifficulty(req.Difficulty),
            CriteriaFocusJson = SerializeCriteriaFocus(req.CriteriaFocus),
            Disclaimer = string.IsNullOrWhiteSpace(req.Disclaimer)
                ? "Practice estimate only. This is not an official OET score or result."
                : req.Disclaimer.Trim(),
            Status = ContentStatus.Draft,
            IsLiveTutorEligible = req.IsLiveTutorEligible ?? false,
            PrimaryCategory = primaryCategory,
            SecondaryTagsJson = secondaryTagsJson,
            CategoryNeedsReview = categoryNeedsReview,
            CategorySource = categoryWasExplicit ? "manual" : "classifier",
            CategoryClassifierVersion = categoryWasExplicit ? null : SpeakingCardClassifier.ClassifierVersion,
            CategoryClassifiedAt = categoryWasExplicit ? (DateTimeOffset?)null : now,
            CardTypeId = string.IsNullOrWhiteSpace(req.CardTypeId) ? null : req.CardTypeId.Trim(),
            DisplayCardNumber = req.DisplayCardNumber,
            SourceAttribution = NormaliseSourceAttribution(req.SourceAttribution),
            CreatedByUserId = adminId,
            CreatedAt = now,
            UpdatedAt = now,
        };

        await using var tx = await BeginTransactionIfNeededAsync(ct);
        db.ContentItems.Add(content);
        db.RolePlayCards.Add(card);
        await db.SaveChangesAsync(ct);
        await LogAuditAsync(adminId, adminName, "Created", "RolePlayCard", cardId,
            $"Created role-play card: {card.ScenarioTitle}", ct);
        await CommitIfOwnedAsync(tx, ct);

        return ProjectCardDetail(card, interlocutorScript: null);
    }

    public async Task<AdminRolePlayCardDetail> UpdateSpeakingRolePlayCardAsync(
        string adminId,
        string adminName,
        string cardId,
        AdminRolePlayCardUpdateRequest req,
        CancellationToken ct)
    {
        var card = await db.RolePlayCards.FirstOrDefaultAsync(x => x.Id == cardId, ct)
            ?? throw ApiException.NotFound("role_play_card_not_found",
                "That role-play card does not exist.");

        if (card.Status == ContentStatus.Archived)
        {
            throw ApiException.Conflict("role_play_card_archived",
                "Archived role-play cards are read-only.");
        }

        // Snapshot of classification-relevant content BEFORE this update's
        // field patches apply, so we can tell afterwards whether an edit
        // invalidates a previously classifier/legacy category (re-run it) or
        // a human-confirmed one (preserve it, but flag for re-review).
        var beforeScenarioTitle = card.ScenarioTitle;
        var beforeSetting = card.Setting;
        var beforeBackground = card.Background;
        var beforeTasksJson = card.TasksJson;
        var beforeClinicalTopic = card.ClinicalTopic;
        var beforePatientEmotion = card.PatientEmotion;
        var beforePatientName = card.PatientName;
        var beforeCommunicationGoal = card.CommunicationGoal;

        if (req.ProfessionId is not null)
        {
            if (string.IsNullOrWhiteSpace(req.ProfessionId))
            {
                throw ApiException.Validation("ROLE_PLAY_CARD_PROFESSION_REQUIRED",
                    "Profession id cannot be blank.");
            }
            card.ProfessionId = NormaliseProfession(req.ProfessionId);
        }
        if (req.ScenarioTitle is not null)
        {
            if (string.IsNullOrWhiteSpace(req.ScenarioTitle))
            {
                throw ApiException.Validation("ROLE_PLAY_CARD_TITLE_REQUIRED",
                    "Scenario title cannot be blank.");
            }
            card.ScenarioTitle = req.ScenarioTitle.Trim();
        }
        if (req.Setting is not null) card.Setting = req.Setting.Trim();
        if (req.CandidateRole is not null) card.CandidateRole = req.CandidateRole.Trim();
        if (req.InterlocutorRole is not null)
        {
            card.InterlocutorRole = string.IsNullOrWhiteSpace(req.InterlocutorRole)
                ? "Patient"
                : req.InterlocutorRole.Trim();
        }
        if (req.PatientName is not null) card.PatientName = string.IsNullOrWhiteSpace(req.PatientName) ? null : req.PatientName.Trim();
        if (req.PatientAge is not null) card.PatientAge = string.IsNullOrWhiteSpace(req.PatientAge) ? null : req.PatientAge.Trim();
        if (req.Background is not null) card.Background = req.Background.Trim();
        if (req.Tasks is not null)
        {
            // Whole-list replace — the only way to express six or more bullets.
            card.Tasks = req.Tasks;
        }
        else if (req.Task1 is not null || req.Task2 is not null || req.Task3 is not null
                 || req.Task4 is not null || req.Task5 is not null)
        {
            // Legacy per-slot patch. Applied over the CURRENT list so patching
            // Task2 on an eight-bullet card no longer truncates it to five.
            var slots = card.Tasks.ToList();
            while (slots.Count < 5) slots.Add(string.Empty);
            void Patch(int i, string? v)
            {
                if (v is null) return;
                slots[i] = string.IsNullOrWhiteSpace(v) ? string.Empty : v.Trim();
            }
            Patch(0, req.Task1); Patch(1, req.Task2); Patch(2, req.Task3);
            Patch(3, req.Task4); Patch(4, req.Task5);
            card.Tasks = slots;
        }
        if (req.AllowedNotes.HasValue) card.AllowedNotes = req.AllowedNotes.Value;
        if (req.PrepTimeSeconds.HasValue) card.PrepTimeSeconds = Math.Max(0, req.PrepTimeSeconds.Value);
        if (req.RolePlayTimeSeconds.HasValue) card.RolePlayTimeSeconds = Math.Max(0, req.RolePlayTimeSeconds.Value);
        if (req.PatientEmotion is not null && !string.IsNullOrWhiteSpace(req.PatientEmotion))
            card.PatientEmotion = req.PatientEmotion.Trim();
        if (req.CommunicationGoal is not null && !string.IsNullOrWhiteSpace(req.CommunicationGoal))
            card.CommunicationGoal = req.CommunicationGoal.Trim();
        if (req.ClinicalTopic is not null && !string.IsNullOrWhiteSpace(req.ClinicalTopic))
            card.ClinicalTopic = req.ClinicalTopic.Trim();
        if (req.Difficulty is not null) card.Difficulty = NormaliseDifficulty(req.Difficulty);
        if (req.CriteriaFocus is not null) card.CriteriaFocusJson = SerializeCriteriaFocus(req.CriteriaFocus);
        if (req.Disclaimer is not null && !string.IsNullOrWhiteSpace(req.Disclaimer))
            card.Disclaimer = req.Disclaimer.Trim();
        if (req.IsLiveTutorEligible.HasValue) card.IsLiveTutorEligible = req.IsLiveTutorEligible.Value;
        // FINAL 2026-09-06 candidate-visible taxonomy: a non-blank value
        // sets (normalised to the nine brief categories); null leaves it
        // unchanged. SecondaryTags replaces the whole tag list when supplied.
        // An explicit pick is "manual" provenance and clears stale review
        // state (unless the caller also explicitly supplies CategoryNeedsReview).
        if (req.PrimaryCategory is not null && !string.IsNullOrWhiteSpace(req.PrimaryCategory))
        {
            card.PrimaryCategory = NormalisePrimaryCategory(req.PrimaryCategory);
            card.CategorySource = "manual";
            card.CategoryClassifierVersion = null;
            card.CategoryClassifiedAt = null;
            if (!req.CategoryNeedsReview.HasValue)
            {
                card.CategoryNeedsReview = false;
            }
        }
        if (req.SecondaryTags is not null)
            card.SecondaryTagsJson = SerializeSecondaryTags(req.SecondaryTags);
        if (req.CategoryNeedsReview.HasValue) card.CategoryNeedsReview = req.CategoryNeedsReview.Value;
        // CardTypeId: "" clears the type; a non-blank value sets it; null leaves
        // it unchanged.
        if (req.CardTypeId is not null)
        {
            card.CardTypeId = string.IsNullOrWhiteSpace(req.CardTypeId) ? null : req.CardTypeId.Trim();
        }
        if (req.DisplayCardNumber.HasValue) card.DisplayCardNumber = req.DisplayCardNumber.Value;
        // SourceAttribution: "" clears the notice; a non-blank value sets it;
        // null leaves it unchanged.
        if (req.SourceAttribution is not null)
        {
            card.SourceAttribution = NormaliseSourceAttribution(req.SourceAttribution);
        }

        if (string.IsNullOrWhiteSpace(req.PrimaryCategory))
        {
            var contentChanged =
                !string.Equals(beforeScenarioTitle, card.ScenarioTitle, StringComparison.Ordinal)
                || !string.Equals(beforeSetting, card.Setting, StringComparison.Ordinal)
                || !string.Equals(beforeBackground, card.Background, StringComparison.Ordinal)
                || !string.Equals(beforeTasksJson, card.TasksJson, StringComparison.Ordinal)
                || !string.Equals(beforeClinicalTopic, card.ClinicalTopic, StringComparison.Ordinal)
                || !string.Equals(beforePatientEmotion, card.PatientEmotion, StringComparison.Ordinal)
                || !string.Equals(beforePatientName, card.PatientName, StringComparison.Ordinal)
                || !string.Equals(beforeCommunicationGoal, card.CommunicationGoal, StringComparison.Ordinal);

            var isConfirmed = card.CategorySource is "manual" or "reviewed" or "seed";

            if (isConfirmed)
            {
                // Never silently reclassify a human-confirmed row — surface
                // it for re-review instead, keeping the existing category.
                if (contentChanged)
                {
                    card.CategoryNeedsReview = true;
                }
            }
            else if (contentChanged || card.CategoryNeedsReview
                || string.IsNullOrWhiteSpace(card.PrimaryCategory)
                || string.Equals(card.PrimaryCategory, "Other Cards", StringComparison.OrdinalIgnoreCase))
            {
                // classifier/legacy rows: re-run the deterministic classifier
                // whenever classification-relevant content changed, or the
                // row was already unclassified/flagged.
                SpeakingCardClassifier.StampClassifierProvenance(card, SpeakingCardClassifier.Classify(card));
            }
        }

        card.UpdatedAt = DateTimeOffset.UtcNow;

        // Keep the underlying ContentItem title/profession in sync so the
        // existing admin/content surfaces continue to render a useful row
        // for this card.
        var content = await db.ContentItems.FirstOrDefaultAsync(x => x.Id == card.ContentItemId, ct);
        if (content is not null)
        {
            content.Title = card.ScenarioTitle;
            content.ProfessionId = card.ProfessionId;
            content.Difficulty = card.Difficulty;
            content.CriteriaFocusJson = card.CriteriaFocusJson;
            content.UpdatedAt = card.UpdatedAt;
        }

        await using var tx = await BeginTransactionIfNeededAsync(ct);
        await db.SaveChangesAsync(ct);
        await LogAuditAsync(adminId, adminName, "Updated", "RolePlayCard", cardId,
            $"Updated role-play card: {card.ScenarioTitle}", ct);
        await CommitIfOwnedAsync(tx, ct);

        var script = await db.InterlocutorScripts.AsNoTracking()
            .FirstOrDefaultAsync(x => x.RolePlayCardId == cardId, ct);
        return ProjectCardDetail(card, script);
    }

    public async Task<AdminRolePlayCardDetail> PublishSpeakingRolePlayCardAsync(
        string adminId,
        string adminName,
        string cardId,
        CancellationToken ct)
    {
        var card = await db.RolePlayCards.FirstOrDefaultAsync(x => x.Id == cardId, ct)
            ?? throw ApiException.NotFound("role_play_card_not_found",
                "That role-play card does not exist.");

        var script = await db.InterlocutorScripts
            .FirstOrDefaultAsync(x => x.RolePlayCardId == cardId, ct);

        // Publish gate — see EvaluatePublishGate. A card that is missing its
        // interlocutor script, its background, or its task bullets is not
        // usable by a learner, so refuse to publish it.
        var scriptReady = script is not null
            && (!string.Equals(script.ContentOrigin, "live_voice_projection", StringComparison.OrdinalIgnoreCase)
                || !script.NeedsOwnerInput);
        var blocker = EvaluatePublishGate(card, scriptReady);
        if (blocker is not null)
        {
            throw ApiException.Validation(blocker.Value.Code, blocker.Value.Message);
        }
        if ((await AiccSpPublishGate.FailedCheckCardIdsAsync(db, ct)).Contains(card.Id))
        {
            throw ApiException.Validation("role_play_card_failed_audio_check", AiccSpPublishGate.FailedCheckRefusal);
        }

        var now = DateTimeOffset.UtcNow;
        card.Status = ContentStatus.Published;
        card.PublishedAt = now;
        card.UpdatedAt = now;
        // Publishing doubles as the restore path for an archived card, so clear
        // the archive marker — otherwise the row stays flagged archived in every
        // admin projection despite being live.
        card.ArchivedAt = null;

        // Publish the underlying ContentItem so legacy speaking surfaces
        // that read from `ContentItem.Status == Published` keep working.
        var content = await db.ContentItems.FirstOrDefaultAsync(x => x.Id == card.ContentItemId, ct);
        if (content is not null)
        {
            content.Status = ContentStatus.Published;
            content.PublishedAt = now;
            content.UpdatedAt = now;
            content.ArchivedAt = null;
            if (string.IsNullOrWhiteSpace(content.PublishedRevisionId))
            {
                content.PublishedRevisionId = $"{content.Id}-r1";
            }
        }

        await using var tx = await BeginTransactionIfNeededAsync(ct);
        await db.SaveChangesAsync(ct);
        await LogAuditAsync(adminId, adminName, "Published", "RolePlayCard", cardId,
            $"Published role-play card: {card.ScenarioTitle}", ct);
        await CommitIfOwnedAsync(tx, ct);

        return ProjectCardDetail(card, script);
    }

    public async Task<AdminRolePlayCardDetail> ArchiveSpeakingRolePlayCardAsync(
        string adminId,
        string adminName,
        string cardId,
        CancellationToken ct)
    {
        var card = await db.RolePlayCards.FirstOrDefaultAsync(x => x.Id == cardId, ct)
            ?? throw ApiException.NotFound("role_play_card_not_found",
                "That role-play card does not exist.");

        if (card.Status != ContentStatus.Archived)
        {
            var now = DateTimeOffset.UtcNow;
            card.Status = ContentStatus.Archived;
            card.ArchivedAt = now;
            card.UpdatedAt = now;

            var content = await db.ContentItems.FirstOrDefaultAsync(x => x.Id == card.ContentItemId, ct);
            if (content is not null)
            {
                content.Status = ContentStatus.Archived;
                content.ArchivedAt = now;
                content.UpdatedAt = now;
            }

            await using var tx = await BeginTransactionIfNeededAsync(ct);
            await db.SaveChangesAsync(ct);
            await LogAuditAsync(adminId, adminName, "Archived", "RolePlayCard", cardId,
                $"Archived role-play card: {card.ScenarioTitle}", ct);
            await CommitIfOwnedAsync(tx, ct);
        }

        var script = await db.InterlocutorScripts.AsNoTracking()
            .FirstOrDefaultAsync(x => x.RolePlayCardId == cardId, ct);
        return ProjectCardDetail(card, script);
    }

    public async Task<AdminRolePlayCardDetail> DuplicateSpeakingRolePlayCardAsync(
        string adminId,
        string adminName,
        string cardId,
        CancellationToken ct)
    {
        var source = await db.RolePlayCards.AsNoTracking()
            .Include(x => x.ContentItem)
            .FirstOrDefaultAsync(x => x.Id == cardId, ct)
            ?? throw ApiException.NotFound("role_play_card_not_found",
                "That role-play card does not exist.");

        var sourceScript = await db.InterlocutorScripts.AsNoTracking()
            .FirstOrDefaultAsync(x => x.RolePlayCardId == cardId, ct);

        var now = DateTimeOffset.UtcNow;
        var newContentId = $"ci-{Guid.NewGuid():N}";
        var newCardId = $"rpc-{Guid.NewGuid():N}";

        var clonedContent = new ContentItem
        {
            Id = newContentId,
            ContentType = source.ContentItem?.ContentType ?? "speaking_roleplay",
            SubtestCode = "speaking",
            ProfessionId = source.ContentItem?.ProfessionId ?? source.ProfessionId,
            Title = $"{source.ScenarioTitle} (Copy)",
            Difficulty = source.Difficulty,
            EstimatedDurationMinutes = source.ContentItem?.EstimatedDurationMinutes
                ?? ComputeEstimatedMinutes(source.PrepTimeSeconds, source.RolePlayTimeSeconds),
            CriteriaFocusJson = source.CriteriaFocusJson,
            PublishedRevisionId = $"{newContentId}-r1",
            Status = ContentStatus.Draft,
            DetailJson = source.ContentItem?.DetailJson ?? "{}",
            ModelAnswerJson = source.ContentItem?.ModelAnswerJson ?? "{}",
            CreatedBy = adminId,
            CreatedAt = now,
            UpdatedAt = now,
            SourceType = source.ContentItem?.SourceType ?? "manual",
            QaStatus = "approved",
        };

        var clonedCard = new RolePlayCard
        {
            Id = newCardId,
            ContentItemId = newContentId,
            ProfessionId = source.ProfessionId,
            ScenarioTitle = $"{source.ScenarioTitle} (Copy)",
            Setting = source.Setting,
            CandidateRole = source.CandidateRole,
            InterlocutorRole = source.InterlocutorRole,
            PatientName = source.PatientName,
            PatientAge = source.PatientAge,
            Background = source.Background,
            Tasks = source.Tasks,
            AllowedNotes = source.AllowedNotes,
            PrepTimeSeconds = source.PrepTimeSeconds,
            RolePlayTimeSeconds = source.RolePlayTimeSeconds,
            PatientEmotion = source.PatientEmotion,
            CommunicationGoal = source.CommunicationGoal,
            ClinicalTopic = source.ClinicalTopic,
            Difficulty = source.Difficulty,
            CriteriaFocusJson = source.CriteriaFocusJson,
            Disclaimer = source.Disclaimer,
            Status = ContentStatus.Draft,
            IsLiveTutorEligible = source.IsLiveTutorEligible,
            PrimaryCategory = source.PrimaryCategory,
            SecondaryTagsJson = source.SecondaryTagsJson,
            CategoryNeedsReview = source.CategoryNeedsReview,
            CategorySource = source.CategorySource,
            CategoryClassifierVersion = source.CategoryClassifierVersion,
            CategoryClassifiedAt = source.CategoryClassifiedAt,
            CardTypeId = source.CardTypeId,
            DisplayCardNumber = source.DisplayCardNumber,
            // A duplicate is derived from the same printed source, so the
            // rights notice travels with it.
            SourceAttribution = source.SourceAttribution,
            CreatedByUserId = adminId,
            CreatedAt = now,
            UpdatedAt = now,
        };

        InterlocutorScript? clonedScript = null;
        if (sourceScript is not null)
        {
            clonedScript = new InterlocutorScript
            {
                Id = $"is-{Guid.NewGuid():N}",
                RolePlayCardId = newCardId,
                OpeningResponse = sourceScript.OpeningResponse,
                Prompt1 = sourceScript.Prompt1,
                Prompt2 = sourceScript.Prompt2,
                Prompt3 = sourceScript.Prompt3,
                HiddenInformation = sourceScript.HiddenInformation,
                ResistanceLevel = sourceScript.ResistanceLevel,
                ClosingCue = sourceScript.ClosingCue,
                EmotionalState = sourceScript.EmotionalState,
                ProfessionRoleNotes = sourceScript.ProfessionRoleNotes,
                LayLanguageTriggersJson = sourceScript.LayLanguageTriggersJson,
                PatientBackground = sourceScript.PatientBackground,
                PatientTasks = sourceScript.PatientTasks,
                AllowsSecondVisit = sourceScript.AllowsSecondVisit,
                SecondVisitIndicator = sourceScript.SecondVisitIndicator,
                SecondVisitCarryFactsJson = sourceScript.SecondVisitCarryFactsJson,
                CreatedByUserId = adminId,
                CreatedAt = now,
                UpdatedAt = now,
            };
        }

        await using var tx = await BeginTransactionIfNeededAsync(ct);
        db.ContentItems.Add(clonedContent);
        db.RolePlayCards.Add(clonedCard);
        if (clonedScript is not null) db.InterlocutorScripts.Add(clonedScript);
        await db.SaveChangesAsync(ct);
        await LogAuditAsync(adminId, adminName, "Duplicated", "RolePlayCard", newCardId,
            $"Duplicated role-play card from {cardId}", ct);
        await CommitIfOwnedAsync(tx, ct);

        return ProjectCardDetail(clonedCard, clonedScript);
    }

    // Bulk lifecycle (publish | archive)
    //
    // Atomic bulk transition over a set of role-play cards in a SINGLE
    // transaction with ONE audit entry. Mirrors the gold-standard vocabulary
    // bulk pattern (AdminService.ContentAdmin.BulkActivateVocabularyAsync):
    // a count-style result with totalRequested/succeeded/skipped/failed/errors.
    //
    // Duplicate is intentionally NOT a bulk action — it stays per-row.
    //
    // The publish path replicates the per-item PublishSpeakingRolePlayCardAsync
    // logic INLINE (interlocutor-script gate + ContentItem sync). We inline
    // rather than call the public per-item methods because each of those writes
    // its own audit row + commits its own transaction; the plan requires the
    // whole batch to be ONE transaction with exactly ONE audit row. Per-card
    // gate failures (e.g. missing interlocutor script) are recorded in
    // Failed/Errors and do NOT abort the batch — the eligible cards still
    // commit. Errors are capped at ~20 to keep the response bounded. A genuine
    // fatal error (e.g. SaveChanges failure) rolls back the whole batch.
    public async Task<object> BulkAsync(
        string adminId,
        string adminName,
        string action,
        string[] ids,
        CancellationToken ct)
    {
        var normalisedAction = (action ?? string.Empty).Trim().ToLowerInvariant();
        if (normalisedAction is not ("publish" or "archive"))
        {
            throw ApiException.Validation("ROLE_PLAY_CARD_BULK_ACTION_INVALID",
                "Action must be one of: publish, archive.");
        }

        // Action-specific permission gate. The route only guarantees
        // AdminContentWrite (the minimum shared by both actions); the stricter
        // publish grant is enforced here because the required permission depends
        // on the request body, not the route. Archive needs only
        // AdminContentWrite, already enforced by the route. Mirrors the sibling
        // BulkSpeakingDrillsAsync gate.
        if (normalisedAction == "publish")
        {
            var perms = await GetEffectivePermissionsAsync(adminId, ct);
            if (!perms.Contains(AdminPermissions.ContentPublish)
                && !perms.Contains(AdminPermissions.SystemAdmin))
            {
                throw ApiException.Forbidden("insufficient_permission",
                    "Bulk publishing role-play cards requires the content:publish permission.");
            }
        }

        var requested = ids ?? Array.Empty<string>();
        if (requested.Length == 0)
        {
            throw ApiException.Validation("ROLE_PLAY_CARD_BULK_EMPTY",
                "Select at least one role-play card.");
        }
        if (requested.Length > 2000)
        {
            throw ApiException.Validation("ROLE_PLAY_CARD_BULK_LIMIT",
                "Bulk actions are limited to 2000 role-play cards at a time.");
        }

        const int MaxErrors = 20;
        var distinctIds = requested
            .Select(id => id?.Trim() ?? string.Empty)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var cards = await db.RolePlayCards
            .Where(c => distinctIds.Contains(c.Id))
            .ToListAsync(ct);
        var found = cards.ToDictionary(c => c.Id, StringComparer.Ordinal);

        // Pre-load which of these cards have an interlocutor script so the
        // publish gate doesn't issue N round-trips.
        var scriptCardIds = await db.InterlocutorScripts
            .Where(s => distinctIds.Contains(s.RolePlayCardId))
            .Select(s => s.RolePlayCardId)
            .ToListAsync(ct);
        var hasScript = new HashSet<string>(scriptCardIds, StringComparer.Ordinal);

        var succeeded = 0;
        var skipped = 0;
        var failed = 0;
        var errors = new List<string>();

        void RecordError(string message)
        {
            failed++;
            if (errors.Count < MaxErrors) errors.Add(message);
        }

        var now = DateTimeOffset.UtcNow;
        var contentItemIds = cards.Select(c => c.ContentItemId).ToList();
        var contentItems = await db.ContentItems
            .Where(ci => contentItemIds.Contains(ci.Id))
            .ToListAsync(ct);
        var contentById = contentItems.ToDictionary(ci => ci.Id, StringComparer.Ordinal);
        var failedAudio = normalisedAction == "publish" ? await AiccSpPublishGate.FailedCheckCardIdsAsync(db, ct) : [];

        foreach (var id in distinctIds)
        {
            if (!found.TryGetValue(id, out var card))
            {
                RecordError($"{id}: role-play card not found.");
                continue;
            }

            contentById.TryGetValue(card.ContentItemId, out var content);

            if (normalisedAction == "publish")
            {
                if (card.Status == ContentStatus.Published)
                {
                    skipped++;
                    continue;
                }
                // Exactly the gate the per-item publish enforces — shared so the
                // two paths can never drift apart.
                var blocker = EvaluatePublishGate(card, hasScript.Contains(card.Id));
                if (blocker is not null)
                {
                    RecordError($"{card.ScenarioTitle}: {blocker.Value.Message}");
                    continue;
                }
                if (failedAudio.Contains(card.Id))
                {
                    RecordError($"{card.ScenarioTitle}: {AiccSpPublishGate.FailedCheckRefusal}");
                    continue;
                }

                card.Status = ContentStatus.Published;
                card.PublishedAt = now;
                card.UpdatedAt = now;
                card.ArchivedAt = null;
                if (content is not null)
                {
                    content.Status = ContentStatus.Published;
                    content.PublishedAt = now;
                    content.UpdatedAt = now;
                    content.ArchivedAt = null;
                    if (string.IsNullOrWhiteSpace(content.PublishedRevisionId))
                    {
                        content.PublishedRevisionId = $"{content.Id}-r1";
                    }
                }
                succeeded++;
            }
            else // archive
            {
                if (card.Status == ContentStatus.Archived)
                {
                    skipped++;
                    continue;
                }
                card.Status = ContentStatus.Archived;
                card.ArchivedAt = now;
                card.UpdatedAt = now;
                if (content is not null)
                {
                    content.Status = ContentStatus.Archived;
                    content.ArchivedAt = now;
                    content.UpdatedAt = now;
                }
                succeeded++;
            }
        }

        await using var tx = await BeginTransactionIfNeededAsync(ct);
        if (succeeded > 0)
        {
            await db.SaveChangesAsync(ct);
        }
        // ONE audit row for the whole batch (even when nothing changed, so the
        // operation is always attributable).
        await LogAuditAsync(adminId, adminName,
            normalisedAction == "publish" ? "BulkPublished" : "BulkArchived",
            "RolePlayCard",
            "bulk",
            $"Bulk {normalisedAction}: {succeeded} succeeded, {skipped} skipped, {failed} failed of {requested.Length} requested. ids={string.Join(",", distinctIds.Take(50))}",
            ct);
        await CommitIfOwnedAsync(tx, ct);

        return new
        {
            totalRequested = requested.Length,
            succeeded,
            skipped,
            failed,
            errors = errors.ToArray(),
        };
    }

    private static void ValidateCreateRequest(AdminRolePlayCardCreateRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.ProfessionId))
        {
            throw ApiException.Validation("ROLE_PLAY_CARD_PROFESSION_REQUIRED",
                "Profession id is required.");
        }
        if (string.IsNullOrWhiteSpace(req.ScenarioTitle))
        {
            throw ApiException.Validation("ROLE_PLAY_CARD_TITLE_REQUIRED",
                "Scenario title is required.");
        }
        if (string.IsNullOrWhiteSpace(req.Setting))
        {
            throw ApiException.Validation("ROLE_PLAY_CARD_SETTING_REQUIRED",
                "Setting is required.");
        }
        if (string.IsNullOrWhiteSpace(req.CandidateRole))
        {
            throw ApiException.Validation("ROLE_PLAY_CARD_CANDIDATE_ROLE_REQUIRED",
                "Candidate role is required.");
        }
        if (string.IsNullOrWhiteSpace(req.PatientEmotion))
        {
            throw ApiException.Validation("ROLE_PLAY_CARD_EMOTION_REQUIRED",
                "Patient emotion is required.");
        }
        if (string.IsNullOrWhiteSpace(req.CommunicationGoal))
        {
            throw ApiException.Validation("ROLE_PLAY_CARD_GOAL_REQUIRED",
                "Communication goal is required.");
        }
        if (string.IsNullOrWhiteSpace(req.ClinicalTopic))
        {
            throw ApiException.Validation("ROLE_PLAY_CARD_TOPIC_REQUIRED",
                "Clinical topic is required.");
        }
    }

    /// <summary>Minimum candidate task bullets a publishable card must carry.
    /// An OET role-play is typically four-five tasks; three is the fewest that
    /// still constitutes a usable card.</summary>
    internal const int MinPublishableTasks = 3;

    /// <summary>Trims the verbatim rights/provenance notice printed on the
    /// source card and clamps it to the column width. Blank becomes null.</summary>
    private static string? NormaliseSourceAttribution(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        return trimmed.Length <= 400 ? trimmed : trimmed[..400];
    }

    /// <summary>Counts the authoritative task list, not the five legacy mirror
    /// columns — a card inserted with eight bullets must not be counted as five
    /// (or as zero, if the mirror was never written).</summary>
    private static int CountNonEmptyTasks(RolePlayCard card) => card.Tasks.Count;

    /// <summary>
    /// The single publish gate for a role-play card, shared by the per-card
    /// publish endpoint and the bulk publish action so the two can never drift.
    ///
    /// Returns <c>null</c> when the card may be published, otherwise a
    /// <c>(code, message)</c> pair describing the first blocker.
    ///
    /// These are exactly the rules this file has always documented; before
    /// 2026-09 only the interlocutor-script rule was actually enforced and
    /// <see cref="CountNonEmptyTasks"/> was dead code, so a card with no
    /// background and no tasks could be published and would render blank to
    /// the learner.
    /// </summary>
    /// <remarks>Publishing is deliberately allowed on an Archived card: there is
    /// no separate restore endpoint, and updates are refused while archived, so
    /// publish is the only way back. The caller clears <c>ArchivedAt</c>.</remarks>
    internal static (string Code, string Message)? EvaluatePublishGate(RolePlayCard card, bool hasInterlocutorScript)
    {
        if (!hasInterlocutorScript)
        {
            return ("role_play_card_missing_interlocutor",
                "This role-play card cannot be published without an interlocutor script.");
        }
        if (string.IsNullOrWhiteSpace(card.Background))
        {
            return ("role_play_card_missing_background",
                "This role-play card cannot be published without a candidate background.");
        }
        var taskCount = CountNonEmptyTasks(card);
        if (taskCount < MinPublishableTasks)
        {
            return ("role_play_card_insufficient_tasks",
                $"This role-play card needs at least {MinPublishableTasks} candidate task bullets to be published (it has {taskCount}).");
        }
        return null;
    }

    private static string NormaliseProfession(string raw)
        => raw.Trim().ToLowerInvariant();

    private static string NormaliseDifficulty(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "core";
        var v = raw.Trim().ToLowerInvariant();
        return v switch
        {
            "core" or "extension" or "exam" => v,
            _ => "core",
        };
    }

    /// <summary>
    /// FINAL 2026-09-06 — normalise the candidate-visible primary category
    /// to the nine brief categories. Unknown/blank input falls back to
    /// Other Cards (visible + review-flagged by the caller) rather than a
    /// forced wrong category.
    /// </summary>
    internal static string NormalisePrimaryCategory(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Other Cards";
        var v = raw.Trim().ToLowerInvariant();
        return v switch
        {
            "first visit" => "First Visit",
            "second visit / follow-up" or "second visit" or "follow-up" or "followup" => "Second Visit / Follow-up",
            "already known patient" or "already known" => "Already Known Patient",
            "examination card" or "examination" => "Examination Card",
            "emergency / emergency department" or "emergency" or "emergency department" or "emergency / ed" => "Emergency / Emergency Department",
            "breaking bad news" => "Breaking Bad News",
            "angry patient" or "angry" => "Angry Patient",
            "reluctant patient" or "reluctant" => "Reluctant Patient",
            "other cards" or "other" => "Other Cards",
            _ => "Other Cards",
        };
    }

    /// <summary>Only the three §9-approved behavioural tags may be stored;
    /// anything else supplied by a caller is silently dropped rather than
    /// persisted as an ad-hoc tag.</summary>
    internal static string SerializeSecondaryTags(string[]? tags)
    {
        if (tags is null || tags.Length == 0) return "[]";
        var clean = tags
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Where(t => SpeakingCardClassifier.BehaviouralTags.Contains(t, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return JsonSerializer.Serialize(clean);
    }

    internal static string[] DeserializeSecondaryTags(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<string>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return Array.Empty<string>();
            return doc.RootElement.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()!)
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .ToArray();
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }

    private static int ComputeEstimatedMinutes(int? prep, int? roleplay)
    {
        var total = (prep ?? 180) + (roleplay ?? 300);
        return Math.Max(1, (int)Math.Ceiling(total / 60.0));
    }

    /// <summary>
    /// Normalise + validate the criteria-focus codes against the canonical nine
    /// OET Speaking criteria (<see cref="SpeakingCriterionCodes"/>).
    ///
    /// Previously this accepted any string, so a typo ("infoGiving") persisted
    /// silently and simply never matched anything downstream — the card looked
    /// authored but its criteria focus was inert. Unknown codes are now a
    /// validation error, and known codes are canonicalised to their exact
    /// casing so equality checks downstream are reliable.
    /// </summary>
    private static string SerializeCriteriaFocus(string[]? codes)
    {
        if (codes is null || codes.Length == 0) return "[]";

        var canonical = new List<string>();
        var unknown = new List<string>();
        foreach (var raw in codes)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var trimmed = raw.Trim();
            var match = SpeakingCriterionCodes
                .FirstOrDefault(c => string.Equals(c, trimmed, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                unknown.Add(trimmed);
            }
            else if (!canonical.Contains(match, StringComparer.Ordinal))
            {
                canonical.Add(match);
            }
        }

        if (unknown.Count > 0)
        {
            throw ApiException.Validation("ROLE_PLAY_CARD_CRITERIA_FOCUS_INVALID",
                $"Unknown criteria focus code(s): {string.Join(", ", unknown)}. "
                + $"Valid codes are: {string.Join(", ", SpeakingCriterionCodes)}.");
        }

        return JsonSerializer.Serialize(canonical);
    }

    internal static string[] DeserializeCriteriaFocus(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<string>();
        try
        {
            return JsonSerializer.Deserialize<string[]>(json) ?? Array.Empty<string>();
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }

    internal static AdminRolePlayCardDetail ProjectCardDetail(
        RolePlayCard card,
        InterlocutorScript? interlocutorScript,
        string? cardTypeName = null)
    {
        var tasks = card.Tasks.Cast<string?>().ToArray();
        return new AdminRolePlayCardDetail(
            CardId: card.Id,
            ContentItemId: card.ContentItemId,
            ProfessionId: card.ProfessionId,
            ScenarioTitle: card.ScenarioTitle,
            Setting: card.Setting,
            CandidateRole: card.CandidateRole,
            InterlocutorRole: card.InterlocutorRole,
            PatientName: card.PatientName,
            PatientAge: card.PatientAge,
            Background: card.Background,
            Tasks: tasks,
            AllowedNotes: card.AllowedNotes,
            PrepTimeSeconds: card.PrepTimeSeconds,
            RolePlayTimeSeconds: card.RolePlayTimeSeconds,
            PatientEmotion: card.PatientEmotion,
            CommunicationGoal: card.CommunicationGoal,
            ClinicalTopic: card.ClinicalTopic,
            Difficulty: card.Difficulty,
            CriteriaFocus: DeserializeCriteriaFocus(card.CriteriaFocusJson),
            Disclaimer: card.Disclaimer,
            Status: card.Status.ToString().ToLowerInvariant(),
            IsLiveTutorEligible: card.IsLiveTutorEligible,
            CreatedByUserId: card.CreatedByUserId,
            CreatedAt: card.CreatedAt,
            UpdatedAt: card.UpdatedAt,
            PublishedAt: card.PublishedAt,
            ArchivedAt: card.ArchivedAt,
            InterlocutorScript: interlocutorScript is null
                ? null
                : ProjectInterlocutorScript(interlocutorScript),
            PrimaryCategory: string.IsNullOrWhiteSpace(card.PrimaryCategory) ? "Other Cards" : card.PrimaryCategory,
            SecondaryTags: DeserializeSecondaryTags(card.SecondaryTagsJson),
            CategoryNeedsReview: card.CategoryNeedsReview,
            CategorySource: card.CategorySource,
            CategoryClassifierVersion: card.CategoryClassifierVersion,
            CategoryClassifiedAt: card.CategoryClassifiedAt,
            CardTypeId: card.CardTypeId,
            CardTypeName: cardTypeName,
            DisplayCardNumber: card.DisplayCardNumber,
            SourceAttribution: card.SourceAttribution);
    }

    internal static AdminInterlocutorScriptDetail ProjectInterlocutorScript(InterlocutorScript script)
        => new(
            ScriptId: script.Id,
            RolePlayCardId: script.RolePlayCardId,
            OpeningResponse: script.OpeningResponse,
            Prompt1: script.Prompt1,
            Prompt2: script.Prompt2,
            Prompt3: script.Prompt3,
            HiddenInformation: script.HiddenInformation,
            ResistanceLevel: ResistanceLevels.ToCode(script.ResistanceLevel),
            ClosingCue: script.ClosingCue,
            EmotionalState: script.EmotionalState,
            ProfessionRoleNotes: script.ProfessionRoleNotes,
            LayLanguageTriggers: DeserializeStringArray(script.LayLanguageTriggersJson),
            CreatedByUserId: script.CreatedByUserId,
            CreatedAt: script.CreatedAt,
            UpdatedAt: script.UpdatedAt,
            PatientBackground: script.PatientBackground,
            PatientTasks: script.PatientTasks.Cast<string?>().ToArray(),
            AllowsSecondVisit: script.AllowsSecondVisit,
            SecondVisitIndicator: script.SecondVisitIndicator,
            SecondVisitCarryFacts: DeserializeStringArray(script.SecondVisitCarryFactsJson));

    internal static string[] DeserializeStringArray(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<string>();
        try
        {
            return JsonSerializer.Deserialize<string[]>(json) ?? Array.Empty<string>();
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }

    //  Phase 11 (G.11) — AI-assisted authoring
    //
    // `AiDraftRolePlayCardAsync` is the single-shot draft path the admin
    // "AI draft" page calls (and the batch worker calls one card at a
    // time). The flow:
    //
    //   1. Validate the request (profession + emotion + difficulty).
    //   2. Build a grounded prompt via the canonical gateway with
    //      `RuleKind.Speaking + AiTaskMode.GenerateContent`.
    //   3. Compose a user message describing the desired card shape and
    //      requesting a strict JSON payload that carries both the
    //      candidate card and the paired interlocutor script.
    //   4. Call the gateway with `AiFeatureCodes.AdminContentGeneration`.
    //   5. Parse the JSON, sanity-check it, and run the originality guard
    //      against all currently published cards. Reject duplicates.
    //   6. Persist the draft (card + interlocutor script) inside a single
    //      transaction; audit-log the action.
    //
    // The gateway is passed in by the endpoint to avoid expanding the
    // `AdminService` primary constructor (which would ripple through every
    // partial). If the gateway returns an unparseable payload, the method
    // falls back to a deterministic starter template and surfaces a
    // `Warning` so the admin knows to edit before publishing.

    public async Task<AdminRolePlayCardAiDraftResponse> AiDraftRolePlayCardAsync(
        IAiGatewayService gateway,
        string adminId,
        string adminName,
        AdminRolePlayCardAiDraftRequest request,
        CancellationToken ct)
    {
        if (gateway is null) throw new ArgumentNullException(nameof(gateway));
        if (request is null) throw new ArgumentNullException(nameof(request));
        if (string.IsNullOrWhiteSpace(request.ProfessionId))
        {
            throw ApiException.Validation("ROLE_PLAY_CARD_PROFESSION_REQUIRED",
                "Profession id is required.");
        }

        var profession = NormaliseProfession(request.ProfessionId);
        var topic = string.IsNullOrWhiteSpace(request.Topic) ? "general clinical communication" : request.Topic.Trim();
        var emotion = string.IsNullOrWhiteSpace(request.Emotion) ? "worried" : request.Emotion.Trim().ToLowerInvariant();
        var difficulty = NormaliseDifficulty(request.Difficulty);
        var setting = string.IsNullOrWhiteSpace(request.Setting) ? null : request.Setting.Trim();
        var candidateRole = string.IsNullOrWhiteSpace(request.CandidateRole) ? GuessCandidateRole(profession) : request.CandidateRole.Trim();
        var interlocutorRole = string.IsNullOrWhiteSpace(request.InterlocutorRole) ? "Patient" : request.InterlocutorRole.Trim();
        var communicationGoal = string.IsNullOrWhiteSpace(request.CommunicationGoal) ? "Inform" : request.CommunicationGoal.Trim();

        var examProfession = ParseProfessionToExam(profession);
        var prompt = gateway.BuildGroundedPrompt(new AiGroundingContext
        {
            Kind = RuleKind.Speaking,
            Profession = examProfession,
            Task = AiTaskMode.GenerateContent,
            CardType = "role_play",
        });

        var userInput = BuildCardDraftUserMessage(profession, topic, emotion, difficulty, candidateRole, interlocutorRole, communicationGoal, setting, request.SourceMaterial);

        AiGatewayResult? aiResult = null;
        ParsedCardDraft? parsed = null;
        string? warning = null;
        try
        {
            aiResult = await gateway.CompleteAsync(new AiGatewayRequest
            {
                Prompt = prompt,
                UserInput = userInput,
                Temperature = 0.4,
                MaxTokens = 4096,
                FeatureCode = AiFeatureCodes.AdminContentGeneration,
                UserId = adminId,
                PromptTemplateId = "card.draft.v1",
            }, ct);
            parsed = TryParseCardDraft(aiResult.Completion);
            if (parsed is null)
            {
                warning = "AI reply could not be parsed. A deterministic starter template was used instead. Edit before publishing.";
            }
        }
        catch (PromptNotGroundedException)
        {
            throw;
        }
        catch (Exception)
        {
            warning = "AI provider error. A deterministic starter template was used instead. Edit before publishing.";
        }

        parsed ??= BuildFallbackCardDraft(profession, topic, emotion, difficulty, candidateRole, interlocutorRole, communicationGoal, setting);

        // Originality guard — refuse if title+background closely resemble any
        // already-published card. Uses normalised Levenshtein on the
        // concatenation; threshold 0.85.
        var combined = $"{parsed.ScenarioTitle} {parsed.Background}";
        var collision = await FindNearestPublishedCardAsync(combined, threshold: 0.85, ct);
        if (collision is not null)
        {
            throw ApiException.Conflict("role_play_card_too_similar",
                $"AI draft is >85% similar to an existing published card ('{collision.ScenarioTitle}', {collision.Id}). Try a different topic or emotion combination.");
        }

        // Persist the draft.
        var now = DateTimeOffset.UtcNow;
        var contentItemId = $"ci-{Guid.NewGuid():N}";
        var cardId = $"rpc-{Guid.NewGuid():N}";

        var content = new ContentItem
        {
            Id = contentItemId,
            ContentType = "speaking_roleplay",
            SubtestCode = "speaking",
            ProfessionId = profession,
            Title = parsed.ScenarioTitle,
            Difficulty = difficulty,
            EstimatedDurationMinutes = ComputeEstimatedMinutes(parsed.PrepTimeSeconds, parsed.RolePlayTimeSeconds),
            CriteriaFocusJson = SerializeCriteriaFocus(parsed.CriteriaFocus),
            PublishedRevisionId = $"{contentItemId}-r1",
            Status = ContentStatus.Draft,
            DetailJson = "{}",
            ModelAnswerJson = "{}",
            ExamFamilyCode = "oet",
            ExamTypeCode = "oet",
            CreatedBy = adminId,
            CreatedAt = now,
            UpdatedAt = now,
            SourceType = "ai_draft",
            SourceProvenance = warning is null ? "AI draft via card.draft.v1" : $"AI draft with template fallback ({warning})",
            RightsStatus = "owned",
            QaStatus = "pending",
            FreshnessConfidence = "current",
            InstructionLanguage = "en",
            ContentLanguage = "en",
        };

        var classification = SpeakingCardClassifier.Classify(
            parsed.ScenarioTitle,
            parsed.Setting,
            parsed.Background,
            parsed.Tasks,
            parsed.ClinicalTopic,
            parsed.PatientEmotion,
            parsed.PatientName,
            parsed.CommunicationGoal);

        var card = new RolePlayCard
        {
            Id = cardId,
            ContentItemId = contentItemId,
            ProfessionId = profession,
            ScenarioTitle = parsed.ScenarioTitle,
            Setting = parsed.Setting,
            CandidateRole = parsed.CandidateRole,
            InterlocutorRole = parsed.InterlocutorRole,
            PatientName = parsed.PatientName,
            PatientAge = parsed.PatientAge,
            Background = parsed.Background,
            Tasks = parsed.Tasks,
            AllowedNotes = true,
            PrepTimeSeconds = parsed.PrepTimeSeconds,
            RolePlayTimeSeconds = parsed.RolePlayTimeSeconds,
            PatientEmotion = parsed.PatientEmotion,
            CommunicationGoal = parsed.CommunicationGoal,
            ClinicalTopic = parsed.ClinicalTopic,
            Difficulty = difficulty,
            CriteriaFocusJson = SerializeCriteriaFocus(parsed.CriteriaFocus),
            Disclaimer = "Practice estimate only. This is not an official OET score or result.",
            Status = ContentStatus.Draft,
            IsLiveTutorEligible = false,
            PrimaryCategory = classification.Primary,
            SecondaryTagsJson = JsonSerializer.Serialize(classification.SecondaryTags),
            CategoryNeedsReview = classification.NeedsReview,
            CategorySource = "classifier",
            CategoryClassifierVersion = SpeakingCardClassifier.ClassifierVersion,
            CategoryClassifiedAt = now,
            CreatedByUserId = adminId,
            CreatedAt = now,
            UpdatedAt = now,
        };

        var script = new InterlocutorScript
        {
            Id = $"is-{Guid.NewGuid():N}",
            RolePlayCardId = cardId,
            OpeningResponse = parsed.OpeningResponse,
            Prompt1 = parsed.Prompts.ElementAtOrDefault(0),
            Prompt2 = parsed.Prompts.ElementAtOrDefault(1),
            Prompt3 = parsed.Prompts.ElementAtOrDefault(2),
            HiddenInformation = parsed.HiddenInformation,
            ResistanceLevel = ResistanceLevels.Parse(parsed.ResistanceLevel),
            ClosingCue = parsed.ClosingCue,
            EmotionalState = parsed.EmotionalState,
            ProfessionRoleNotes = parsed.ProfessionRoleNotes,
            LayLanguageTriggersJson = JsonSerializer.Serialize(parsed.LayLanguageTriggers),
            CreatedByUserId = adminId,
            CreatedAt = now,
            UpdatedAt = now,
        };

        await using var tx = await BeginTransactionIfNeededAsync(ct);
        db.ContentItems.Add(content);
        db.RolePlayCards.Add(card);
        db.InterlocutorScripts.Add(script);
        await db.SaveChangesAsync(ct);
        await LogAuditAsync(adminId, adminName,
            warning is null ? "AiDrafted" : "AiDraftedWithFallback",
            "RolePlayCard", cardId,
            $"AI-drafted role-play card: {card.ScenarioTitle} ({profession})"
            + (warning is null ? "" : $". Warning: {warning}"),
            ct);
        await CommitIfOwnedAsync(tx, ct);

        return new AdminRolePlayCardAiDraftResponse(
            CardId: cardId,
            Card: ProjectCardDetail(card, script),
            Warning: warning);
    }

    // Originality guard

    internal async Task<RolePlayCard?> FindNearestPublishedCardAsync(
        string candidateCombined,
        double threshold,
        CancellationToken ct)
    {
        var normalisedCandidate = NormaliseForSimilarity(candidateCombined);
        if (string.IsNullOrWhiteSpace(normalisedCandidate)) return null;

        // Pull published cards. Cap to 500 (latest first) — beyond that the
        // Levenshtein cost dominates and a duplicate would have been caught
        // by exact-match search anyway.
        var published = await db.RolePlayCards.AsNoTracking()
            .Where(c => c.Status == ContentStatus.Published)
            .OrderByDescending(c => c.PublishedAt ?? c.UpdatedAt)
            .Take(500)
            .Select(c => new { c.Id, c.ScenarioTitle, c.Background })
            .ToListAsync(ct);

        foreach (var p in published)
        {
            var other = NormaliseForSimilarity($"{p.ScenarioTitle} {p.Background}");
            if (string.IsNullOrWhiteSpace(other)) continue;
            var similarity = LevenshteinSimilarity(normalisedCandidate, other);
            if (similarity > threshold)
            {
                return new RolePlayCard
                {
                    Id = p.Id,
                    ScenarioTitle = p.ScenarioTitle,
                    Background = p.Background,
                };
            }
        }
        return null;
    }

    private static string NormaliseForSimilarity(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
        }
        return sb.ToString().Trim();
    }

    /// <summary>Length-normalised Levenshtein similarity in the range
    /// [0, 1]. Strings are compared up to their first 1024 characters to
    /// keep the matrix cost bounded.</summary>
    internal static double LevenshteinSimilarity(string a, string b)
    {
        if (string.IsNullOrEmpty(a) && string.IsNullOrEmpty(b)) return 1.0;
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return 0.0;
        const int Max = 1024;
        if (a.Length > Max) a = a.Substring(0, Max);
        if (b.Length > Max) b = b.Substring(0, Max);
        var distance = LevenshteinDistance(a, b);
        var longer = Math.Max(a.Length, b.Length);
        return longer == 0 ? 1.0 : 1.0 - (double)distance / longer;
    }

    private static int LevenshteinDistance(string a, string b)
    {
        var n = a.Length;
        var m = b.Length;
        var prev = new int[m + 1];
        var curr = new int[m + 1];
        for (var j = 0; j <= m; j++) prev[j] = j;
        for (var i = 1; i <= n; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= m; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }
        return prev[m];
    }

    // Card draft prompt + parser

    private static string BuildCardDraftUserMessage(
        string profession,
        string topic,
        string emotion,
        string difficulty,
        string candidateRole,
        string interlocutorRole,
        string communicationGoal,
        string? setting,
        string? sourceMaterial = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You are drafting an original OET Speaking role-play card. Produce a strict JSON object — no markdown, no commentary. The shape MUST be:");
        sb.AppendLine("{");
        sb.AppendLine("  \"scenarioTitle\": string,");
        sb.AppendLine("  \"setting\": string,");
        sb.AppendLine("  \"candidateRole\": string,");
        sb.AppendLine("  \"interlocutorRole\": string,");
        sb.AppendLine("  \"patientName\": string,");
        sb.AppendLine("  \"patientAge\": string,");
        sb.AppendLine("  \"background\": string,        // 2-4 sentence case background");
        sb.AppendLine("  \"tasks\": [string, string, string, string, string],   // 4-5 task bullets");
        sb.AppendLine("  \"prepTimeSeconds\": 180,");
        sb.AppendLine("  \"rolePlayTimeSeconds\": 300,");
        sb.AppendLine("  \"patientEmotion\": string,");
        sb.AppendLine("  \"communicationGoal\": string,");
        sb.AppendLine("  \"clinicalTopic\": string,");
        sb.AppendLine("  \"criteriaFocus\": [string, string, string],            // 2-3 of the 9 OET criteria codes");
        sb.AppendLine("  \"interlocutorScript\": {");
        sb.AppendLine("    \"openingResponse\": string,                          // exact first line the patient says");
        sb.AppendLine("    \"prompts\": [string, string, string],                // 2-3 cue prompts during the role-play");
        sb.AppendLine("    \"hiddenInformation\": string,                        // 2-3 sentences of facts NOT printed on the candidate card");
        sb.AppendLine("    \"resistanceLevel\": \"low\"|\"medium\"|\"high\",");
        sb.AppendLine("    \"closingCue\": string,                               // how the role-play ends if the candidate handles the case well");
        sb.AppendLine("    \"emotionalState\": string,                           // 1-sentence description of the affect");
        sb.AppendLine("    \"layLanguageTriggers\": [string, string, string]    // 3-4 jargon terms the candidate must rephrase");
        sb.AppendLine("  }");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("Constraints:");
        sb.AppendLine($"- Profession: {profession}");
        sb.AppendLine($"- Clinical topic / scenario seed: {topic}");
        sb.AppendLine($"- Patient emotion: {emotion}");
        sb.AppendLine($"- Difficulty: {difficulty} (core | extension | exam)");
        sb.AppendLine($"- Candidate role: {candidateRole}");
        sb.AppendLine($"- Interlocutor role: {interlocutorRole}");
        sb.AppendLine($"- Communication goal: {communicationGoal}");
        if (!string.IsNullOrWhiteSpace(setting))
        {
            sb.AppendLine($"- Setting: {setting}");
        }
        sb.AppendLine("- The card must be ORIGINAL. Do NOT copy any real OET sample card. Vary surnames, exact ages, and clinical specifics.");
        sb.AppendLine("- Use the same OET Speaking style: 4-5 short task bullets that name the candidate's responsibilities.");
        sb.AppendLine("- Criteria focus codes MUST be drawn from: intelligibility, fluency, appropriateness, grammarExpression, relationshipBuilding, patientPerspective, structure, informationGathering, informationGiving.");
        sb.AppendLine("- The interlocutor script MUST stay hidden from the candidate at runtime.");
        if (!string.IsNullOrWhiteSpace(sourceMaterial))
        {
            // WS9 (SPK-007) — ground the draft in OCR/text extracted from an
            // imported source PDF. Truncate to keep the prompt bounded; the
            // model uses this as reference, NOT a verbatim source (the
            // originality guard still rejects near-duplicates of published cards).
            var trimmed = sourceMaterial.Trim();
            if (trimmed.Length > 6000) trimmed = trimmed[..6000];
            sb.AppendLine();
            sb.AppendLine("SOURCE MATERIAL (extracted from the admin's own imported paper — use as reference to structure the card; do NOT reproduce verbatim):");
            sb.AppendLine("\"\"\"");
            sb.AppendLine(trimmed);
            sb.AppendLine("\"\"\"");
        }
        sb.AppendLine();
        sb.AppendLine("Return ONLY the JSON object.");
        return sb.ToString();
    }

    private sealed record ParsedCardDraft(
        string ScenarioTitle,
        string Setting,
        string CandidateRole,
        string InterlocutorRole,
        string? PatientName,
        string? PatientAge,
        string Background,
        string[] Tasks,
        int PrepTimeSeconds,
        int RolePlayTimeSeconds,
        string PatientEmotion,
        string CommunicationGoal,
        string ClinicalTopic,
        string[] CriteriaFocus,
        string OpeningResponse,
        string[] Prompts,
        string HiddenInformation,
        string ResistanceLevel,
        string ClosingCue,
        string EmotionalState,
        string? ProfessionRoleNotes,
        string[] LayLanguageTriggers);

    private static readonly HashSet<string> AllowedCriteriaCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "intelligibility","fluency","appropriateness","grammarExpression",
        "relationshipBuilding","patientPerspective","structure",
        "informationGathering","informationGiving",
    };

    private static ParsedCardDraft? TryParseCardDraft(string? completion)
    {
        if (string.IsNullOrWhiteSpace(completion)) return null;
        var jsonText = ExtractJsonBlock(completion);
        if (jsonText is null) return null;

        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            var title = SafeString(root, "scenarioTitle");
            var setting = SafeString(root, "setting");
            var candidateRole = SafeString(root, "candidateRole");
            var interlocutorRole = SafeString(root, "interlocutorRole");
            var patientName = SafeString(root, "patientName");
            var patientAge = SafeString(root, "patientAge");
            var background = SafeString(root, "background");
            var tasks = ReadStringArray(root, "tasks").Take(5).ToArray();
            var prepTime = ReadInt(root, "prepTimeSeconds", 180);
            var rolePlayTime = ReadInt(root, "rolePlayTimeSeconds", 300);
            var emotion = SafeString(root, "patientEmotion") ?? "worried";
            var goal = SafeString(root, "communicationGoal") ?? "Inform";
            var clinical = SafeString(root, "clinicalTopic") ?? "general";
            var criteria = ReadStringArray(root, "criteriaFocus")
                .Where(c => AllowedCriteriaCodes.Contains(c))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(4).ToArray();

            if (string.IsNullOrWhiteSpace(title)) return null;
            if (string.IsNullOrWhiteSpace(setting)) return null;
            if (string.IsNullOrWhiteSpace(candidateRole)) return null;
            if (string.IsNullOrWhiteSpace(background)) return null;
            if (tasks.Length < 3) return null;
            if (criteria.Length < 1) return null;

            string opening = "";
            string[] prompts = Array.Empty<string>();
            string hidden = "";
            string resistance = "low";
            string closing = "";
            string emotionalState = "";
            string? professionRoleNotes = null;
            string[] layTriggers = Array.Empty<string>();
            if (root.TryGetProperty("interlocutorScript", out var iEl) && iEl.ValueKind == JsonValueKind.Object)
            {
                opening = SafeString(iEl, "openingResponse") ?? "";
                prompts = ReadStringArray(iEl, "prompts").Take(3).ToArray();
                hidden = SafeString(iEl, "hiddenInformation") ?? "";
                resistance = (SafeString(iEl, "resistanceLevel") ?? "low").Trim().ToLowerInvariant();
                closing = SafeString(iEl, "closingCue") ?? "";
                emotionalState = SafeString(iEl, "emotionalState") ?? emotion;
                professionRoleNotes = SafeString(iEl, "professionRoleNotes");
                layTriggers = ReadStringArray(iEl, "layLanguageTriggers").Take(6).ToArray();
            }
            if (string.IsNullOrWhiteSpace(opening)) return null;

            return new ParsedCardDraft(
                ScenarioTitle: title!.Trim(),
                Setting: setting!.Trim(),
                CandidateRole: candidateRole!.Trim(),
                InterlocutorRole: string.IsNullOrWhiteSpace(interlocutorRole) ? "Patient" : interlocutorRole!.Trim(),
                PatientName: patientName,
                PatientAge: patientAge,
                Background: background!.Trim(),
                Tasks: tasks,
                PrepTimeSeconds: prepTime,
                RolePlayTimeSeconds: rolePlayTime,
                PatientEmotion: emotion.Trim().ToLowerInvariant(),
                CommunicationGoal: goal.Trim(),
                ClinicalTopic: clinical.Trim(),
                CriteriaFocus: criteria,
                OpeningResponse: opening.Trim(),
                Prompts: prompts,
                HiddenInformation: hidden.Trim(),
                ResistanceLevel: resistance is "low" or "medium" or "high" ? resistance : "low",
                ClosingCue: closing.Trim(),
                EmotionalState: emotionalState.Trim(),
                ProfessionRoleNotes: professionRoleNotes,
                LayLanguageTriggers: layTriggers);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static ParsedCardDraft BuildFallbackCardDraft(
        string profession,
        string topic,
        string emotion,
        string difficulty,
        string candidateRole,
        string interlocutorRole,
        string communicationGoal,
        string? setting)
    {
        var name = profession switch
        {
            "nursing" => "Mr Jordan Reyes",
            "medicine" => "Mrs Anya Patel",
            "pharmacy" => "Mr Leon Park",
            "physiotherapy" => "Ms Imani Cole",
            _ => "Mr Sam Carter",
        };
        var settingResolved = setting ?? profession switch
        {
            "nursing" => "Surgical ward, mid-morning",
            "medicine" => "GP clinic, scheduled appointment",
            "pharmacy" => "Community pharmacy consultation room",
            "physiotherapy" => "Outpatient physiotherapy clinic",
            _ => "Outpatient clinic",
        };
        var tasks = new[]
        {
            $"Find out how the {interlocutorRole.ToLowerInvariant()} is feeling and check their main concerns.",
            $"Explain the relevant aspects of {topic} in plain, jargon-free language.",
            $"Acknowledge the {emotion} feelings and work through any worries.",
            "Negotiate a practical plan that the patient is willing to follow.",
            "Confirm understanding and arrange follow-up.",
        };
        var prompts = new[]
        {
            "I'm not really sure I understand — could you explain that another way?",
            "What if it doesn't work? I have heard of people having problems with this.",
            "I'd rather not bother my family with this. Can we keep it between us?",
        };
        return new ParsedCardDraft(
            ScenarioTitle: $"Drafting topic: {topic}",
            Setting: settingResolved,
            CandidateRole: candidateRole,
            InterlocutorRole: interlocutorRole,
            PatientName: name,
            PatientAge: "52",
            Background: $"You are the {candidateRole.ToLowerInvariant()} on shift. The {interlocutorRole.ToLowerInvariant()} attends today regarding {topic}. Recent notes suggest some additional context that you will need to clarify in the consultation.",
            Tasks: tasks,
            PrepTimeSeconds: 180,
            RolePlayTimeSeconds: 300,
            PatientEmotion: emotion,
            CommunicationGoal: communicationGoal,
            ClinicalTopic: topic,
            CriteriaFocus: new[] { "informationGiving", "patientPerspective", "relationshipBuilding" },
            OpeningResponse: "I hope this won't take too long — I have a lot on my mind today.",
            Prompts: prompts,
            HiddenInformation: $"The patient has a personal reason to be {emotion} that they will only reveal if directly asked with empathy. Accept advice once that concern is acknowledged.",
            ResistanceLevel: difficulty == "exam" ? "high" : "medium",
            ClosingCue: "Accepts the plan once their concern is heard and a clear next step is agreed.",
            EmotionalState: $"{emotion} but trying to stay polite",
            ProfessionRoleNotes: null,
            LayLanguageTriggers: new[] { "diagnosis", "treatment", "adherence", "prognosis" });
    }

    // JSON helpers (private to this file)

    private static string? ExtractJsonBlock(string completion)
    {
        var firstBrace = completion.IndexOf('{');
        var lastBrace = completion.LastIndexOf('}');
        if (firstBrace < 0 || lastBrace <= firstBrace) return null;
        return completion.Substring(firstBrace, lastBrace - firstBrace + 1);
    }

    private static string? SafeString(JsonElement root, params string[] propNames)
    {
        foreach (var prop in propNames)
        {
            if (!root.TryGetProperty(prop, out var el)) continue;
            if (el.ValueKind == JsonValueKind.String) return el.GetString();
            if (el.ValueKind == JsonValueKind.Number) return el.GetRawText();
        }
        return null;
    }

    private static string[] ReadStringArray(JsonElement root, string propName)
    {
        if (!root.TryGetProperty(propName, out var el) || el.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }
        var list = new List<string>();
        foreach (var item in el.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                var s = item.GetString();
                if (!string.IsNullOrWhiteSpace(s)) list.Add(s.Trim());
            }
        }
        return list.ToArray();
    }

    private static int ReadInt(JsonElement root, string propName, int fallback)
    {
        if (root.TryGetProperty(propName, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var v))
        {
            return v;
        }
        return fallback;
    }

    // The shared parser knows the hyphenated ids and every allied profession, so none of them is read as Medicine.
    private static string GuessCandidateRole(string profession) => RulebookProfessionParser.TryParse(profession, out var parsed)
        ? parsed switch
        {
            ExamProfession.Nursing => "Nurse",
            ExamProfession.Medicine => "Doctor",
            ExamProfession.Pharmacy => "Pharmacist",
            ExamProfession.Physiotherapy => "Physiotherapist",
            ExamProfession.Dentistry => "Dentist",
            ExamProfession.OccupationalTherapy => "Occupational therapist",
            ExamProfession.Radiography => "Radiographer",
            ExamProfession.Optometry => "Optometrist",
            ExamProfession.Podiatry => "Podiatrist",
            ExamProfession.SpeechPathology => "Speech pathologist",
            ExamProfession.Dietetics => "Dietitian",
            ExamProfession.Veterinary => "Veterinarian",
            _ => "Health professional",
        }
        : "Health professional";

    private static ExamProfession ParseProfessionToExam(string profession)
        => string.Equals(profession, "doctor", StringComparison.OrdinalIgnoreCase)
            ? ExamProfession.Medicine
            : RulebookProfessionParser.Require(profession);
}
