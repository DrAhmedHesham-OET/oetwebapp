using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Playground;

/// <summary>The stored body of a candidate-data approval (an <c>AiccDocument</c> of kind <c>playground_data_approval</c>). It holds the input's fingerprint and the
/// kinds of data the scan found, never the input text.</summary>
public sealed class AiccPgApprovalBody
{
    public string InputSha256 { get; set; } = "";
    public List<string> Kinds { get; set; } = new();
    public string Description { get; set; } = "";
    public string ConsentBasis { get; set; } = "";
    public string RequestedBy { get; set; } = "";
    public string RequestedByName { get; set; } = "";
    public DateTimeOffset RequestedAt { get; set; }
    public string? DecidedBy { get; set; }
    public string? DecidedByName { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionReason { get; set; }
    public bool SelfApproved { get; set; }
    public DateTimeOffset? ValidUntil { get; set; }
}

public sealed record AiccPgApprovalView(
    string Id, string Status, string InputSha256, IReadOnlyList<string> Kinds, string Description, string ConsentBasis, string RequestedByName,
    DateTimeOffset RequestedAt, string? DecidedByName, DateTimeOffset? DecidedAt, string? DecisionReason, bool SelfApproved, DateTimeOffset? ValidUntil, bool Expired);

/// <summary>Asks for approval to use anonymised candidate material in the Playground. The request carries the same task, constraints and source material that will be run;
/// the server fingerprints them and stores only the fingerprint, so the approval can never be reused for a different input.</summary>
public sealed record AiccPgApprovalRequest(string Prompt, string? KnowledgeText, string? Constraints, bool DeclaredCandidateMaterial, string Description, string ConsentBasis);

/// <summary>Super Admin approval of candidate data in the Playground (AT-X1, spec section 12). Candidate scripts, recordings and personal information may be used only when
/// anonymised AND approved here; an approval is bound to one input fingerprint and expires.</summary>
public interface IAiccPgDataApprovalService
{
    Task<AiccPgApprovalView?> FindApprovedAsync(string inputSha256, CancellationToken ct);
    Task<AiccPgApprovalView> RequestAsync(AiccPgApprovalRequest request, AiccActor actor, CancellationToken ct);
    Task<AiccPgApprovalView> DecideAsync(string id, string decision, string reason, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccPgApprovalView>> ListAsync(string? status, int take, CancellationToken ct);
}

public sealed class AiccPgDataApprovalService(LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit) : IAiccPgDataApprovalService
{
    public async Task<AiccPgApprovalView?> FindApprovedAsync(string inputSha256, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var rows = await db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == AiccPgDocKinds.DataApproval && d.RefId == inputSha256 && d.Status == AiccPgApprovalStatuses.Approved)
            .OrderByDescending(d => d.UpdatedAt)
            .Take(5)
            .ToListAsync(ct);
        foreach (var row in rows)
        {
            var view = ToView(row, now);
            if (!view.Expired) return view;
        }

        return null;
    }

    public async Task<AiccPgApprovalView> RequestAsync(AiccPgApprovalRequest request, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Requesting approval to use candidate data needs the Content Editor role.");
        var problems = new List<ApiFieldError>();
        if (string.IsNullOrWhiteSpace(request.Prompt)) problems.Add(new ApiFieldError("prompt", "required", "Enter the same task that you want to run."));
        var description = (request.Description ?? "").Trim();
        var basis = (request.ConsentBasis ?? "").Trim();
        if (description.Length < 10 || description.Length > 2000)
            problems.Add(new ApiFieldError("description", "invalid", "Describe what the material is and how it was anonymised (10 to 2000 characters)."));
        if (basis.Length < 10 || basis.Length > 2000)
            problems.Add(new ApiFieldError("consentBasis", "invalid", "State the consent or lawful basis for using it (10 to 2000 characters)."));
        if (problems.Count > 0) throw ApiException.Validation("aicc_pg_approval_invalid", "The approval request is not valid.", problems);

        var hash = AiccPgText.InputHash(request.Prompt, request.KnowledgeText, request.Constraints);
        var scan = AiccPgPrivacyGate.ScanAll([request.Prompt, request.KnowledgeText, request.Constraints]);
        // Payment-card-like and national-ID-like numbers can never be used in the Playground, so there is nothing for a Super Admin to approve.
        if (scan.HasForbidden)
            throw ApiException.Conflict("aicc_pg_privacy_never_allowed",
                "The input contains a payment-card-like or national-ID-like number. These are never allowed in the Playground and cannot be approved. Remove them first.");
        var kinds = scan.Hits.Select(h => h.Kind).ToList();
        if (request.DeclaredCandidateMaterial) kinds.Add("declared_candidate_material");

        return await tx.RunAsync(async () =>
        {
            var now = DateTimeOffset.UtcNow;
            var existing = await db.AiccDocuments
                .Where(d => d.Kind == AiccPgDocKinds.DataApproval && d.RefId == hash
                            && (d.Status == AiccPgApprovalStatuses.Requested || d.Status == AiccPgApprovalStatuses.Approved))
                .OrderByDescending(d => d.UpdatedAt)
                .FirstOrDefaultAsync(ct);
            if (existing is not null)
            {
                var existingView = ToView(existing, now);
                if (!existingView.Expired) return existingView;
            }

            var body = new AiccPgApprovalBody
            {
                InputSha256 = hash, Kinds = kinds, Description = description, ConsentBasis = basis,
                RequestedBy = actor.Id, RequestedByName = actor.Name, RequestedAt = now,
            };
            var doc = new AiccDocument
            {
                Id = Guid.NewGuid().ToString("N"), Kind = AiccPgDocKinds.DataApproval, RefId = hash, Status = AiccPgApprovalStatuses.Requested,
                BodyJson = JsonSupport.Serialize(body), CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
            };
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "playground.data_approval_requested", "playground_approval", doc.Id, null,
                new { doc.Id, inputSha256 = hash, kinds }, AiccPgText.Clip(description, 500), ct);
            await db.SaveChangesAsync(ct);
            return ToView(doc, now);
        }, ct);
    }

    public async Task<AiccPgApprovalView> DecideAsync(string id, string decision, string reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can approve or reject the use of candidate data.");
        if (decision is not (AiccPgApprovalStatuses.Approved or AiccPgApprovalStatuses.Rejected))
            throw ApiException.Validation("aicc_pg_decision_invalid", "The decision must be approved or rejected.");
        var why = (reason ?? "").Trim();
        if (why.Length < 5 || why.Length > 1000)
            throw ApiException.Validation("aicc_reason_required", "A reason of 5 to 1000 characters is required.");

        return await tx.RunAsync(async () =>
        {
            var now = DateTimeOffset.UtcNow;
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccPgDocKinds.DataApproval, ct)
                      ?? throw ApiException.NotFound("aicc_pg_approval_not_found", "That approval request does not exist.");
            if (doc.Status != AiccPgApprovalStatuses.Requested)
                throw ApiException.Conflict("aicc_pg_approval_decided", $"This request is already {doc.Status}.");

            var body = JsonSupport.Deserialize(doc.BodyJson, new AiccPgApprovalBody());
            // There is no separate-approver rule because a sole owner may be the only Super Admin, and refusing would then make every approval impossible. Instead a self-approval
            // needs a fuller written reason, is flagged "self-approved" on the record and in the audit log, and is shown that way on the screen.
            var selfApproval = decision == AiccPgApprovalStatuses.Approved && body.RequestedBy == actor.Id;
            if (selfApproval && why.Length < 30)
                throw ApiException.Validation("aicc_pg_self_approval_reason",
                    "You requested this approval yourself. A self-approval needs a written reason of at least 30 characters that says why no other Super Admin decided it.");
            body.DecidedBy = actor.Id;
            body.DecidedByName = actor.Name;
            body.DecidedAt = now;
            body.DecisionReason = why;
            body.SelfApproved = selfApproval;
            body.ValidUntil = decision == AiccPgApprovalStatuses.Approved ? now.AddDays(Tunables.AiccPgApprovalValidDays.Value) : null;

            var before = new { status = doc.Status };
            doc.Status = decision;
            doc.BodyJson = JsonSupport.Serialize(body);
            doc.UpdatedAt = now;
            await audit.AppendAsync(actor, "playground.data_approval_decided", "playground_approval", doc.Id, before,
                new { status = doc.Status, body.InputSha256, body.SelfApproved, body.ValidUntil }, why, ct);
            await db.SaveChangesAsync(ct);
            return ToView(doc, now);
        }, ct);
    }

    public async Task<IReadOnlyList<AiccPgApprovalView>> ListAsync(string? status, int take, CancellationToken ct)
    {
        var query = db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccPgDocKinds.DataApproval);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(d => d.Status == status);
        var rows = await query.OrderByDescending(d => d.UpdatedAt).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        return rows.Select(d => ToView(d, now)).ToList();
    }

    private static AiccPgApprovalView ToView(AiccDocument doc, DateTimeOffset now)
    {
        var body = JsonSupport.Deserialize(doc.BodyJson, new AiccPgApprovalBody());
        var expired = doc.Status == AiccPgApprovalStatuses.Approved && body.ValidUntil is not null && body.ValidUntil <= now;
        return new AiccPgApprovalView(
            doc.Id, doc.Status ?? "", body.InputSha256, body.Kinds, body.Description, body.ConsentBasis, body.RequestedByName, body.RequestedAt,
            body.DecidedByName, body.DecidedAt, body.DecisionReason, body.SelfApproved, body.ValidUntil, expired);
    }
}
