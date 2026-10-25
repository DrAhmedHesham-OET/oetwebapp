using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Assessment;
using OetLearner.Api.Services.Listening;
using OetLearner.Api.Services.Reading;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin-only governance API for the Listening/Reading v1.1 score tables,
/// marking policies, and author-approved rationale evidence. Candidate APIs
/// never use these projections because they contain answer-key material.
/// </summary>
public static class AssessmentGovernanceEndpoints
{
    public static IEndpointRouteBuilder MapAssessmentGovernanceEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/v1/admin/assessment-governance")
            .RequireAuthorization("AdminAssessmentGovernanceRead")
            .RequireRateLimiting("PerUser");

        admin.MapGet("/score-tables", async (
            string? assessment,
            string? scopeKey,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var query = db.AssessmentScoreConversionTables
                .AsNoTracking()
                .Include(x => x.Rows)
                .OrderByDescending(x => x.CreatedAt)
                .AsQueryable();
            if (!string.IsNullOrWhiteSpace(assessment))
                query = query.Where(x => x.Assessment == assessment.Trim().ToLowerInvariant());
            if (!string.IsNullOrWhiteSpace(scopeKey))
                query = query.Where(x => x.ScopeKey == scopeKey.Trim().ToLowerInvariant());

            var rows = await query.Take(100).ToListAsync(ct);
            return Results.Ok(rows.Select(ProjectTable));
        });

        admin.MapGet("/release-status", async (
            string? assessment,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var assessments = string.IsNullOrWhiteSpace(assessment)
                ? new[] { "listening", "reading" }
                : new[] { AssessmentScoreTableValidator.NormalizeAssessment(assessment) };
            if (assessments.Any(item => !AssessmentScoreTableValidator.IsSupportedAssessment(item)))
                return new ApiErrorResult(400, "assessment_unsupported", "Assessment must be listening or reading.");

            var now = DateTimeOffset.UtcNow;
            var status = new List<object>(assessments.Length);
            foreach (var currentAssessment in assessments)
            {
                var tableCandidates = await db.AssessmentScoreConversionTables
                    .AsNoTracking()
                    .Include(x => x.Rows)
                    .Where(x => x.Assessment == currentAssessment
                        && x.ScopeKey == "default"
                        && x.EffectiveFrom <= now
                        && (x.Status == AssessmentGovernanceStatus.Effective
                            || x.Status == AssessmentGovernanceStatus.Locked))
                    .OrderByDescending(x => x.EffectiveFrom)
                    .ThenByDescending(x => x.VersionKey)
                    .Take(2)
                    .ToListAsync(ct);
                var table = tableCandidates.FirstOrDefault();
                var tableHasAmbiguousEffectiveVersion = tableCandidates.Count > 1
                    && tableCandidates[0].EffectiveFrom == tableCandidates[1].EffectiveFrom;
                var tableValidation = tableHasAmbiguousEffectiveVersion
                    ? new AssessmentScoreTableValidationResult(false, "score_table_multiple_effective_versions")
                    : table is null
                    ? new AssessmentScoreTableValidationResult(false, "score_table_not_effective")
                    : AssessmentScoreTableValidator.Validate(
                        currentAssessment,
                        table.Rows.Select(row => new AssessmentScoreTableRowInput(
                            row.RawScore, row.ConvertedScore, row.Grade, row.Passed)).ToArray());

                var policyCandidates = await db.AssessmentMarkingPolicyVersions
                    .AsNoTracking()
                    .Where(x => x.Assessment == currentAssessment
                        && x.ScopeKey == "default"
                        && x.EffectiveFrom <= now
                        && (x.Status == AssessmentGovernanceStatus.Effective
                            || x.Status == AssessmentGovernanceStatus.Locked))
                    .OrderByDescending(x => x.EffectiveFrom)
                    .ThenByDescending(x => x.VersionKey)
                    .Take(2)
                    .ToListAsync(ct);
                var policy = policyCandidates.FirstOrDefault();
                var policyHasAmbiguousEffectiveVersion = policyCandidates.Count > 1
                    && policyCandidates[0].EffectiveFrom == policyCandidates[1].EffectiveFrom;
                AssessmentMarkingPolicyDocument? policyDocument = null;
                string? policyError = null;
                if (policyHasAmbiguousEffectiveVersion)
                {
                    policyError = "marking_policy_multiple_effective_versions";
                }
                else if (policy is null)
                {
                    policyError = "marking_policy_not_effective";
                }
                else
                {
                    try { policyDocument = AssessmentMarkingPolicyDocument.Parse(policy.PolicyJson); }
                    catch (InvalidOperationException ex) { policyError = ApiErrorResult.SafeMessage(ex, "assessment_marking_policy_invalid"); }
                }

                var rationaleCount = await db.AssessmentRationales
                    .AsNoTracking()
                    .CountAsync(x => x.Assessment == currentAssessment
                        && (x.Status == AssessmentGovernanceStatus.Effective
                            || x.Status == AssessmentGovernanceStatus.Locked), ct);
                var blockers = new List<string>();
                if (!tableValidation.IsValid)
                    blockers.Add(tableValidation.ErrorCode ?? "score_table_invalid");
                if (policyError is not null)
                    blockers.Add(policyError);
                if (rationaleCount == 0)
                    blockers.Add("rationale_evidence_library_not_effective");
                if (policyDocument is { TechnicalRequirementsGuidanceOnly: false })
                    blockers.Add("technical_requirements_must_remain_guidance_only");
                if (policyError is null && policyDocument?.ReleaseGate is not { IsApproved: true })
                    blockers.Add("assessment_release_gate_incomplete");

                status.Add(new
                {
                    assessment = currentAssessment,
                    scopeKey = "default",
                    ready = blockers.Count == 0,
                    blockers,
                    scoreTable = table is null ? null : new
                    {
                        table.Id,
                        table.VersionKey,
                        status = table.Status.ToString(),
                        table.EffectiveFrom,
                        rowCount = table.Rows.Count,
                    },
                    markingPolicy = policy is null ? null : new
                    {
                        policy.Id,
                        policy.VersionKey,
                        status = policy.Status.ToString(),
                        policy.EffectiveFrom,
                    },
                    rationaleEffectiveCount = rationaleCount,
                });
            }

            return Results.Ok(status);
        });

        admin.MapPost("/score-tables", async (
            HttpContext http,
            AssessmentScoreConversionTableRequest request,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var assessment = AssessmentScoreTableValidator.NormalizeAssessment(request.Assessment);
            var scopeKey = AssessmentScoreTableValidator.NormalizeScope(request.ScopeKey);
            var requestRows = request.Rows ?? Array.Empty<AssessmentScoreConversionTableRowRequest>();
            var validation = AssessmentScoreTableValidator.Validate(
                assessment,
                requestRows.Select(row => new AssessmentScoreTableRowInput(
                    row.RawScore,
                    row.ConvertedScore,
                    row.Grade,
                    row.Passed)).ToArray());
            if (!validation.IsValid)
                return ScoreTableInvalid(validation.ErrorCode);
            if (string.IsNullOrWhiteSpace(request.VersionKey))
                return new ApiErrorResult(400, "score_table_version_required", "A score table version key is required.");

            var exists = await db.AssessmentScoreConversionTables.AnyAsync(x =>
                x.Assessment == assessment
                && x.ScopeKey == scopeKey
                && x.VersionKey == request.VersionKey.Trim(), ct);
            if (exists)
                return new ApiErrorResult(409, "score_table_version_exists", "This score table version already exists.");

            var actorId = ActorId(http);
            var now = DateTimeOffset.UtcNow;
            var table = new AssessmentScoreConversionTable
            {
                Id = $"lr-score-{Guid.NewGuid():N}",
                Assessment = assessment,
                ScopeKey = scopeKey,
                VersionKey = request.VersionKey.Trim(),
                Status = AssessmentGovernanceStatus.Draft,
                EffectiveFrom = request.EffectiveFrom ?? now,
                CreatedByUserId = actorId,
                CreatedAt = now,
                UpdatedAt = now,
                Rows = requestRows.Select(row => new AssessmentScoreConversionRow
                {
                    Id = $"lr-score-row-{Guid.NewGuid():N}",
                    RawScore = row.RawScore,
                    ConvertedScore = row.ConvertedScore,
                    Grade = string.IsNullOrWhiteSpace(row.Grade) ? null : row.Grade.Trim(),
                    Passed = row.Passed,
                }).ToList(),
            };
            db.AssessmentScoreConversionTables.Add(table);
            AddAudit(db, http, "assessment.score_table.created", table.Id,
                $"assessment={assessment} scope={scopeKey} version={table.VersionKey}");
            await db.SaveChangesAsync(ct);
            return Results.Created($"/v1/admin/assessment-governance/score-tables/{table.Id}", ProjectTable(table));
        }).WithAdminWrite("AdminAssessmentGovernanceWrite");

        admin.MapPost("/score-tables/{id}/review", async (
            string id,
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var table = await db.AssessmentScoreConversionTables
                .Include(x => x.Rows)
                .SingleOrDefaultAsync(x => x.Id == id, ct);
            if (table is null) return Results.NotFound();
            if (table.Status != AssessmentGovernanceStatus.Draft)
                return new ApiErrorResult(409, "score_table_requires_draft_for_review", "Only a draft score table can be submitted for review.");

            table.Status = AssessmentGovernanceStatus.InReview;
            table.UpdatedAt = DateTimeOffset.UtcNow;
            AddAudit(db, http, "assessment.score_table.submitted_for_review", table.Id,
                $"assessment={table.Assessment} scope={table.ScopeKey} version={table.VersionKey}");
            await db.SaveChangesAsync(ct);
            return Results.Ok(ProjectTable(table));
        }).WithAdminWrite("AdminAssessmentGovernanceWrite");

        admin.MapPost("/score-tables/{id}/approve", async (
            string id,
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var table = await db.AssessmentScoreConversionTables
                .Include(x => x.Rows)
                .SingleOrDefaultAsync(x => x.Id == id, ct);
            if (table is null) return Results.NotFound();
            if (table.Status != AssessmentGovernanceStatus.InReview)
                return new ApiErrorResult(409, "score_table_requires_review_before_approval", "The score table must be in review before it can be approved.");

            var validation = AssessmentScoreTableValidator.Validate(
                table.Assessment,
                table.Rows.Select(row => new AssessmentScoreTableRowInput(
                    row.RawScore, row.ConvertedScore, row.Grade, row.Passed)).ToArray());
            if (!validation.IsValid)
                return ScoreTableInvalid(validation.ErrorCode);

            var now = DateTimeOffset.UtcNow;
            table.Status = AssessmentGovernanceStatus.Approved;
            table.ApprovedAt = now;
            table.ApprovedByUserId = ActorId(http);
            table.UpdatedAt = now;
            AddAudit(db, http, "assessment.score_table.approved", table.Id,
                $"assessment={table.Assessment} scope={table.ScopeKey} version={table.VersionKey}");
            await db.SaveChangesAsync(ct);
            return Results.Ok(ProjectTable(table));
        }).WithAdminWrite("AdminAssessmentGovernanceApprove");

        admin.MapPost("/score-tables/{id}/effective", async (
            string id,
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var table = await db.AssessmentScoreConversionTables
                .Include(x => x.Rows)
                .SingleOrDefaultAsync(x => x.Id == id, ct);
            if (table is null) return Results.NotFound();
            if (table.HasBeenUsed)
                return new ApiErrorResult(409, "score_table_used_version_is_immutable", "A score table version that has been used cannot be changed.");
            if (table.Status == AssessmentGovernanceStatus.Effective)
                return Results.Ok(ProjectTable(table));
            if (table.Status != AssessmentGovernanceStatus.Approved)
                return new ApiErrorResult(409, "score_table_requires_approval_before_effective", "The score table must be approved before it can become effective.");

            var validation = AssessmentScoreTableValidator.Validate(
                table.Assessment,
                table.Rows.Select(row => new AssessmentScoreTableRowInput(
                    row.RawScore, row.ConvertedScore, row.Grade, row.Passed)).ToArray());
            if (!validation.IsValid)
                return ScoreTableInvalid(validation.ErrorCode);

            var actorId = ActorId(http);
            var now = DateTimeOffset.UtcNow;
            var peers = await db.AssessmentScoreConversionTables
                .Where(x => x.Id != table.Id
                    && x.Assessment == table.Assessment
                    && x.ScopeKey == table.ScopeKey
                    && x.Status == AssessmentGovernanceStatus.Effective)
                .ToListAsync(ct);
            foreach (var peer in peers)
            {
                peer.Status = peer.HasBeenUsed
                    ? AssessmentGovernanceStatus.Locked
                    : AssessmentGovernanceStatus.Retired;
                peer.LockedAt ??= peer.HasBeenUsed ? now : null;
                peer.UpdatedAt = now;
            }

            table.Status = AssessmentGovernanceStatus.Effective;
            table.ApprovedAt = now;
            table.ApprovedByUserId = actorId;
            table.EffectiveFrom = table.EffectiveFrom == default ? now : table.EffectiveFrom;
            table.UpdatedAt = now;
            AddAudit(db, http, "assessment.score_table.effective", table.Id,
                $"assessment={table.Assessment} scope={table.ScopeKey} version={table.VersionKey}");
            await db.SaveChangesAsync(ct);
            return Results.Ok(ProjectTable(table));
        }).WithAdminWrite("AdminAssessmentGovernanceApprove");

        admin.MapGet("/marking-policies", async (
            string? assessment,
            string? scopeKey,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var query = db.AssessmentMarkingPolicyVersions.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(assessment))
                query = query.Where(x => x.Assessment == assessment.Trim().ToLowerInvariant());
            if (!string.IsNullOrWhiteSpace(scopeKey))
                query = query.Where(x => x.ScopeKey == scopeKey.Trim().ToLowerInvariant());
            var rows = await query.OrderByDescending(x => x.CreatedAt).Take(100).ToListAsync(ct);
            return Results.Ok(rows.Select(ProjectPolicy));
        });

        admin.MapPost("/marking-policies", async (
            HttpContext http,
            AssessmentMarkingPolicyRequest request,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var assessment = AssessmentScoreTableValidator.NormalizeAssessment(request.Assessment);
            if (!AssessmentScoreTableValidator.IsSupportedAssessment(assessment))
                return new ApiErrorResult(400, "assessment_unsupported", "Assessment must be listening or reading.");
            if (string.IsNullOrWhiteSpace(request.VersionKey))
                return new ApiErrorResult(400, "marking_policy_version_required", "A marking policy version key is required.");

            try { _ = AssessmentMarkingPolicyDocument.Parse(request.PolicyJson); }
            catch (InvalidOperationException ex) { return MarkingPolicyInvalid(ex); }

            var scopeKey = AssessmentScoreTableValidator.NormalizeScope(request.ScopeKey);
            var exists = await db.AssessmentMarkingPolicyVersions.AnyAsync(x =>
                x.Assessment == assessment
                && x.ScopeKey == scopeKey
                && x.VersionKey == request.VersionKey.Trim(), ct);
            if (exists) return new ApiErrorResult(409, "marking_policy_version_exists", "This marking policy version already exists.");

            var actorId = ActorId(http);
            var now = DateTimeOffset.UtcNow;
            var policy = new AssessmentMarkingPolicyVersion
            {
                Id = $"lr-policy-{Guid.NewGuid():N}",
                Assessment = assessment,
                ScopeKey = scopeKey,
                VersionKey = request.VersionKey.Trim(),
                PolicyJson = request.PolicyJson,
                EffectiveFrom = request.EffectiveFrom ?? now,
                Status = AssessmentGovernanceStatus.Draft,
                CreatedByUserId = actorId,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.AssessmentMarkingPolicyVersions.Add(policy);
            AddAudit(db, http, "assessment.marking_policy.created", policy.Id,
                $"assessment={assessment} scope={scopeKey} version={policy.VersionKey}");
            await db.SaveChangesAsync(ct);
            return Results.Created($"/v1/admin/assessment-governance/marking-policies/{policy.Id}", ProjectPolicy(policy));
        }).WithAdminWrite("AdminAssessmentGovernanceWrite");

        admin.MapPost("/marking-policies/{id}/review", async (
            string id,
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var policy = await db.AssessmentMarkingPolicyVersions
                .SingleOrDefaultAsync(x => x.Id == id, ct);
            if (policy is null) return Results.NotFound();
            if (policy.Status != AssessmentGovernanceStatus.Draft)
                return new ApiErrorResult(409, "marking_policy_requires_draft_for_review", "Only a draft marking policy can be submitted for review.");

            policy.Status = AssessmentGovernanceStatus.InReview;
            policy.UpdatedAt = DateTimeOffset.UtcNow;
            AddAudit(db, http, "assessment.marking_policy.submitted_for_review", policy.Id,
                $"assessment={policy.Assessment} scope={policy.ScopeKey} version={policy.VersionKey}");
            await db.SaveChangesAsync(ct);
            return Results.Ok(ProjectPolicy(policy));
        }).WithAdminWrite("AdminAssessmentGovernanceWrite");

        admin.MapPost("/marking-policies/{id}/approve", async (
            string id,
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var policy = await db.AssessmentMarkingPolicyVersions
                .SingleOrDefaultAsync(x => x.Id == id, ct);
            if (policy is null) return Results.NotFound();
            if (policy.Status != AssessmentGovernanceStatus.InReview)
                return new ApiErrorResult(409, "marking_policy_requires_review_before_approval", "The marking policy must be in review before it can be approved.");

            AssessmentMarkingPolicyDocument parsedPolicy;
            try { parsedPolicy = AssessmentMarkingPolicyDocument.Parse(policy.PolicyJson); }
            catch (InvalidOperationException ex) { return MarkingPolicyInvalid(ex); }
            if (parsedPolicy.ReleaseGate is not { IsApproved: true })
                return new ApiErrorResult(400, "assessment_release_gate_incomplete", "The marking policy release gate is not approved.");

            var now = DateTimeOffset.UtcNow;
            policy.Status = AssessmentGovernanceStatus.Approved;
            policy.ApprovedAt = now;
            policy.ApprovedByUserId = ActorId(http);
            policy.UpdatedAt = now;
            AddAudit(db, http, "assessment.marking_policy.approved", policy.Id,
                $"assessment={policy.Assessment} scope={policy.ScopeKey} version={policy.VersionKey}");
            await db.SaveChangesAsync(ct);
            return Results.Ok(ProjectPolicy(policy));
        }).WithAdminWrite("AdminAssessmentGovernanceApprove");

        admin.MapPost("/marking-policies/{id}/effective", async (
            string id,
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var policy = await db.AssessmentMarkingPolicyVersions.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (policy is null) return Results.NotFound();
            if (policy.HasBeenUsed)
                return new ApiErrorResult(409, "marking_policy_used_version_is_immutable", "A marking policy version that has been used cannot be changed.");
            if (policy.Status == AssessmentGovernanceStatus.Effective)
                return Results.Ok(ProjectPolicy(policy));
            if (policy.Status != AssessmentGovernanceStatus.Approved)
                return new ApiErrorResult(409, "marking_policy_requires_approval_before_effective", "The marking policy must be approved before it can become effective.");

            var actorId = ActorId(http);
            var now = DateTimeOffset.UtcNow;
            var peers = await db.AssessmentMarkingPolicyVersions
                .Where(x => x.Id != policy.Id
                    && x.Assessment == policy.Assessment
                    && x.ScopeKey == policy.ScopeKey
                    && x.Status == AssessmentGovernanceStatus.Effective)
                .ToListAsync(ct);
            foreach (var peer in peers)
            {
                peer.Status = peer.HasBeenUsed
                    ? AssessmentGovernanceStatus.Locked
                    : AssessmentGovernanceStatus.Retired;
                peer.UpdatedAt = now;
            }

            policy.Status = AssessmentGovernanceStatus.Effective;
            policy.ApprovedAt = now;
            policy.ApprovedByUserId = actorId;
            policy.EffectiveFrom = policy.EffectiveFrom == default ? now : policy.EffectiveFrom;
            policy.UpdatedAt = now;
            AddAudit(db, http, "assessment.marking_policy.effective", policy.Id,
                $"assessment={policy.Assessment} scope={policy.ScopeKey} version={policy.VersionKey}");
            await db.SaveChangesAsync(ct);
            return Results.Ok(ProjectPolicy(policy));
        }).WithAdminWrite("AdminAssessmentGovernanceApprove");

        admin.MapGet("/rationales", async (
            string? assessment,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var query = db.AssessmentRationales.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(assessment))
                query = query.Where(x => x.Assessment == assessment.Trim().ToLowerInvariant());
            var rows = await query.OrderByDescending(x => x.UpdatedAt).Take(200).ToListAsync(ct);
            return Results.Ok(rows.Select(x => new
            {
                x.Id,
                x.Assessment,
                x.QuestionRevisionId,
                x.SourceSentence,
                x.RationaleText,
                x.EvidenceCount,
                status = x.Status.ToString(),
                x.CreatedByUserId,
                x.ApprovedByUserId,
                x.CreatedAt,
                x.UpdatedAt,
            }));
        });

        admin.MapPost("/rationales", async (
            HttpContext http,
            AssessmentRationaleRequest request,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var assessment = AssessmentScoreTableValidator.NormalizeAssessment(request.Assessment);
            if (!AssessmentScoreTableValidator.IsSupportedAssessment(assessment))
                return new ApiErrorResult(400, "assessment_unsupported", "Assessment must be listening or reading.");
            if (string.IsNullOrWhiteSpace(request.QuestionRevisionId)
                || string.IsNullOrWhiteSpace(request.SourceSentence)
                || string.IsNullOrWhiteSpace(request.RationaleText)
                || request.EvidenceCount <= 0)
                return new ApiErrorResult(400, "rationale_requires_source_text_and_evidence", "Question revision, source sentence, rationale text and evidence count are required.");
            if (request.SourceSentence.Length > 4096 || request.RationaleText.Length > 4096)
                return new ApiErrorResult(400, "rationale_text_too_long", "Source sentence and rationale text must be 4096 characters or fewer.");

            var revisionId = request.QuestionRevisionId.Trim();
            if (await db.AssessmentRationales.AnyAsync(x =>
                x.Assessment == assessment && x.QuestionRevisionId == revisionId, ct))
                return new ApiErrorResult(409, "rationale_revision_exists", "A rationale already exists for this question revision.");

            var actorId = ActorId(http);
            var now = DateTimeOffset.UtcNow;
            var rationale = new AssessmentRationale
            {
                Id = $"lr-rationale-{Guid.NewGuid():N}",
                Assessment = assessment,
                QuestionRevisionId = revisionId,
                SourceSentence = request.SourceSentence.Trim(),
                RationaleText = request.RationaleText.Trim(),
                EvidenceCount = request.EvidenceCount,
                Status = AssessmentGovernanceStatus.Draft,
                CreatedByUserId = actorId,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.AssessmentRationales.Add(rationale);
            AddAudit(db, http, "assessment.rationale.created", rationale.Id,
                $"assessment={assessment}; questionRevisionId={revisionId}");
            await db.SaveChangesAsync(ct);
            return Results.Created($"/v1/admin/assessment-governance/rationales/{rationale.Id}",
                new { rationale.Id, rationale.Assessment, rationale.QuestionRevisionId, status = rationale.Status.ToString() });
        }).WithAdminWrite("AdminAssessmentGovernanceWrite");

        admin.MapPost("/rationales/{id}/review", async (
            string id,
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var rationale = await db.AssessmentRationales.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (rationale is null) return Results.NotFound();
            if (rationale.Status != AssessmentGovernanceStatus.Draft)
                return new ApiErrorResult(409, "rationale_requires_draft_for_review", "Only a draft rationale can be submitted for review.");

            rationale.Status = AssessmentGovernanceStatus.InReview;
            rationale.UpdatedAt = DateTimeOffset.UtcNow;
            AddAudit(db, http, "assessment.rationale.submitted_for_review", rationale.Id,
                $"assessment={rationale.Assessment}; questionRevisionId={rationale.QuestionRevisionId}");
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { rationale.Id, status = rationale.Status.ToString(), rationale.ApprovedByUserId });
        }).WithAdminWrite("AdminAssessmentGovernanceWrite");

        admin.MapPost("/rationales/{id}/approve", async (
            string id,
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var rationale = await db.AssessmentRationales.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (rationale is null) return Results.NotFound();
            if (rationale.Status != AssessmentGovernanceStatus.InReview)
                return new ApiErrorResult(409, "rationale_requires_review_before_approval", "The rationale must be in review before it can be approved.");
            if (rationale.EvidenceCount <= 0
                || string.IsNullOrWhiteSpace(rationale.SourceSentence)
                || string.IsNullOrWhiteSpace(rationale.RationaleText))
                return new ApiErrorResult(400, "rationale_incomplete", "The rationale needs a source sentence, rationale text and evidence.");

            rationale.Status = AssessmentGovernanceStatus.Approved;
            rationale.ApprovedByUserId = ActorId(http);
            rationale.UpdatedAt = DateTimeOffset.UtcNow;
            AddAudit(db, http, "assessment.rationale.approved", rationale.Id,
                $"assessment={rationale.Assessment}; questionRevisionId={rationale.QuestionRevisionId}");
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { rationale.Id, status = rationale.Status.ToString(), rationale.ApprovedByUserId });
        }).WithAdminWrite("AdminAssessmentGovernanceApprove");

        admin.MapPost("/rationales/{id}/effective", async (
            string id,
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var rationale = await db.AssessmentRationales.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (rationale is null) return Results.NotFound();
            if (rationale.Status == AssessmentGovernanceStatus.Effective)
                return Results.Ok(new { rationale.Id, status = rationale.Status.ToString(), rationale.ApprovedByUserId });
            if (rationale.Status != AssessmentGovernanceStatus.Approved)
                return new ApiErrorResult(409, "rationale_requires_approval_before_effective", "The rationale must be approved before it can become effective.");
            if (rationale.EvidenceCount <= 0
                || string.IsNullOrWhiteSpace(rationale.SourceSentence)
                || string.IsNullOrWhiteSpace(rationale.RationaleText))
                return new ApiErrorResult(400, "rationale_incomplete", "The rationale needs a source sentence, rationale text and evidence.");
            rationale.Status = AssessmentGovernanceStatus.Effective;
            rationale.ApprovedByUserId = ActorId(http);
            rationale.UpdatedAt = DateTimeOffset.UtcNow;
            AddAudit(db, http, "assessment.rationale.effective", rationale.Id,
                $"assessment={rationale.Assessment}; questionRevisionId={rationale.QuestionRevisionId}");
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { rationale.Id, status = rationale.Status.ToString(), rationale.ApprovedByUserId });
        }).WithAdminWrite("AdminAssessmentGovernanceApprove");

        admin.MapGet("/re-mark-jobs", async (
            string? assessment,
            AssessmentGovernanceStatus? status,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var query = db.AssessmentReMarkJobs.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(assessment))
                query = query.Where(x => x.Assessment == assessment.Trim().ToLowerInvariant());
            if (status is AssessmentGovernanceStatus requestedStatus)
                query = query.Where(x => x.Status == requestedStatus);
            var jobs = await query.OrderByDescending(x => x.CreatedAt).Take(200).ToListAsync(ct);
            return Results.Ok(jobs.Select(x => new
            {
                x.Id,
                x.Assessment,
                x.AttemptId,
                x.QuestionRevisionId,
                x.Reason,
                status = x.Status.ToString(),
                x.RequestedByUserId,
                x.ApprovedByUserId,
                x.CreatedAt,
                x.ApprovedAt,
                x.CompletedAt,
                affectedAttemptIds = x.AffectedAttemptIdsJson,
            }));
        });

        admin.MapPost("/re-mark-jobs", async (
            HttpContext http,
            AssessmentReMarkJobRequest request,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var assessment = AssessmentScoreTableValidator.NormalizeAssessment(request.Assessment);
            if (!AssessmentScoreTableValidator.IsSupportedAssessment(assessment))
                return new ApiErrorResult(400, "assessment_unsupported", "Assessment must be listening or reading.");
            if (string.IsNullOrWhiteSpace(request.AttemptId)
                || string.IsNullOrWhiteSpace(request.QuestionRevisionId)
                || string.IsNullOrWhiteSpace(request.Reason))
                return new ApiErrorResult(400, "remark_job_fields_required", "Attempt, question revision and reason are required.");
            if (!IsValidKeySnapshot(request.OriginalKeySnapshotJson)
                || !IsValidKeySnapshot(request.NewKeySnapshotJson))
                return new ApiErrorResult(400, "remark_key_snapshot_invalid_json", "Key snapshots must be valid JSON objects.");

            var attemptId = request.AttemptId.Trim();
            var paperId = assessment == "reading"
                ? await db.ReadingAttempts
                    .Where(x => x.Id == attemptId && x.Status == ReadingAttemptStatus.Submitted)
                    .Select(x => x.PaperId)
                    .SingleOrDefaultAsync(ct)
                : await db.ListeningAttempts
                    .Where(x => x.Id == attemptId && x.Status == ListeningAttemptStatus.Submitted)
                    .Select(x => x.PaperId)
                    .SingleOrDefaultAsync(ct);
            if (paperId is null)
                return new ApiErrorResult(404, "submitted_attempt_not_found", "Submitted attempt not found.");

            var questionRevisionId = request.QuestionRevisionId.Trim();
            var currentKey = assessment == "reading"
                ? await (
                    from question in db.ReadingQuestions
                    join part in db.ReadingParts on question.ReadingPartId equals part.Id
                    where question.Id == questionRevisionId && part.PaperId == paperId
                    select new CurrentKeySnapshot(question.CorrectAnswerJson, question.AcceptedSynonymsJson))
                    .SingleOrDefaultAsync(ct)
                : await db.ListeningQuestions
                    .Where(question => question.Id == questionRevisionId && question.PaperId == paperId)
                    .Select(question => new CurrentKeySnapshot(question.CorrectAnswerJson, question.AcceptedSynonymsJson))
                    .SingleOrDefaultAsync(ct);
            if (currentKey is null)
                return new ApiErrorResult(404, "remark_question_revision_not_found", "Question revision not found on this attempt's paper.");

            if (!TryCanonicalizeKeySnapshot(
                    request.OriginalKeySnapshotJson,
                    currentKey,
                    requireMatch: true,
                    out var originalKeySnapshot))
            {
                return new ApiErrorResult(409, "remark_original_key_snapshot_mismatch", "The original key snapshot does not match the current answer key.");
            }
            if (!TryCanonicalizeKeySnapshot(
                    request.NewKeySnapshotJson,
                    currentKey,
                    requireMatch: false,
                    out var newKeySnapshot))
            {
                return new ApiErrorResult(400, "remark_new_key_snapshot_invalid", "The new key snapshot is invalid.");
            }

            var active = await db.AssessmentReMarkJobs.AnyAsync(x =>
                x.Assessment == assessment
                && x.AttemptId == attemptId
                && x.QuestionRevisionId == questionRevisionId
                && x.Status != AssessmentGovernanceStatus.Completed
                && x.Status != AssessmentGovernanceStatus.Retired, ct);
            if (active) return new ApiErrorResult(409, "remark_job_already_open", "A re-mark job is already open for this attempt and question.");

            var actorId = ActorId(http);
            var job = new AssessmentReMarkJob
            {
                Id = $"lr-remark-{Guid.NewGuid():N}",
                Assessment = assessment,
                AttemptId = attemptId,
                QuestionRevisionId = questionRevisionId,
                Reason = request.Reason.Trim(),
                OriginalKeySnapshotJson = originalKeySnapshot,
                NewKeySnapshotJson = newKeySnapshot,
                RequestedByUserId = actorId,
                Status = AssessmentGovernanceStatus.InReview,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            db.AssessmentReMarkJobs.Add(job);
            AddAudit(db, http, "assessment.remark.requested", job.Id,
                $"assessment={assessment}; attemptId={attemptId}; questionRevisionId={job.QuestionRevisionId}");
            await db.SaveChangesAsync(ct);
            return Results.Created($"/v1/admin/assessment-governance/re-mark-jobs/{job.Id}",
                new { job.Id, status = job.Status.ToString() });
        }).WithAdminWrite("AdminAssessmentGovernanceWrite");

        admin.MapPost("/re-mark-jobs/{id}/approve", async (
            string id,
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var job = await db.AssessmentReMarkJobs.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (job is null) return Results.NotFound();
            if (job.Status == AssessmentGovernanceStatus.Completed)
                return Results.Ok(new { job.Id, status = job.Status.ToString() });
            if (job.Status != AssessmentGovernanceStatus.InReview)
                return new ApiErrorResult(409, "remark_job_not_in_review", "The re-mark job is not in review.");
            job.Status = AssessmentGovernanceStatus.Approved;
            job.ApprovedByUserId = ActorId(http);
            job.ApprovedAt = DateTimeOffset.UtcNow;
            AddAudit(db, http, "assessment.remark.approved", job.Id,
                $"assessment={job.Assessment}; attemptId={job.AttemptId}");
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { job.Id, status = job.Status.ToString(), job.ApprovedByUserId });
        }).WithAdminWrite("AdminAssessmentGovernanceApprove");

        admin.MapPost("/re-mark-jobs/{id}/execute", async (
            string id,
            HttpContext http,
            LearnerDbContext db,
            IReadingGradingService readingGrader,
            ListeningGradingService listeningGrader,
            CancellationToken ct) =>
        {
            var job = await db.AssessmentReMarkJobs.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (job is null) return Results.NotFound();
            if (job.Status == AssessmentGovernanceStatus.Completed)
                return Results.Ok(new { job.Id, status = job.Status.ToString(), affectedAttemptIds = job.AffectedAttemptIdsJson });
            if (job.Status != AssessmentGovernanceStatus.Approved)
                return new ApiErrorResult(409, "remark_job_not_approved", "The re-mark job must be approved before it can be executed.");

            object originalResult;
            object result;
            if (job.Assessment == "reading")
            {
                var original = await db.ReadingAttempts.AsNoTracking()
                    .Where(x => x.Id == job.AttemptId)
                    .Select(x => new
                    {
                        x.RawScore,
                        x.MaxRawScore,
                        x.ScaledScore,
                        x.ScoreConversionGrade,
                        x.ScoreConversionTableVersionKey,
                    })
                    .SingleAsync(ct);
                originalResult = original;
                var graded = await readingGrader.RegradeSubmittedAsync(
                        job.AttemptId,
                        job.QuestionRevisionId,
                        job.NewKeySnapshotJson,
                        ct)
                    ?? throw new InvalidOperationException("submitted_attempt_not_found");
                result = new { graded.RawScore, graded.MaxRawScore, graded.ScaledScore, graded.GradeLetter };
            }
            else
            {
                var original = await db.ListeningAttempts.AsNoTracking()
                    .Where(x => x.Id == job.AttemptId)
                    .Select(x => new
                    {
                        x.RawScore,
                        x.MaxRawScore,
                        x.ScaledScore,
                        x.ScoreConversionGrade,
                        x.ScoreConversionTableVersionKey,
                    })
                    .SingleAsync(ct);
                originalResult = original;
                var graded = await listeningGrader.RegradeWithKeyAsync(
                    job.AttemptId,
                    job.QuestionRevisionId,
                    job.NewKeySnapshotJson,
                    ct);
                result = new { graded.RawScore, graded.MaxRawScore, graded.ScaledScore, grade = graded.ScoreConversionGrade };
            }

            job.Status = AssessmentGovernanceStatus.Completed;
            job.CompletedAt = DateTimeOffset.UtcNow;
            job.AffectedAttemptIdsJson = JsonSerializer.Serialize(new
            {
                attemptId = job.AttemptId,
                original = originalResult,
                updated = result,
            });
            AddAudit(db, http, "assessment.remark.completed", job.Id,
                $"assessment={job.Assessment}; attemptId={job.AttemptId}; questionRevisionId={job.QuestionRevisionId}");
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { job.Id, status = job.Status.ToString(), affectedAttemptIds = job.AffectedAttemptIdsJson, result });
        }).WithAdminWrite("AdminAssessmentGovernanceExecute");

        // ── Exam versions (F-004, effective-dated) ───────────────────────────
        // Rows are entered only from approved evidence: the write path requires a
        // source URL and a verifier, and the resolver never guesses a date the
        // rows do not state.
        admin.MapGet("/exam-versions", async (
            string? examTypeCode,
            OetLearner.Api.Services.IExamVersionResolver resolver,
            CancellationToken ct)
            => Results.Ok(new { rows = await resolver.ListAsync(examTypeCode, ct) }));

        admin.MapPut("/exam-versions", async (
            ExamVersionRequest request,
            OetLearner.Api.Services.IExamVersionResolver resolver,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.SourceUrl))
                return new ApiErrorResult(400, "exam_version_source_required",
                    "A source URL is required — an effective date nobody can check is a guessed official fact.");
            if (string.IsNullOrWhiteSpace(request.VerifiedByUserId))
                return new ApiErrorResult(400, "exam_version_verifier_required",
                    "A verifier is required — name who checked the source.");

            var version = new ExamVersion
            {
                ExamFamilyCode = string.IsNullOrWhiteSpace(request.ExamFamilyCode) ? "oet" : request.ExamFamilyCode.Trim().ToLowerInvariant(),
                ExamTypeCode = request.ExamTypeCode.Trim().ToLowerInvariant(),
                VersionCode = request.VersionCode.Trim(),
                EffectiveFrom = request.EffectiveFrom,
                EffectiveTo = request.EffectiveTo,
                SourceUrl = request.SourceUrl.Trim(),
                VerifiedByUserId = request.VerifiedByUserId.Trim(),
                VerifiedAt = request.VerifiedAt ?? DateTimeOffset.UtcNow,
                Notes = request.Notes,
            };
            try
            {
                var saved = await resolver.UpsertAsync(version, ActorId(http), ct);
                AddAudit(db, http, "assessment.exam_version.upserted", $"{saved.ExamTypeCode}/{saved.VersionCode}",
                    $"effectiveFrom={saved.EffectiveFrom:yyyy-MM-dd}; effectiveTo={saved.EffectiveTo?.ToString("yyyy-MM-dd") ?? "open"}; verifier={saved.VerifiedByUserId}; source={saved.SourceUrl}");
                await db.SaveChangesAsync(ct);
                return Results.Ok(saved);
            }
            catch (OetLearner.Api.Services.ApiException ex)
            {
                return new ApiErrorResult(ex.StatusCode, ex.ErrorCode, ex.Message);
            }
        }).WithAdminWrite("AdminAssessmentGovernanceWrite");

        admin.MapDelete("/exam-versions/{id:guid}", async (
            Guid id,
            OetLearner.Api.Services.IExamVersionResolver resolver,
            LearnerDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            var deleted = await resolver.DeleteAsync(id, ct);
            if (deleted) AddAudit(db, http, "assessment.exam_version.deleted", id.ToString(), "");
            if (deleted) await db.SaveChangesAsync(ct);
            return deleted ? Results.NoContent() : Results.NotFound();
        }).WithAdminWrite("AdminAssessmentGovernanceWrite");

        return app;
    }

    private static bool IsValidKeySnapshot(string? value)
    {
        return TryReadKeySnapshot(value, out _);
    }

    private sealed record CurrentKeySnapshot(string CorrectAnswerJson, string? AcceptedSynonymsJson);

    private sealed record KeySnapshotProjection(
        bool HasCorrectAnswer,
        string? CorrectAnswerJson,
        bool HasAcceptedVariants,
        string? AcceptedSynonymsJson);

    private static bool TryCanonicalizeKeySnapshot(
        string? value,
        CurrentKeySnapshot current,
        bool requireMatch,
        out string canonical)
    {
        canonical = string.Empty;
        if (!TryReadKeySnapshot(value, out var projection)
            || !TryNormalizeJsonText(
                projection.HasCorrectAnswer ? projection.CorrectAnswerJson : current.CorrectAnswerJson,
                rejectNull: true,
                out var correctAnswerJson))
        {
            return false;
        }

        var acceptedVariantsJson = projection.HasAcceptedVariants
            ? projection.AcceptedSynonymsJson
            : current.AcceptedSynonymsJson;
        if (acceptedVariantsJson is not null)
        {
            if (!TryNormalizeStringArrayJson(acceptedVariantsJson, out var normalizedAcceptedVariantsJson))
                return false;
            acceptedVariantsJson = normalizedAcceptedVariantsJson;
        }

        canonical = JsonSerializer.Serialize(new
        {
            correctAnswerJson,
            acceptedSynonymsJson = acceptedVariantsJson,
        });

        if (!requireMatch) return true;

        if (!TryNormalizeJsonText(current.CorrectAnswerJson, rejectNull: true, out var currentAnswerJson))
            return false;
        string? currentAcceptedVariantsJson = null;
        if (current.AcceptedSynonymsJson is not null
            && !TryNormalizeStringArrayJson(current.AcceptedSynonymsJson, out currentAcceptedVariantsJson))
        {
            return false;
        }

        return string.Equals(correctAnswerJson, currentAnswerJson, StringComparison.Ordinal)
            && string.Equals(acceptedVariantsJson, currentAcceptedVariantsJson, StringComparison.Ordinal);
    }

    private static bool TryReadKeySnapshot(string? value, out KeySnapshotProjection projection)
    {
        projection = default;
        if (string.IsNullOrWhiteSpace(value)) return false;
        try
        {
            using var document = JsonDocument.Parse(value);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;

            var hasCorrectJson = root.TryGetProperty("correctAnswerJson", out var correctJson);
            var hasCorrect = root.TryGetProperty("correctAnswer", out var correct);
            if (hasCorrectJson && hasCorrect) return false;

            var hasAcceptedJson = root.TryGetProperty("acceptedSynonymsJson", out var acceptedJson);
            var hasAccepted = root.TryGetProperty("acceptedVariants", out var accepted);
            if (hasAcceptedJson && hasAccepted) return false;
            if (!hasCorrectJson && !hasCorrect && !hasAcceptedJson && !hasAccepted) return false;

            string? correctAnswerJson = null;
            if (hasCorrectJson)
            {
                if (correctJson.ValueKind == JsonValueKind.Null) return false;
                correctAnswerJson = correctJson.ValueKind == JsonValueKind.String
                    ? correctJson.GetString()
                    : correctJson.GetRawText();
            }
            else if (hasCorrect)
            {
                if (correct.ValueKind == JsonValueKind.Null) return false;
                correctAnswerJson = correct.GetRawText();
            }

            string? acceptedVariantsJson = null;
            if (hasAcceptedJson)
            {
                acceptedVariantsJson = acceptedJson.ValueKind == JsonValueKind.Null
                    ? null
                    : acceptedJson.ValueKind == JsonValueKind.String
                        ? acceptedJson.GetString()
                        : acceptedJson.GetRawText();
            }
            else if (hasAccepted)
            {
                acceptedVariantsJson = accepted.ValueKind == JsonValueKind.Null
                    ? null
                    : accepted.GetRawText();
            }

            projection = new KeySnapshotProjection(
                HasCorrectAnswer: hasCorrectJson || hasCorrect,
                CorrectAnswerJson: correctAnswerJson,
                HasAcceptedVariants: hasAcceptedJson || hasAccepted,
                AcceptedSynonymsJson: acceptedVariantsJson);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryNormalizeJsonText(
        string? value,
        bool rejectNull,
        out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;
        try
        {
            using var document = JsonDocument.Parse(value);
            if (rejectNull && document.RootElement.ValueKind == JsonValueKind.Null) return false;
            normalized = JsonSerializer.Serialize(document.RootElement);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryNormalizeStringArrayJson(
        string value,
        out string normalized)
    {
        normalized = string.Empty;
        if (!TryNormalizeJsonText(value, rejectNull: true, out normalized)) return false;
        try
        {
            using var document = JsonDocument.Parse(normalized);
            if (document.RootElement.ValueKind != JsonValueKind.Array
                || document.RootElement.EnumerateArray().Any(item =>
                    item.ValueKind != JsonValueKind.String
                    || string.IsNullOrWhiteSpace(item.GetString())))
            {
                normalized = string.Empty;
                return false;
            }

            return true;
        }
        catch (JsonException)
        {
            normalized = string.Empty;
            return false;
        }
    }
    private static ApiErrorResult ScoreTableInvalid(string? code) => new(400, code ?? "score_table_invalid", code switch
    {
        "assessment_unsupported" => "Assessment must be listening or reading.",
        "score_table_requires_43_rows" => "The score table must have exactly 43 rows (raw scores 0 to 42).",
        "score_table_duplicate_raw_score" => "The score table contains a duplicate raw score.",
        "score_table_raw_scores_must_cover_0_to_42" => "The score table raw scores must cover 0 to 42.",
        "score_table_converted_score_out_of_range" => "Converted scores must be between 0 and 500.",
        "score_table_requires_grade_and_pass_decision" => "Every score table row needs a grade and a pass decision.",
        _ => "The score table is invalid.",
    });

    // AssessmentMarkingPolicyDocument.Parse throws its error code as the message.
    private static ApiErrorResult MarkingPolicyInvalid(InvalidOperationException ex)
    {
        var code = ApiErrorResult.SafeMessage(ex, "assessment_marking_policy_invalid");
        return new(400, code, code == "assessment_marking_policy_invalid_json"
            ? "The marking policy is not valid JSON."
            : "The marking policy is incomplete or invalid.") { Exception = ex };
    }

    private static string ActorId(HttpContext http) =>
        http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";

    private static void AddAudit(LearnerDbContext db, HttpContext http, string action, string resourceId, string details)
    {
        var actorId = ActorId(http);
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"audit-{Guid.NewGuid():N}",
            OccurredAt = DateTimeOffset.UtcNow,
            ActorId = actorId,
            ActorName = http.User.Identity?.Name ?? actorId,
            Action = action,
            ResourceType = "AssessmentGovernance",
            ResourceId = resourceId,
            Details = details,
        });
    }

    private static object ProjectTable(AssessmentScoreConversionTable table) => new
    {
        table.Id,
        table.Assessment,
        table.ScopeKey,
        table.VersionKey,
        status = table.Status.ToString(),
        table.EffectiveFrom,
        table.ApprovedAt,
        table.ApprovedByUserId,
        table.LockedAt,
        table.HasBeenUsed,
        rows = table.Rows.OrderBy(x => x.RawScore).Select(row => new
        {
            row.RawScore,
            row.ConvertedScore,
            row.Grade,
            row.Passed,
        }),
    };

    private static object ProjectPolicy(AssessmentMarkingPolicyVersion policy) => new
    {
        policy.Id,
        policy.Assessment,
        policy.ScopeKey,
        policy.VersionKey,
        policy.PolicyJson,
        status = policy.Status.ToString(),
        policy.EffectiveFrom,
        policy.ApprovedAt,
        policy.ApprovedByUserId,
        policy.HasBeenUsed,
    };
}

public sealed record AssessmentScoreConversionTableRequest(
    string Assessment,
    string? ScopeKey,
    string VersionKey,
    DateTimeOffset? EffectiveFrom,
    IReadOnlyList<AssessmentScoreConversionTableRowRequest> Rows);

public sealed record AssessmentScoreConversionTableRowRequest(
    int RawScore,
    int ConvertedScore,
    string? Grade,
    bool? Passed);

public sealed record AssessmentMarkingPolicyRequest(
    string Assessment,
    string? ScopeKey,
    string VersionKey,
    string PolicyJson,
    DateTimeOffset? EffectiveFrom);

public sealed record AssessmentRationaleRequest(
    string Assessment,
    string QuestionRevisionId,
    string SourceSentence,
    string RationaleText,
    int EvidenceCount);

public sealed record AssessmentReMarkJobRequest(
    string Assessment,
    string AttemptId,
    string QuestionRevisionId,
    string Reason,
    string OriginalKeySnapshotJson,
    string NewKeySnapshotJson);

/// <summary>F-004 — an approved, effective-dated exam version. The source URL and
/// verifier are required on write: official effective dates are never guessed.</summary>
public sealed record ExamVersionRequest(
    string ExamTypeCode,
    string VersionCode,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string SourceUrl,
    string VerifiedByUserId,
    DateTimeOffset? VerifiedAt = null,
    string? ExamFamilyCode = null,
    string? Notes = null);
