using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre;

/// <summary>Who may cause a transition. The API enforces it; the UI only mirrors it.</summary>
public enum AiccAuthority
{
    /// <summary>The platform itself (validators, the review engine). No person can force these states.</summary>
    System,

    /// <summary>A Content Editor or Super Admin.</summary>
    Edit,

    /// <summary>A Super Admin only (approval, staging, publishing, unpublishing, archiving released content).</summary>
    SuperAdmin,
}

/// <summary>
/// The asset-version state machine of spec section 03: DRAFT, GENERATED, SCHEMA VALIDATED, CODE VALIDATED, IN REVIEW, REVISING,
/// RE-REVIEW, PASS / PASS WITH MINOR FINDINGS / NEEDS REVISION / BLOCKED, APPROVED BY ADMIN, STAGED, PUBLISHED, UNPUBLISHED / ARCHIVED.
/// Pure and static, so the same table drives the service, the self-check and the UI.
/// </summary>
public static class AiccStateMachine
{
    private static readonly IReadOnlyDictionary<string, string[]> Allowed = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        [AiccAssetStatuses.Draft] = [AiccAssetStatuses.Generated, AiccAssetStatuses.Archived],
        [AiccAssetStatuses.Generated] = [AiccAssetStatuses.SchemaValidated, AiccAssetStatuses.Blocked, AiccAssetStatuses.Archived],
        [AiccAssetStatuses.SchemaValidated] = [AiccAssetStatuses.CodeValidated, AiccAssetStatuses.Blocked, AiccAssetStatuses.Archived],
        [AiccAssetStatuses.CodeValidated] = [AiccAssetStatuses.InReview, AiccAssetStatuses.Blocked, AiccAssetStatuses.Archived],
        // CodeValidated is the way back for a review that a person stopped before it produced any result (owner brief 17 Nov 2026, follow-up of 22 Nov: a review
        // orphaned by a release restart). It is a platform-only move (RequiredAuthority is System): only the stop action of the review service makes it, never a
        // person's generic transition, and it can never reach Approved or any review outcome.
        [AiccAssetStatuses.InReview] =
            [AiccAssetStatuses.Pass, AiccAssetStatuses.PassWithMinorFindings, AiccAssetStatuses.NeedsRevision, AiccAssetStatuses.Blocked, AiccAssetStatuses.CodeValidated],
        // NeedsRevision and Blocked can reach Approved only through a labelled Super Admin override (never for a never-overridable finding).
        [AiccAssetStatuses.NeedsRevision] = [AiccAssetStatuses.Revising, AiccAssetStatuses.Approved, AiccAssetStatuses.Blocked, AiccAssetStatuses.Archived],
        [AiccAssetStatuses.Revising] = [AiccAssetStatuses.ReReview, AiccAssetStatuses.Blocked],
        [AiccAssetStatuses.ReReview] =
            [AiccAssetStatuses.Pass, AiccAssetStatuses.PassWithMinorFindings, AiccAssetStatuses.NeedsRevision, AiccAssetStatuses.Blocked],
        [AiccAssetStatuses.Pass] = [AiccAssetStatuses.Approved, AiccAssetStatuses.Archived],
        [AiccAssetStatuses.PassWithMinorFindings] = [AiccAssetStatuses.Approved, AiccAssetStatuses.Archived],
        // Blocked -> CodeValidated is platform-only: the review service makes it solely for a version that a review blocked for a technical reason (a provider
        // error, a time-out, a worker restart), so the same review can be retried (bulk review test, 8 Dec 2026). A content verdict is never released this way.
        [AiccAssetStatuses.Blocked] = [AiccAssetStatuses.Revising, AiccAssetStatuses.Approved, AiccAssetStatuses.Archived, AiccAssetStatuses.CodeValidated],
        [AiccAssetStatuses.Approved] = [AiccAssetStatuses.Staged, AiccAssetStatuses.Archived],
        [AiccAssetStatuses.Staged] = [AiccAssetStatuses.Published, AiccAssetStatuses.Approved, AiccAssetStatuses.Archived],
        [AiccAssetStatuses.Published] = [AiccAssetStatuses.Unpublished],
        [AiccAssetStatuses.Unpublished] = [AiccAssetStatuses.Staged, AiccAssetStatuses.Archived],
        // Restore returns an archived version to DRAFT, so it must travel the whole review chain again.
        [AiccAssetStatuses.Archived] = [AiccAssetStatuses.Draft],
    };

    public static IReadOnlyList<string> AllStatuses { get; } = Allowed.Keys.ToArray();

    public static IReadOnlyList<string> NextStates(string from)
        => Allowed.TryGetValue(from, out var next) ? next : [];

    public static bool IsKnown(string status) => Allowed.ContainsKey(status);

    public static bool CanTransition(string from, string to)
        => Allowed.TryGetValue(from, out var next) && next.Contains(to, StringComparer.Ordinal);

    /// <summary>The authority a transition needs. Approved-or-later states need a Super Admin; review outcomes are system-only;
    /// blocking is allowed to any editor so a person can stop a doubtful asset.</summary>
    public static AiccAuthority RequiredAuthority(string from, string to)
    {
        switch (to)
        {
            case AiccAssetStatuses.Approved:
            case AiccAssetStatuses.Staged:
            case AiccAssetStatuses.Published:
            case AiccAssetStatuses.Unpublished:
                return AiccAuthority.SuperAdmin;
            case AiccAssetStatuses.Archived:
                // Released content (approved or later) is archived by a Super Admin; drafts by an editor.
                return IsApprovedOrLater(from) ? AiccAuthority.SuperAdmin : AiccAuthority.Edit;
            case AiccAssetStatuses.Draft:
            case AiccAssetStatuses.Revising:
                return AiccAuthority.Edit;
            case AiccAssetStatuses.Blocked:
                return AiccAuthority.Edit;
            default:
                return AiccAuthority.System;
        }
    }

    public static bool IsApprovedOrLater(string status)
        => status is AiccAssetStatuses.Approved or AiccAssetStatuses.Staged or AiccAssetStatuses.Published or AiccAssetStatuses.Unpublished;

    public static bool IsReviewOutcome(string status)
        => status is AiccAssetStatuses.Pass or AiccAssetStatuses.PassWithMinorFindings
            or AiccAssetStatuses.NeedsRevision or AiccAssetStatuses.Blocked;

    public static bool AuthorityAllows(AiccAuthority required, AiccActor actor) => required switch
    {
        AiccAuthority.System => !actor.IsHuman,
        AiccAuthority.Edit => actor.CanEdit || !actor.IsHuman,
        AiccAuthority.SuperAdmin => actor.IsSuperAdmin,
        _ => false,
    };

    /// <summary>Why a version cannot be approved as it stands. Empty means the clean path is open. Pure so the self-check can drive it.</summary>
    public static IReadOnlyList<string> ApprovalBlockers(
        string status,
        IReadOnlyCollection<(string Severity, string Category)> openFindings,
        bool latestReviewDegraded)
    {
        var reasons = new List<string>();
        if (status is not (AiccAssetStatuses.Pass or AiccAssetStatuses.PassWithMinorFindings))
            reasons.Add($"The version is '{status}', not a review PASS.");
        foreach (var f in openFindings)
        {
            if (f.Severity is AiccSeverities.Critical or AiccSeverities.High)
                reasons.Add($"An open {f.Severity} finding ({f.Category}) is unresolved.");
        }

        if (latestReviewDegraded) reasons.Add("The latest review was degraded (a required role or provider diversity was lost).");
        return reasons;
    }

    /// <summary>The owner-facing name of a status and one line saying what it means (owner brief /07, 2 Dec 2026). Read-only: it names the existing
    /// states and adds none. The admin screen's status badge uses the same wording.</summary>
    public static (string Label, string Meaning) Describe(string status) => status switch
    {
        AiccAssetStatuses.Draft => ("Draft", "Saved, but the automatic checks have not been run on this version yet."),
        AiccAssetStatuses.Generated => ("Generated - not checked", "Generated, but the automatic checks have not finished on this version."),
        AiccAssetStatuses.SchemaValidated => ("Structure checked", "The structure check passed; the remaining automatic checks have not finished."),
        AiccAssetStatuses.CodeValidated => ("Automatic checks passed - not reviewed", "The automatic checks passed. No independent review has been run on this version yet."),
        AiccAssetStatuses.InReview => ("In review", "An independent review of this version is queued or running."),
        AiccAssetStatuses.Revising => ("Being revised", "A person is correcting this version after its review."),
        AiccAssetStatuses.ReReview => ("In review (after revision)", "The corrected version is being reviewed again."),
        AiccAssetStatuses.Pass => ("Review passed - ready for approval", "The review found nothing that blocks approval. A Super Admin can approve this exact version."),
        AiccAssetStatuses.PassWithMinorFindings => ("Review passed - ready for approval", "The review passed with low-priority comments only. A Super Admin can approve this exact version."),
        AiccAssetStatuses.NeedsRevision => ("Changes needed", "The review found problems. Save a corrected version and check it again, or a Super Admin may override with a written reason."),
        AiccAssetStatuses.Blocked => ("Changes needed (blocked)", "A check or the review stopped this version. Save a corrected version and check it again."),
        AiccAssetStatuses.Approved => ("Approved - not published", "A Super Admin approved this exact version. It is not live: stage it, then publish it."),
        AiccAssetStatuses.Staged => ("Staged", "Approved and staged. It is not live until a Super Admin publishes it."),
        AiccAssetStatuses.Published => ("Published", "This exact version is live."),
        AiccAssetStatuses.Unpublished => ("Unpublished / withdrawn", "This version was live and has been taken down. It can be restored by a rollback."),
        AiccAssetStatuses.Archived => ("Archived", "Put away. Restoring it returns it to Draft, so it is checked and reviewed again."),
        _ => (status, "This status is not one the Command Centre names."),
    };

    /// <summary>True when any open finding is in a category an override can never set aside.</summary>
    public static bool HasNeverOverridable(IEnumerable<(string Severity, string Category)> openFindings)
        => openFindings.Any(f => (f.Severity is AiccSeverities.Critical or AiccSeverities.High)
                                 && AiccFindingCategories.NeverOverridable.Contains(f.Category));
}
