using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Owner-governed v1.1 authoring and release controls. Candidate APIs do not
/// use these routes; every write requires the existing granular admin policy.
/// </summary>
public static class WritingAssessmentGovernanceEndpoints
{
    public static IEndpointRouteBuilder MapWritingAssessmentGovernanceEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/v1/admin/writing/assessment-v11")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");

        admin.MapGet("/packs", async (
            string? profession,
            string? letterType,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var query = db.WritingAssessmentPackVersions.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(profession))
                query = query.Where(x => x.Profession == Normalize(profession));
            if (!string.IsNullOrWhiteSpace(letterType))
                query = query.Where(x => x.LetterType == NormalizeLetterType(letterType));

            var packs = await query.OrderByDescending(x => x.CreatedAt).Take(200).ToListAsync(ct);
            return Results.Ok(packs.Select(ProjectPack));
        }).WithAdminRead("AdminContentRead");

        admin.MapPost("/packs", async (
            HttpContext http,
            WritingAssessmentPackRequest request,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var profession = Normalize(request.Profession);
            var letterType = NormalizeLetterType(request.LetterType);
            var versionKey = request.VersionKey?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(profession)
                || string.IsNullOrWhiteSpace(letterType)
                || string.IsNullOrWhiteSpace(versionKey))
                return new ApiErrorResult(400, "pack_identity_required", "Profession, letter type and version key are required.");
            if (!IsJsonObject(request.RulesJson))
                return new ApiErrorResult(400, "pack_rules_invalid_json", "Pack rules must be a JSON object.");
            if (await db.WritingAssessmentPackVersions.AnyAsync(x =>
                    x.Profession == profession
                    && x.LetterType == letterType
                    && x.VersionKey == versionKey, ct))
                return new ApiErrorResult(409, "pack_version_exists", "This pack version already exists.");

            var now = DateTimeOffset.UtcNow;
            var pack = new WritingAssessmentPackVersion
            {
                Id = Guid.NewGuid(),
                Profession = profession,
                LetterType = letterType,
                VersionKey = versionKey,
                Status = WritingAssessmentReleaseStatus.Draft,
                CandidateFacing = false,
                RulesJson = request.RulesJson,
                ApprovalEvidenceJson = request.ApprovalEvidenceJson,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.WritingAssessmentPackVersions.Add(pack);
            AddAudit(db, http, "writing.assessment_v11.pack.created", pack.Id.ToString(),
                $"profession={profession}; letterType={letterType}; version={versionKey}");
            await db.SaveChangesAsync(ct);
            return Results.Created($"/v1/admin/writing/assessment-v11/packs/{pack.Id}", ProjectPack(pack));
        }).WithAdminWrite("AdminContentWrite");

        admin.MapPost("/packs/{id:guid}/approve", async (
            Guid id,
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var pack = await db.WritingAssessmentPackVersions.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (pack is null) return Results.NotFound();
            if (!IsJsonObject(pack.RulesJson))
                return new ApiErrorResult(400, "pack_rules_invalid_json", "Pack rules must be a JSON object.");
            if (string.IsNullOrWhiteSpace(pack.ApprovalEvidenceJson)
                || !IsJsonObject(pack.ApprovalEvidenceJson))
                return new ApiErrorResult(400, "pack_owner_approval_evidence_required", "Owner approval evidence (a JSON object) is required before the pack can be approved.");
            if (pack.Status == WritingAssessmentReleaseStatus.Approved && pack.CandidateFacing)
                return Results.Ok(ProjectPack(pack));

            var now = DateTimeOffset.UtcNow;
            pack.Status = WritingAssessmentReleaseStatus.Approved;
            pack.CandidateFacing = true;
            pack.ApprovedByUserId = ActorId(http);
            pack.ApprovedAt = now;
            pack.UpdatedAt = now;
            AddAudit(db, http, "writing.assessment_v11.pack.approved", pack.Id.ToString(),
                $"profession={pack.Profession}; letterType={pack.LetterType}; version={pack.VersionKey}");
            await db.SaveChangesAsync(ct);
            return Results.Ok(ProjectPack(pack));
        }).WithAdminWrite("AdminContentPublish");

        admin.MapGet("/release-gates", async (
            string? modelVersion,
            string? calibrationSetVersion,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var query = db.WritingAssessmentReleaseGates.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(modelVersion))
                query = query.Where(x => x.ModelVersion == modelVersion.Trim());
            if (!string.IsNullOrWhiteSpace(calibrationSetVersion))
                query = query.Where(x => x.CalibrationSetVersion == calibrationSetVersion.Trim());
            var gates = await query.OrderByDescending(x => x.CreatedAt).Take(200).ToListAsync(ct);
            return Results.Ok(gates.Select(ProjectGate));
        }).WithAdminRead("AdminContentRead");

        admin.MapPost("/release-gates", async (
            HttpContext http,
            WritingAssessmentReleaseGateRequest request,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var modelVersion = request.ModelVersion?.Trim() ?? string.Empty;
            var calibrationSetVersion = request.CalibrationSetVersion?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(modelVersion) || string.IsNullOrWhiteSpace(calibrationSetVersion))
                return new ApiErrorResult(400, "release_gate_identity_required", "Model version and calibration set version are required.");
            if (request.OwnerApprovedTolerance is <= 0
                || request.MeanAbsoluteError is < 0
                || request.ContentConcisenessCorrelation is < -1 or > 1
                || request.LanguageCorrelation is < -1 or > 1
                || request.InventedClaimRate is < 0 or > 1
                || request.QualifiedReviewerCount < 0
                || request.HumanRatingsPerBenchmark < 0)
                return new ApiErrorResult(400, "release_gate_metrics_invalid", "One or more release gate metrics are out of range.");
            if (await db.WritingAssessmentReleaseGates.AnyAsync(x =>
                    x.ModelVersion == modelVersion && x.CalibrationSetVersion == calibrationSetVersion, ct))
                return new ApiErrorResult(409, "release_gate_version_exists", "A release gate for this model and calibration set already exists.");

            var now = DateTimeOffset.UtcNow;
            var gate = new WritingAssessmentReleaseGate
            {
                Id = Guid.NewGuid(),
                ModelVersion = modelVersion,
                CalibrationSetVersion = calibrationSetVersion,
                Status = WritingAssessmentReleaseStatus.Blocked,
                CandidateNumericScoreEnabled = false,
                MeanAbsoluteError = request.MeanAbsoluteError,
                ContentConcisenessCorrelation = request.ContentConcisenessCorrelation,
                LanguageCorrelation = request.LanguageCorrelation,
                InventedClaimRate = request.InventedClaimRate,
                OwnerApprovedTolerance = request.OwnerApprovedTolerance,
                QualifiedReviewerCount = request.QualifiedReviewerCount,
                HumanRatingsPerBenchmark = request.HumanRatingsPerBenchmark,
                ApprovalEvidenceJson = request.ApprovalEvidenceJson,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.WritingAssessmentReleaseGates.Add(gate);
            AddAudit(db, http, "writing.assessment_v11.release_gate.created", gate.Id.ToString(),
                $"model={modelVersion}; calibration={calibrationSetVersion}; status=blocked");
            await db.SaveChangesAsync(ct);
            return Results.Created($"/v1/admin/writing/assessment-v11/release-gates/{gate.Id}", ProjectGate(gate));
        }).WithAdminWrite("AdminContentWrite");

        admin.MapPost("/release-gates/{id:guid}/approve", async (
            Guid id,
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var gate = await db.WritingAssessmentReleaseGates.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (gate is null) return Results.NotFound();
            if (string.IsNullOrWhiteSpace(gate.ApprovalEvidenceJson)
                || !IsJsonObject(gate.ApprovalEvidenceJson))
                return new ApiErrorResult(400, "release_gate_owner_approval_evidence_required", "Owner approval evidence (a JSON object) is required before the release gate can be approved.");
            if (!WritingCalibrationReleaseService.IsCandidateReleaseAllowed(gate))
                return new ApiErrorResult(409, "release_gate_calibration_requirements_not_met", "The calibration requirements for candidate release are not met.");

            gate.Status = WritingAssessmentReleaseStatus.Approved;
            gate.CandidateNumericScoreEnabled = true;
            gate.ApprovedByUserId = ActorId(http);
            gate.ApprovedAt = DateTimeOffset.UtcNow;
            gate.UpdatedAt = gate.ApprovedAt.Value;
            AddAudit(db, http, "writing.assessment_v11.release_gate.approved", gate.Id.ToString(),
                $"model={gate.ModelVersion}; calibration={gate.CalibrationSetVersion}; candidate=true");
            await db.SaveChangesAsync(ct);
            return Results.Ok(ProjectGate(gate));
        }).WithAdminWrite("AdminContentPublish");

        admin.MapGet("/reports/{submissionId:guid}", async (
            Guid submissionId,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var report = await db.WritingAssessmentReportsV11.AsNoTracking()
                .Include(x => x.Facts)
                .Include(x => x.Errors)
                .Include(x => x.Criteria)
                .SingleOrDefaultAsync(x => x.SubmissionId == submissionId, ct);
            if (report is null) return Results.NotFound();
            var modelAnswer = await db.WritingAssessmentModelAnswers.AsNoTracking()
                .SingleOrDefaultAsync(x => x.ReportId == report.Id, ct);
            // Package 32 / OET Mastery priority lane (owner directive 13 Oct 2026): the lane the pipeline recorded for
            // this submission's MOST RECENT grading run (one audit row per run), so an admin can see normal vs priority
            // per submission. Null when the row predates the lane or was never graded by a recorded run.
            var laneResourceId = submissionId.ToString();
            var laneRow = await db.AuditEvents.AsNoTracking()
                .Where(a => a.ResourceType == "WritingSubmission"
                            && a.ResourceId == laneResourceId
                            && a.ActorId == WritingGradePriority.AuditActorId)
                .OrderByDescending(a => a.OccurredAt)
                .Select(a => new { a.Action, a.OccurredAt, a.Details })
                .FirstOrDefaultAsync(ct);
            return Results.Ok(new
            {
                report.Id,
                report.SubmissionId,
                queueLane = laneRow is null
                    ? null
                    : new
                    {
                        lane = laneRow.Action == WritingGradePriority.AuditActionPriority
                            ? WritingGradePriority.PriorityLane
                            : WritingGradePriority.NormalLane,
                        at = laneRow.OccurredAt,
                        detailsJson = laneRow.Details,
                    },
                status = report.Status.ToString(),
                report.Profession,
                report.LetterType,
                report.RulePackVersion,
                report.ModelVersion,
                report.CalibrationSetVersion,
                report.OriginalLetterHash,
                report.OriginalLetterSnapshot,
                report.TaskSnapshot,
                report.CaseNotesSnapshot,
                report.ClassificationJson,
                report.FeatureRecordJson,
                report.TopPrioritiesJson,
                report.StrengthsJson,
                report.StudyPlanJson,
                report.PurposeScore,
                report.ContentScore,
                report.ConcisenessClarityScore,
                report.GenreStyleScore,
                report.OrganisationLayoutScore,
                report.LanguageScore,
                report.EstimatedPracticeScore,
                report.ScoreRange,
                report.ConfidenceLabel,
                report.ConfidenceRange,
                report.CandidateNumericScoreEnabled,
                report.CandidateReportVisible,
                facts = report.Facts,
                errors = report.Errors,
                criteria = report.Criteria,
                modelAnswer,
            });
        }).WithAdminRead("AdminContentRead");

        return app;
    }

    private static string ActorId(HttpContext http) =>
        http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";

    private static string Normalize(string? value) =>
        (value ?? string.Empty).Trim().ToLowerInvariant().Replace('-', '_').Replace(' ', '_');

    // Pack identity uses the same canonical vocabulary as grading preflight
    // (WritingLetterTypeTaxonomy.ToPackLetterType) so packs created with LT-*
    // codes match the tasks that reference them, and vice versa.
    private static string NormalizeLetterType(string? value) =>
        WritingLetterTypeTaxonomy.ToPackLetterType(value);

    private static bool IsJsonObject(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        try
        {
            using var document = JsonDocument.Parse(value);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static void AddAudit(LearnerDbContext db, HttpContext http, string action, string resourceId, string details)
        => db.AuditEvents.Add(new AuditEvent
        {
            Id = $"audit-{Guid.NewGuid():N}",
            OccurredAt = DateTimeOffset.UtcNow,
            ActorId = ActorId(http),
            ActorName = http.User.Identity?.Name ?? ActorId(http),
            Action = action,
            ResourceType = "WritingAssessmentV11",
            ResourceId = resourceId,
            Details = details,
        });

    private static object ProjectPack(WritingAssessmentPackVersion pack) => new
    {
        pack.Id,
        pack.Profession,
        pack.LetterType,
        pack.VersionKey,
        status = pack.Status.ToString(),
        pack.CandidateFacing,
        pack.RulesJson,
        pack.ApprovalEvidenceJson,
        pack.ApprovedByUserId,
        pack.ApprovedAt,
        pack.CreatedAt,
        pack.UpdatedAt,
    };

    private static object ProjectGate(WritingAssessmentReleaseGate gate) => new
    {
        gate.Id,
        gate.ModelVersion,
        gate.CalibrationSetVersion,
        status = gate.Status.ToString(),
        gate.CandidateNumericScoreEnabled,
        gate.MeanAbsoluteError,
        gate.ContentConcisenessCorrelation,
        gate.LanguageCorrelation,
        gate.InventedClaimRate,
        gate.OwnerApprovedTolerance,
        gate.QualifiedReviewerCount,
        gate.HumanRatingsPerBenchmark,
        gate.ApprovalEvidenceJson,
        gate.ApprovedByUserId,
        gate.ApprovedAt,
        gate.CreatedAt,
        gate.UpdatedAt,
    };
}

public sealed record WritingAssessmentPackRequest(
    string Profession,
    string LetterType,
    string VersionKey,
    string RulesJson,
    string? ApprovalEvidenceJson);

public sealed record WritingAssessmentReleaseGateRequest(
    string ModelVersion,
    string CalibrationSetVersion,
    decimal? MeanAbsoluteError,
    decimal? ContentConcisenessCorrelation,
    decimal? LanguageCorrelation,
    decimal? InventedClaimRate,
    decimal? OwnerApprovedTolerance,
    int QualifiedReviewerCount,
    int HumanRatingsPerBenchmark,
    string? ApprovalEvidenceJson);
