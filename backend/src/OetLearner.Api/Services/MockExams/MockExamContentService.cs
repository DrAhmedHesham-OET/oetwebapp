using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.MockExams;

/// <summary>One profession's form inside a set: its Writing task and its two-card Speaking set.</summary>
public sealed record MockExamFormManifest(string Profession, Guid WritingScenarioId, string SpeakingMockSetId);

/// <summary>
/// The import contract of an exclusive Mock Exam set (brief section 12). Listening and Reading are referenced by their
/// content papers (audio, answer keys, texts and question papers are uploaded through the existing content pipelines and
/// must stay hidden from Practice); each profession's form names its Writing task (case notes, task, model answer) and
/// its Speaking mock set (two candidate cards with role-player cards and private personas).
/// </summary>
public sealed record MockExamManifest(
    string Code,
    string Title,
    IReadOnlyList<string> Professions,
    string ListeningPaperId,
    string ReadingPaperId,
    IReadOnlyList<MockExamFormManifest> Forms,
    string ScoringMappingVersion,
    string? CalibrationReference,
    IReadOnlyDictionary<string, string>? Rubrics,
    string? Notes);

public sealed record MockExamValidationIssue(string Severity, string Code, string Message);

/// <summary>
/// Exclusive Mock Exam content: import, validation, the Draft → Review → Approved → Published → Retired lifecycle,
/// immutable versions, the duplicate check, the content fingerprint that detects a change after approval, inventory and
/// the unseen-set assignment (brief section 12).
/// </summary>
public static class MockExamContentService
{
    public const string BundleMockType = "exam_centre";
    public const int ListeningMinutes = 50;
    public const int ReadingMinutes = 60;

    public static MockExamManifest ParseManifest(string json)
    {
        MockExamManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<MockExamManifest>(json, JsonSupport.Options);
        }
        catch (JsonException ex)
        {
            throw ApiException.Validation("mock_exam_manifest_invalid", "The set manifest is not valid JSON: " + ex.Message);
        }

        if (manifest is null)
        {
            throw ApiException.Validation("mock_exam_manifest_invalid", "The set manifest is empty.");
        }

        var code = (manifest.Code ?? string.Empty).Trim().ToUpperInvariant();
        if (code.Length is < 3 or > 40 || code.Any(c => !(char.IsLetterOrDigit(c) || c is '-' or '_')))
        {
            throw ApiException.Validation("mock_exam_manifest_code", "The set code must be 3-40 letters, digits, '-' or '_'.");
        }

        var professions = (manifest.Professions ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim().ToLowerInvariant())
            .Distinct()
            .ToList();
        var forms = (manifest.Forms ?? [])
            .Select(f => new MockExamFormManifest((f.Profession ?? string.Empty).Trim().ToLowerInvariant(), f.WritingScenarioId, (f.SpeakingMockSetId ?? string.Empty).Trim()))
            .ToList();
        return manifest with
        {
            Code = code,
            Title = (manifest.Title ?? string.Empty).Trim(),
            Professions = professions,
            ListeningPaperId = (manifest.ListeningPaperId ?? string.Empty).Trim(),
            ReadingPaperId = (manifest.ReadingPaperId ?? string.Empty).Trim(),
            Forms = forms,
            ScoringMappingVersion = (manifest.ScoringMappingVersion ?? string.Empty).Trim(),
            CalibrationReference = string.IsNullOrWhiteSpace(manifest.CalibrationReference) ? null : manifest.CalibrationReference.Trim(),
        };
    }

    public static string ManifestHash(MockExamManifest m)
    {
        var canonical = string.Join("|",
            m.ListeningPaperId, m.ReadingPaperId,
            string.Join(",", m.Forms.OrderBy(f => f.Profession).Select(f => $"{f.Profession}:{f.WritingScenarioId:N}:{f.SpeakingMockSetId}")));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    public static async Task<MockExamSet> ImportAsync(LearnerDbContext db, string manifestJson, string actorId, CancellationToken ct)
    {
        var manifest = ParseManifest(manifestJson);
        var hash = ManifestHash(manifest);
        var duplicate = await db.MockExamSets.AsNoTracking()
            .Where(s => s.ContentHash == hash && s.Status != MockExamSetStatuses.Retired)
            .Select(s => new { s.Code, s.Version })
            .FirstOrDefaultAsync(ct);
        if (duplicate is not null)
        {
            throw ApiException.Conflict("mock_exam_set_duplicate",
                $"The same content is already set {duplicate.Code} version {duplicate.Version}.");
        }

        var latestVersion = await db.MockExamSets.AsNoTracking()
            .Where(s => s.Code == manifest.Code)
            .Select(s => (int?)s.Version)
            .MaxAsync(ct) ?? 0;
        var openDraft = await db.MockExamSets.AsNoTracking()
            .AnyAsync(s => s.Code == manifest.Code && (s.Status == MockExamSetStatuses.Draft || s.Status == MockExamSetStatuses.Review), ct);
        if (openDraft)
        {
            throw ApiException.Conflict("mock_exam_set_open_version",
                $"Set {manifest.Code} already has a version in Draft or Review. Edit or finish that version first.");
        }

        var now = DateTimeOffset.UtcNow;
        var set = new MockExamSet
        {
            Id = "mes_" + Guid.NewGuid().ToString("N"),
            Code = manifest.Code,
            Version = latestVersion + 1,
            Title = string.IsNullOrWhiteSpace(manifest.Title) ? manifest.Code : MockExamLedger.Fit(manifest.Title, 200),
            Status = MockExamSetStatuses.Draft,
            ProfessionsCsv = string.Join(",", manifest.Professions),
            ListeningPaperId = manifest.ListeningPaperId,
            ReadingPaperId = manifest.ReadingPaperId,
            FormsJson = JsonSerializer.Serialize(manifest.Forms, JsonSupport.Options),
            ManifestJson = JsonSerializer.Serialize(manifest, JsonSupport.Options),
            ScoringMappingVersion = MockExamLedger.Fit(manifest.ScoringMappingVersion, 64),
            CalibrationReference = manifest.CalibrationReference is null ? null : MockExamLedger.Fit(manifest.CalibrationReference, 256),
            ValidationJson = "{}",
            ContentHash = hash,
            CreatedBy = actorId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.MockExamSets.Add(set);
        var issues = await ValidateAsync(db, set, manifest, ct);
        set.ValidationJson = SerializeValidation(issues, null);
        return set;
    }

    public static async Task<MockExamSet> UpdateDraftAsync(LearnerDbContext db, string setId, string manifestJson, CancellationToken ct)
    {
        var set = await db.MockExamSets.FirstOrDefaultAsync(s => s.Id == setId, ct)
            ?? throw ApiException.NotFound("mock_exam_set_not_found", "Set not found.");
        if (set.Status != MockExamSetStatuses.Draft)
        {
            throw ApiException.Conflict("mock_exam_set_immutable", "Only a Draft version can be edited. Import a new version instead.");
        }

        var manifest = ParseManifest(manifestJson);
        if (!string.Equals(manifest.Code, set.Code, StringComparison.Ordinal))
        {
            throw ApiException.Validation("mock_exam_set_code_change", "The set code cannot change within a version.");
        }

        var hash = ManifestHash(manifest);
        var duplicate = await db.MockExamSets.AsNoTracking()
            .AnyAsync(s => s.Id != set.Id && s.ContentHash == hash && s.Status != MockExamSetStatuses.Retired, ct);
        if (duplicate)
        {
            throw ApiException.Conflict("mock_exam_set_duplicate", "Another set already has exactly this content.");
        }

        set.Title = string.IsNullOrWhiteSpace(manifest.Title) ? manifest.Code : MockExamLedger.Fit(manifest.Title, 200);
        set.ProfessionsCsv = string.Join(",", manifest.Professions);
        set.ListeningPaperId = manifest.ListeningPaperId;
        set.ReadingPaperId = manifest.ReadingPaperId;
        set.FormsJson = JsonSerializer.Serialize(manifest.Forms, JsonSupport.Options);
        set.ManifestJson = JsonSerializer.Serialize(manifest, JsonSupport.Options);
        set.ScoringMappingVersion = MockExamLedger.Fit(manifest.ScoringMappingVersion, 64);
        set.CalibrationReference = manifest.CalibrationReference is null ? null : MockExamLedger.Fit(manifest.CalibrationReference, 256);
        set.ContentHash = hash;
        set.UpdatedAt = DateTimeOffset.UtcNow;
        set.ValidationJson = SerializeValidation(await ValidateAsync(db, set, manifest, ct), null);
        return set;
    }

    public static MockExamManifest ManifestOf(MockExamSet set) => ParseManifest(set.ManifestJson);

    public static string SerializeValidation(IReadOnlyList<MockExamValidationIssue> issues, string? fingerprint)
        => JsonSerializer.Serialize(new
        {
            checkedAt = DateTimeOffset.UtcNow,
            errors = issues.Count(i => i.Severity == "error"),
            warnings = issues.Count(i => i.Severity == "warning"),
            issues,
            fingerprint,
        }, JsonSupport.Options);

    public static string? StoredFingerprint(MockExamSet set)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(set.ValidationJson) ? "{}" : set.ValidationJson);
            return doc.RootElement.TryGetProperty("fingerprint", out var fp) && fp.ValueKind == JsonValueKind.String ? fp.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Every rule of the import contract; errors block Review, Approval and Publication.</summary>
    public static async Task<IReadOnlyList<MockExamValidationIssue>> ValidateAsync(
        LearnerDbContext db, MockExamSet set, MockExamManifest manifest, CancellationToken ct)
    {
        var issues = new List<MockExamValidationIssue>();
        void Error(string code, string message) => issues.Add(new("error", code, message));
        void Warn(string code, string message) => issues.Add(new("warning", code, message));

        if (string.IsNullOrWhiteSpace(manifest.Title)) Error("title_missing", "The set needs a title.");
        if (manifest.Professions.Count == 0) Error("professions_missing", "List at least one profession.");
        if (string.IsNullOrWhiteSpace(manifest.ScoringMappingVersion)) Error("scoring_mapping_missing", "Name the approved scoring mapping version for this form.");
        if (manifest.Rubrics is null || !manifest.Rubrics.ContainsKey("writing") || !manifest.Rubrics.ContainsKey("speaking"))
        {
            Error("rubrics_missing", "Name the Writing and Speaking rubric versions (rubrics.writing, rubrics.speaking).");
        }
        if (string.IsNullOrWhiteSpace(manifest.CalibrationReference))
        {
            Warn("calibration_missing", "No calibration reference recorded (owner decision: calibration evidence before launch).");
        }

        await ValidateObjectivePaperAsync(db, issues, "listening", manifest.ListeningPaperId, ct);
        await ValidateObjectivePaperAsync(db, issues, "reading", manifest.ReadingPaperId, ct);

        // Exclusive pool: no other live set may reuse a paper, task or Speaking set.
        var otherSets = await db.MockExamSets.AsNoTracking()
            .Where(s => s.Id != set.Id && s.Code != set.Code && s.Status != MockExamSetStatuses.Retired)
            .Select(s => new { s.Code, s.ListeningPaperId, s.ReadingPaperId, s.FormsJson })
            .ToListAsync(ct);
        foreach (var other in otherSets)
        {
            if (other.ListeningPaperId == manifest.ListeningPaperId || other.ReadingPaperId == manifest.ReadingPaperId)
            {
                Error("paper_reused", $"A Listening or Reading paper is already used by set {other.Code}.");
            }
            var otherForms = JsonSupport.Deserialize<List<MockExamFormManifest>>(other.FormsJson, []);
            if (otherForms.Any(o => manifest.Forms.Any(f => f.WritingScenarioId == o.WritingScenarioId || f.SpeakingMockSetId == o.SpeakingMockSetId)))
            {
                Error("form_reused", $"A Writing task or Speaking set is already used by set {other.Code}.");
            }
        }

        foreach (var profession in manifest.Professions)
        {
            var forms = manifest.Forms.Where(f => f.Profession == profession).ToList();
            if (forms.Count == 0)
            {
                Error("form_missing", $"No form for {profession}: add its Writing task and Speaking set.");
                continue;
            }
            if (forms.Count > 1) Error("form_duplicate", $"{profession} has more than one form.");
            await ValidateFormAsync(db, issues, forms[0], ct);
        }

        foreach (var orphan in manifest.Forms.Where(f => !manifest.Professions.Contains(f.Profession)))
        {
            Error("form_unlisted_profession", $"A form names {orphan.Profession}, which is not in the profession list.");
        }

        return issues;
    }

    private static async Task ValidateObjectivePaperAsync(LearnerDbContext db, List<MockExamValidationIssue> issues, string subtest, string paperId, CancellationToken ct)
    {
        var label = subtest == "listening" ? "Listening" : "Reading";
        if (string.IsNullOrWhiteSpace(paperId))
        {
            issues.Add(new("error", $"{subtest}_missing", $"Choose the {label} paper."));
            return;
        }

        var paper = await db.ContentPapers.AsNoTracking().FirstOrDefaultAsync(p => p.Id == paperId, ct);
        if (paper is null || !string.Equals(paper.SubtestCode, subtest, StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(new("error", $"{subtest}_not_found", $"The {label} paper {paperId} was not found."));
            return;
        }
        if (paper.Status != ContentStatus.Published)
        {
            issues.Add(new("error", $"{subtest}_not_published", $"The {label} paper must be published (its publish gates check audio, keys and structure)."));
        }
        if (paper.CandidateVisible)
        {
            issues.Add(new("error", $"{subtest}_visible_in_practice", $"The {label} paper is visible to candidates. Hide it (Candidate visible = off) so it stays exclusive to the Mock Exam Centre."));
        }

        var usedInPractice = await db.MockBundleSections.AsNoTracking()
            .Where(s => s.ContentPaperId == paperId)
            .Join(db.MockBundles.AsNoTracking(), s => s.MockBundleId, b => b.Id, (s, b) => b)
            .AnyAsync(b => b.MockType != BundleMockType, ct);
        if (usedInPractice)
        {
            issues.Add(new("error", $"{subtest}_used_in_practice_mock", $"The {label} paper is part of a practice mock. Use an exclusive paper."));
        }

        if (subtest == "listening")
        {
            var hasAudio = await db.ContentPaperAssets.AsNoTracking().AnyAsync(a => a.PaperId == paperId && a.Role == PaperAssetRole.Audio, ct);
            if (!hasAudio) issues.Add(new("error", "listening_audio_missing", "The Listening paper has no audio."));
            var keys = await db.ListeningQuestions.AsNoTracking().Where(q => q.PaperId == paperId).Select(q => q.CorrectAnswerJson).ToListAsync(ct);
            if (keys.Count != 42) issues.Add(new("error", "listening_question_count", $"The Listening paper has {keys.Count} questions; a full paper has 42."));
            if (keys.Any(IsEmptyKey)) issues.Add(new("error", "listening_key_missing", "Some Listening questions have no answer key."));
        }
        else
        {
            var hasPaper = await db.ContentPaperAssets.AsNoTracking().AnyAsync(a => a.PaperId == paperId && a.Role == PaperAssetRole.QuestionPaper, ct);
            if (!hasPaper) issues.Add(new("error", "reading_question_paper_missing", "The Reading paper has no question paper."));
            var keys = await db.ReadingQuestions.AsNoTracking()
                .Where(q => db.ReadingParts.Any(p => p.Id == q.ReadingPartId && p.PaperId == paperId))
                .Select(q => q.CorrectAnswerJson)
                .ToListAsync(ct);
            if (keys.Count != 42) issues.Add(new("error", "reading_question_count", $"The Reading paper has {keys.Count} questions; a full paper has 42."));
            if (keys.Any(IsEmptyKey)) issues.Add(new("error", "reading_key_missing", "Some Reading questions have no answer key."));
        }
    }

    private static bool IsEmptyKey(string? json)
        => string.IsNullOrWhiteSpace(json) || json.Trim() is "\"\"" or "[]" or "null" or "{}";

    private static async Task ValidateFormAsync(LearnerDbContext db, List<MockExamValidationIssue> issues, MockExamFormManifest form, CancellationToken ct)
    {
        var p = form.Profession;
        var scenario = await db.WritingScenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == form.WritingScenarioId, ct);
        if (scenario is null)
        {
            issues.Add(new("error", "writing_task_not_found", $"{p}: the Writing task was not found."));
        }
        else
        {
            if (!string.Equals(scenario.Profession?.Trim(), p, StringComparison.OrdinalIgnoreCase))
                issues.Add(new("error", "writing_task_profession", $"{p}: the Writing task belongs to {scenario.Profession}."));
            if (string.Equals(scenario.Status, "published", StringComparison.OrdinalIgnoreCase))
                issues.Add(new("error", "writing_task_in_practice", $"{p}: the Writing task is published in Practice. Use an unpublished (exclusive) task."));
            if (string.IsNullOrWhiteSpace(scenario.TaskPromptMarkdown))
                issues.Add(new("error", "writing_task_prompt_missing", $"{p}: the Writing task has no task instructions."));
            var notes = await db.WritingScenarioStructuredSentences.AsNoTracking().CountAsync(s => s.ScenarioId == scenario.Id, ct);
            if (notes == 0) issues.Add(new("error", "writing_case_notes_missing", $"{p}: the Writing task has no case notes."));
            var model = await db.WritingTaskModelAnswers.AsNoTracking()
                .AnyAsync(a => a.ScenarioId == scenario.Id && a.Status == WritingAssessmentModelAnswerStatus.Ready && a.ModelAnswerText != null && a.ModelAnswerText != "", ct);
            if (!model) issues.Add(new("error", "writing_model_answer_missing", $"{p}: the Writing task has no approved (Ready) model answer."));
        }

        var speaking = await db.SpeakingMockSets.AsNoTracking().FirstOrDefaultAsync(s => s.Id == form.SpeakingMockSetId, ct);
        if (speaking is null)
        {
            issues.Add(new("error", "speaking_set_not_found", $"{p}: the Speaking set was not found."));
            return;
        }
        if (!string.Equals(speaking.ProfessionId?.Trim(), p, StringComparison.OrdinalIgnoreCase))
            issues.Add(new("error", "speaking_set_profession", $"{p}: the Speaking set belongs to {speaking.ProfessionId}."));
        if (speaking.Status == SpeakingMockSetStatus.Published)
            issues.Add(new("error", "speaking_set_in_practice", $"{p}: the Speaking set is published in Practice. Keep it in Draft so it stays exclusive."));
        if (string.Equals(speaking.RolePlay1ContentId, speaking.RolePlay2ContentId, StringComparison.Ordinal))
            issues.Add(new("error", "speaking_cards_same", $"{p}: the Speaking set needs two different cards."));

        foreach (var contentId in new[] { speaking.RolePlay1ContentId, speaking.RolePlay2ContentId })
        {
            var card = await db.RolePlayCards.AsNoTracking().FirstOrDefaultAsync(c => c.ContentItemId == contentId, ct);
            if (card is null)
            {
                issues.Add(new("error", "speaking_card_missing", $"{p}: a Speaking candidate card ({contentId}) is missing."));
                continue;
            }
            var persona = await db.InterlocutorScripts.AsNoTracking().AnyAsync(s => s.RolePlayCardId == card.Id && !s.NeedsOwnerInput, ct);
            if (!persona) issues.Add(new("error", "speaking_roleplayer_missing", $"{p}: card '{card.ScenarioTitle}' has no ready role-player card / persona."));
        }
    }

    /// <summary>A fingerprint of everything a candidate sees; a change after approval takes the set out of assignment.</summary>
    public static async Task<string> FingerprintAsync(LearnerDbContext db, MockExamManifest manifest, CancellationToken ct)
    {
        var sb = new StringBuilder();
        foreach (var paperId in new[] { manifest.ListeningPaperId, manifest.ReadingPaperId })
        {
            var p = await db.ContentPapers.AsNoTracking().Where(x => x.Id == paperId)
                .Select(x => new { x.PublishedRevisionId, x.Status }).FirstOrDefaultAsync(ct);
            // The published revision, not the row version: background jobs (PDF text extraction, script maintenance)
            // rewrite a paper's row without changing its published content, which made a freshly published set
            // unassignable ("no unseen Mock paper").
            sb.Append(paperId).Append(':').Append(p?.PublishedRevisionId).Append(':').Append(p?.Status).Append('|');
        }
        foreach (var form in manifest.Forms.OrderBy(f => f.Profession))
        {
            var s = await db.WritingScenarios.AsNoTracking().Where(x => x.Id == form.WritingScenarioId)
                .Select(x => new { x.TaskPromptMarkdown, x.Version, x.StimulusPdfMediaAssetId, x.RecipientRawText }).FirstOrDefaultAsync(ct);
            var notes = await db.WritingScenarioStructuredSentences.AsNoTracking().Where(x => x.ScenarioId == form.WritingScenarioId)
                .OrderBy(x => x.Ordinal).Select(x => x.SentenceText).ToListAsync(ct);
            sb.Append(form.Profession).Append(':').Append(s?.Version).Append(':').Append(s?.TaskPromptMarkdown).Append(':')
              .Append(s?.StimulusPdfMediaAssetId).Append(':').Append(s?.RecipientRawText).Append(':').Append(string.Join("\n", notes)).Append('|');
            var set = await db.SpeakingMockSets.AsNoTracking().Where(x => x.Id == form.SpeakingMockSetId)
                .Select(x => new { x.RolePlay1ContentId, x.RolePlay2ContentId }).FirstOrDefaultAsync(ct);
            sb.Append(set?.RolePlay1ContentId).Append(':').Append(set?.RolePlay2ContentId).Append('|');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant();
    }

    /// <summary>Draft → Review → Approved → Published → Retired, plus Review → Draft. Approval and publication need zero errors.</summary>
    public static async Task<MockExamSet> TransitionAsync(LearnerDbContext db, string setId, string action, string actorId, CancellationToken ct)
    {
        var set = await db.MockExamSets.FirstOrDefaultAsync(s => s.Id == setId, ct)
            ?? throw ApiException.NotFound("mock_exam_set_not_found", "Set not found.");
        var manifest = ManifestOf(set);
        var now = DateTimeOffset.UtcNow;

        async Task RequireValidAsync()
        {
            var issues = await ValidateAsync(db, set, manifest, ct);
            set.ValidationJson = SerializeValidation(issues, StoredFingerprint(set));
            var errors = issues.Where(i => i.Severity == "error").ToList();
            if (errors.Count > 0)
            {
                throw ApiException.Validation("mock_exam_set_invalid",
                    $"The set has {errors.Count} validation error(s): " + string.Join(" ", errors.Take(5).Select(e => e.Message)));
            }
        }

        switch (action)
        {
            case "submit_review":
                if (set.Status != MockExamSetStatuses.Draft) throw ApiException.Conflict("mock_exam_set_state", "Only a Draft can go to Review.");
                await RequireValidAsync();
                set.Status = MockExamSetStatuses.Review;
                break;
            case "return_draft":
                if (set.Status != MockExamSetStatuses.Review) throw ApiException.Conflict("mock_exam_set_state", "Only a set in Review can return to Draft.");
                set.Status = MockExamSetStatuses.Draft;
                break;
            case "approve":
                if (set.Status != MockExamSetStatuses.Review) throw ApiException.Conflict("mock_exam_set_state", "Only a set in Review can be approved.");
                if (string.Equals(set.CreatedBy, actorId, StringComparison.Ordinal))
                {
                    throw ApiException.Conflict("mock_exam_set_second_person", "A different admin must approve the set (four-eyes review).");
                }
                await RequireValidAsync();
                set.Status = MockExamSetStatuses.Approved;
                set.ReviewedBy = actorId;
                set.ReviewedAt = now;
                set.ApprovedBy = actorId;
                set.ApprovedAt = now;
                set.ValidationJson = SerializeValidation(await ValidateAsync(db, set, manifest, ct), await FingerprintAsync(db, manifest, ct));
                break;
            case "publish":
                if (set.Status != MockExamSetStatuses.Approved) throw ApiException.Conflict("mock_exam_set_state", "Only an Approved set can be published.");
                await RequireValidAsync();
                var fingerprint = await FingerprintAsync(db, manifest, ct);
                if (!string.Equals(fingerprint, StoredFingerprint(set), StringComparison.Ordinal))
                {
                    throw ApiException.Conflict("mock_exam_set_changed_since_approval",
                        "A paper, task or Speaking set changed after approval. Return the set to Draft and approve it again.");
                }
                await EnsureBundleAsync(db, set, actorId, now, ct);
                set.Status = MockExamSetStatuses.Published;
                set.PublishedAt = now;
                // Older published versions of the same code stop being assigned.
                var older = await db.MockExamSets.Where(s => s.Code == set.Code && s.Id != set.Id && s.Status == MockExamSetStatuses.Published).ToListAsync(ct);
                foreach (var o in older)
                {
                    o.Status = MockExamSetStatuses.Retired;
                    o.RetiredAt = now;
                    o.UpdatedAt = now;
                }
                break;
            case "retire":
                if (set.Status is not (MockExamSetStatuses.Published or MockExamSetStatuses.Approved))
                    throw ApiException.Conflict("mock_exam_set_state", "Only an Approved or Published set can be retired.");
                set.Status = MockExamSetStatuses.Retired;
                set.RetiredAt = now;
                break;
            default:
                throw ApiException.Validation("mock_exam_set_action", "Unknown action.");
        }

        set.UpdatedAt = now;
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud_{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = actorId,
            ActorName = actorId,
            Action = "Mock Exam Set " + action,
            ResourceType = "MockExamSet",
            ResourceId = set.Id,
            Details = $"{set.Code} v{set.Version} -> {set.Status}",
        });
        return set;
    }

    /// <summary>A hidden (Draft, exam_centre) mock bundle that the existing Listening/Reading engines bind to.</summary>
    private static async Task EnsureBundleAsync(LearnerDbContext db, MockExamSet set, string actorId, DateTimeOffset now, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(set.MockBundleId)
            && await db.MockBundles.AsNoTracking().AnyAsync(b => b.Id == set.MockBundleId, ct))
        {
            return;
        }

        var bundleId = "mb-mec-" + Guid.NewGuid().ToString("N")[..20];
        db.MockBundles.Add(new MockBundle
        {
            Id = bundleId,
            Title = MockExamLedger.Fit($"Mock Exam Centre {set.Code} v{set.Version}", 200),
            Slug = MockExamLedger.Fit($"mec-{set.Code.ToLowerInvariant()}-v{set.Version}-{bundleId[^6..]}", 200),
            MockType = BundleMockType,
            AppliesToAllProfessions = true,
            Status = ContentStatus.Draft,
            EstimatedDurationMinutes = ListeningMinutes + ReadingMinutes,
            Difficulty = "exam_ready",
            SourceProvenance = "mock-exam-centre",
            CreatedByAdminId = actorId,
            UpdatedByAdminId = actorId,
            CreatedAt = now,
            UpdatedAt = now,
        });
        var listeningSectionId = "mbs-mec-" + Guid.NewGuid().ToString("N")[..20];
        var readingSectionId = "mbs-mec-" + Guid.NewGuid().ToString("N")[..20];
        db.MockBundleSections.Add(new MockBundleSection
        {
            Id = listeningSectionId,
            MockBundleId = bundleId,
            SectionOrder = 1,
            SubtestCode = "listening",
            ContentPaperId = set.ListeningPaperId,
            TimeLimitMinutes = ListeningMinutes,
            ReviewEligible = false,
            IsRequired = true,
            CreatedAt = now,
        });
        db.MockBundleSections.Add(new MockBundleSection
        {
            Id = readingSectionId,
            MockBundleId = bundleId,
            SectionOrder = 2,
            SubtestCode = "reading",
            ContentPaperId = set.ReadingPaperId,
            TimeLimitMinutes = ReadingMinutes,
            ReviewEligible = false,
            IsRequired = true,
            CreatedAt = now,
        });
        set.MockBundleId = bundleId;
        set.ListeningBundleSectionId = listeningSectionId;
        set.ReadingBundleSectionId = readingSectionId;
    }

    /// <summary>Set codes this learner has seen (any sitting that started) or holds in an active sitting.</summary>
    private static async Task<HashSet<string>> UsedSetCodesAsync(LearnerDbContext db, string userId, CancellationToken ct)
    {
        var codes = await db.MockExamSittings.AsNoTracking()
            .Where(s => s.UserId == userId && (s.StartedAt != null || (s.State != MockExamSittingStates.Cancelled && s.State != MockExamSittingStates.Invalidated)))
            .Select(s => s.SetCode)
            .ToListAsync(ct);
        return codes.ToHashSet(StringComparer.Ordinal);
    }

    private static async Task<List<MockExamSet>> AssignableSetsAsync(LearnerDbContext db, string profession, CancellationToken ct)
    {
        var published = await db.MockExamSets.AsNoTracking()
            .Where(s => s.Status == MockExamSetStatuses.Published)
            .OrderBy(s => s.PublishedAt)
            .ThenBy(s => s.Code)
            .ToListAsync(ct);
        return published
            .Where(s => s.ProfessionsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries).Contains(profession, StringComparer.OrdinalIgnoreCase))
            .ToList();
    }

    public static async Task<int> UnseenPublishedSetCountAsync(LearnerDbContext db, string userId, string profession, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(profession)) return 0;
        var used = await UsedSetCodesAsync(db, userId, ct);
        return (await AssignableSetsAsync(db, profession, ct)).Count(s => !used.Contains(s.Code));
    }

    /// <summary>The next unseen published set whose content still matches its approval fingerprint.</summary>
    public static async Task<(MockExamSet Set, MockExamFormManifest Form)?> PickUnseenSetAsync(LearnerDbContext db, string userId, string profession, CancellationToken ct)
    {
        var used = await UsedSetCodesAsync(db, userId, ct);
        foreach (var set in (await AssignableSetsAsync(db, profession, ct)).Where(s => !used.Contains(s.Code)))
        {
            var manifest = ManifestOf(set);
            var form = manifest.Forms.FirstOrDefault(f => f.Profession == profession);
            if (form is null) continue;
            var fingerprint = await FingerprintAsync(db, manifest, ct);
            if (!string.Equals(fingerprint, StoredFingerprint(set), StringComparison.Ordinal)) continue;
            return (set, form);
        }
        return null;
    }

    /// <summary>Inventory per profession: published sets, sets with content drift, and Full Mocks sold but not yet sat.</summary>
    public static async Task<object> InventoryAsync(LearnerDbContext db, CancellationToken ct)
    {
        var sets = await db.MockExamSets.AsNoTracking().OrderBy(s => s.Code).ThenByDescending(s => s.Version).ToListAsync(ct);
        var drift = new HashSet<string>();
        foreach (var set in sets.Where(s => s.Status == MockExamSetStatuses.Published))
        {
            if (!string.Equals(await FingerprintAsync(db, ManifestOf(set), ct), StoredFingerprint(set), StringComparison.Ordinal))
            {
                drift.Add(set.Id);
            }
        }

        var professions = sets.SelectMany(s => s.ProfessionsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries)).Distinct().OrderBy(p => p).ToList();
        var occupied = MockExamUseStates.Occupying.ToArray();
        var now = DateTimeOffset.UtcNow;
        var liveLots = await db.MockExamEntitlementLots.AsNoTracking()
            .Where(l => l.Kind == MockExamEntitlementKinds.FullMock && l.ReversedAt == null && (l.ExpiresAt == null || l.ExpiresAt > now))
            .Select(l => new { l.Id, l.Quantity })
            .ToListAsync(ct);
        var used = await db.MockExamEntitlementUses.AsNoTracking()
            .Where(u => u.Kind == MockExamEntitlementKinds.FullMock && occupied.Contains(u.State))
            .GroupBy(u => u.LotId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var unsatFullMocks = liveLots.Sum(l => Math.Max(0, l.Quantity - (used.TryGetValue(l.Id, out var c) ? c : 0)));

        return new
        {
            unsatFullMocks,
            professions = professions.Select(p => new
            {
                profession = p,
                published = sets.Count(s => s.Status == MockExamSetStatuses.Published && !drift.Contains(s.Id) && s.ProfessionsCsv.Split(',').Contains(p)),
                drifted = sets.Count(s => drift.Contains(s.Id) && s.ProfessionsCsv.Split(',').Contains(p)),
                inPipeline = sets.Count(s => s.Status is MockExamSetStatuses.Draft or MockExamSetStatuses.Review or MockExamSetStatuses.Approved && s.ProfessionsCsv.Split(',').Contains(p)),
            }),
            sets = sets.Select(s => new
            {
                s.Id, s.Code, s.Version, s.Title, s.Status, professions = s.ProfessionsCsv, s.ListeningPaperId, s.ReadingPaperId,
                s.ScoringMappingVersion, s.CalibrationReference, s.CreatedBy, s.CreatedAt, s.ApprovedBy, s.ApprovedAt, s.PublishedAt, s.RetiredAt,
                contentChangedSinceApproval = drift.Contains(s.Id),
                validation = JsonSupport.Deserialize<JsonElement>(s.ValidationJson, default),
                manifest = JsonSupport.Deserialize<JsonElement>(s.ManifestJson, default),
            }),
        };
    }
}
