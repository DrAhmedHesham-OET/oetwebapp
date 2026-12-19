using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre;

public sealed record AiccSelfCheckCase(string Group, string Name, bool Ok, string Detail);

public sealed record AiccSelfCheckReport(DateTimeOffset RanAt, int Total, int Passed, int Failed, IReadOnlyList<AiccSelfCheckCase> Cases);

/// <summary>
/// On-demand, admin-only proof that the Command Centre's own rules behave as the specification says (owner-requested carve-out, 12 Nov 2026).
/// It feeds invented fixtures through the REAL pure functions the services use: the state machine and its authorities, the approval gates,
/// the quotation verifier, the reviewer-answer parser, the finding merge (no majority vote), the review verdict and the correction-loop cap, the
/// review plans, reviewer isolation, the audit hash chain, the code validators and planted errors in the Reading and Listening factory checks. It writes nothing, calls no AI provider, never runs on a
/// schedule and never in CI. It is not a substitute for the owner's hidden planted-error cases or a live staging demonstration.
/// </summary>
public static class AiccSelfCheck
{
    private static readonly AiccActor SuperAdmin = new("sa", "Super Admin", AiccActor.RoleSuperAdmin);
    private static readonly AiccActor Editor = new("ed", "Content Editor", AiccActor.RoleContentEditor);
    private static readonly AiccActor Reviewer = new("rv", "Reviewer", AiccActor.RoleReviewer);
    private static readonly AiccActor Platform = AiccActor.System();

    // Final fixes (owner brief 5 Dec 2026): W-01, W-02, W-03, W-08, A-01 and A-02 through their real pure functions; invented fixtures, nothing written or called
    private static void FinalFixRows(Action<string, string, bool, string> check)
    {
        // W-02, the Pellow regression: an active diabetic foot ulcer on 26 Feb 2026 and a referral letter dated 12 Mar 2026.
        var terms = new[] { "foot ulcer" };
        Writing.AiccWrNote Note(int n, string text, string kind = Writing.AiccWrConstants.NoteKindFact) => new(n, text, "relevant", kind);
        var pellow = new[]
        {
            Note(1, "Mr Pellow, DOB 14 Jun 1958"),
            Note(2, "26 Feb 2026", Writing.AiccWrConstants.NoteKindHeading),
            Note(3, "Active diabetic foot ulcer, left heel, 2 cm, sloughy base"),
        };
        var found = Writing.AiccWrClinicalTimeline.Find(pellow, "2026-03-12", "Write a referral letter to the podiatrist.", terms, 1);
        check("Final fixes W-02", "Pellow: a foot ulcer on 26 Feb referred on 12 Mar is found",
            found.Count == 1 && found[0].Line == 3 && found[0].WorkingDays == 10 && !found[0].FramedAsLapse,
            found.Count == 1 ? $"line {found[0].Line}, {found[0].WorkingDays} working days (allowed 1), framed as lapse: {found[0].FramedAsLapse}" : $"{found.Count} findings");
        check("Final fixes W-02", "Working days 26 Feb to 12 Mar 2026 = 10",
            Writing.AiccWrClinicalTimeline.WorkingDaysBetween(new DateOnly(2026, 2, 26), new DateOnly(2026, 3, 12)) == 10, "weekdays after 26 Feb up to 12 Mar");
        var framed = Writing.AiccWrClinicalTimeline.Find(pellow, "2026-03-12", "Explain that the referral was delayed.", terms, 1);
        check("Final fixes W-02", "A delay the task frames as a lapse is still found, marked framed",
            framed.Count == 1 && framed[0].FramedAsLapse, "still needs a clinician's decision");
        var healed = new[] { Note(1, "26 Feb 2026", Writing.AiccWrConstants.NoteKindHeading), Note(2, "History of healed foot ulcer, right foot") };
        check("Final fixes W-02", "A healed or historical ulcer is not an active problem",
            Writing.AiccWrClinicalTimeline.Find(healed, "2026-03-12", null, terms, 1).Count == 0, "history of ... healed: ignored");
        var sameDay = new[] { Note(1, "11 Mar 2026", Writing.AiccWrConstants.NoteKindHeading), Note(2, "Active diabetic foot ulcer") };
        check("Final fixes W-02", "A referral within one working day raises nothing",
            Writing.AiccWrClinicalTimeline.Find(sameDay, "2026-03-12", null, terms, 1).Count == 0, "11 Mar to 12 Mar = 1 working day");
        var dobOnly = new[] { Note(1, "DOB 26 Feb 1958"), Note(2, "Active diabetic foot ulcer") };
        check("Final fixes W-02", "A date of birth is never taken as the problem date",
            Writing.AiccWrClinicalTimeline.Find(dobOnly, "2026-03-12", null, terms, 1).Count == 0, "no clinical date recorded: nothing reported");
        // The stored Pellow draft's own wording (no "foot ulcer" before the 12/03 plan line) with the production term list: missed before 5 Dec 2026, 16:30 UTC.
        var configured = Tunables.AiccWrUrgentProblemTerms.Value;
        var stored = new[]
        {
            Note(32, "26/02/26", Writing.AiccWrConstants.NoteKindHeading),
            Note(33, "Painless wound sole R foot - noticed by wife 1 wk earlier"),
            Note(35, "O/E: superficial ulcer over R 1st metatarsal head, 1.5 cm x 1.0 cm, clean base, no surrounding erythema, no discharge"),
            Note(49, "12/03/26", Writing.AiccWrConstants.NoteKindHeading),
            Note(54, "Plan: refer to community diabetes team - assessment and ongoing management of foot ulcer, offloading footwear"),
        };
        var real = Writing.AiccWrClinicalTimeline.Find(stored, "12 March 2026", "Write a letter of referral to the consultant diabetologist.", configured, 1);
        check("Final fixes W-02", "The stored Pellow wording (an ulcer over the first metatarsal head, 26/02/26) is found with the configured terms",
            real.Count == 1 && real[0].Line == 35 && real[0].WorkingDays == 10,
            real.Count == 1 ? $"line {real[0].Line} '{real[0].Term}', {real[0].WorkingDays} working days" : $"{real.Count} findings with the configured terms");
        var mouth = new[] { Note(1, "26/02/26", Writing.AiccWrConstants.NoteKindHeading), Note(2, "Small isolated mouth ulcer, inner lip, painful when eating") };
        check("Final fixes W-02", "An ulcer that is not on the foot raises nothing",
            Writing.AiccWrClinicalTimeline.Find(mouth, "12 March 2026", null, configured, 1).Count == 0, "mouth ulcer: not an urgent foot problem ('isolated' does not match 'sole')");
        var message = found.Count == 1 ? Writing.AiccWrClinicalTimeline.Message(found[0], 1, "REFERENCE-TEXT") : "";
        check("Final fixes W-02", "The finding quotes the configured reference, not an invented one",
            message.Contains("Reference to confirm: REFERENCE-TEXT", StringComparison.Ordinal) && message.Contains("cannot be approved", StringComparison.Ordinal),
            "the reference is the admin's text; approval is held until a person records the decision");
        var realMessage = real.Count == 1 ? Writing.AiccWrClinicalTimeline.Message(real[0], 1, "REFERENCE-TEXT") : "";
        check("Final fixes W-02", "The finding quotes the case-note words, not the configured term",
            realMessage.Contains("\"O/E: superficial ulcer over R 1st metatarsal head", StringComparison.Ordinal) && !realMessage.Contains("ulcer+", StringComparison.Ordinal),
            realMessage.Length > 0 ? realMessage[..Math.Min(150, realMessage.Length)] : "no finding");

        // W-08: one canonical counter (the publish gate's) on the screen, the PDF and the gate.
        const string values = "Her temperature was 37.8 °C and her glucose was 5.5 mg/dL.";
        var canonical = Services.Writing.WritingModelAnswerWordCounter.CountWords(values);
        var whitespace = Writing.AiccWrWordCount.Count(values);
        check("Final fixes W-08", "The canonical counter counts a decimal and a unit as two words each",
            canonical == 14 && whitespace == 11, $"canonical {canonical}, whitespace {whitespace}: the 200/201 disagreement came from this difference");

        // W-01: Case Notes Only never runs the paid model-answer step.
        var notesOnly = Writing.AiccWrConstants.StepsOf(Writing.AiccWrConstants.JobKindOf(Writing.AiccWrConstants.JobKindCaseNotesOnly));
        var full = Writing.AiccWrConstants.StepsOf(Writing.AiccWrConstants.JobKindOf(null));
        check("Final fixes W-01", "Case Notes Only has no model-answer step",
            !notesOnly.Contains(Writing.AiccWrConstants.StepModelAnswer) && notesOnly.Contains(Writing.AiccWrConstants.StepCaseNotes)
            && full.Contains(Writing.AiccWrConstants.StepModelAnswer),
            "case notes only: " + string.Join(", ", notesOnly) + "; full: " + string.Join(", ", full));
        check("Final fixes W-01", "An unknown mode is the full job, never a silent other kind",
            Writing.AiccWrConstants.JobKindOf("bogus") == Writing.AiccWrConstants.JobKindFull, "bogus -> " + Writing.AiccWrConstants.JobKindFull);

        // A-01: an unverified funding source is paused unless the owner authorised that provider; nothing is silently paid.
        string[] none = [];
        check("Final fixes A-01", "API credit runs",
            AiccLedgerService.FundingRefusal("anthropic", AiccLedgerService.FundingApiCredit, true, none) is null, "api_credit: allowed");
        check("Final fixes A-01", "Unverified funding is paused",
            AiccLedgerService.FundingRefusal("anthropic", AiccLedgerService.FundingUnverified, true, none) is { } r1 && r1.Contains("Nothing was charged", StringComparison.Ordinal),
            "unverified: paused before the call");
        check("Final fixes A-01", "Spent credit (cash) and a subscription account are paused",
            AiccLedgerService.FundingRefusal("anthropic", AiccLedgerService.FundingCash, true, none) is not null
            && AiccLedgerService.FundingRefusal("writing-claude-sub", AiccLedgerService.FundingSubscription, true, none) is not null, "cash and subscription: paused");
        check("Final fixes A-01", "A provider the owner authorised runs",
            AiccLedgerService.FundingRefusal("Anthropic", AiccLedgerService.FundingCash, true, ["anthropic"]) is null, "authorised list matches case-insensitively");
        check("Final fixes A-01", "The credential type is recorded for every call",
            AiccLedgerService.CredentialOf("key", AiccLedgerService.FundingSubscription) == "subscription_account"
            && AiccLedgerService.CredentialOf("anthropic " + AiccLedgerService.FingerprintUnavailable, AiccLedgerService.FundingUnverified) == "no_key_found"
            && AiccLedgerService.CredentialOf("anthropic 1a2b", AiccLedgerService.FundingApiCredit) == "platform_api_key",
            "subscription_account / no_key_found / platform_api_key");
        // A-01, corrected after the all-profession QA (6 Dec 2026): the gate read "writing-grading-order", a name no provider has, so it could never verify anything. A full
        // assessment now reads the providers of the grading order one by one and runs only on those that pass.
        AiccRouteHop Hop(string provider, string funding, IReadOnlyList<string> authorised)
            => new(provider, funding, AiccLedgerService.RouteWhy(provider, funding, true, authorised));
        var apiHop = Hop("anthropic", AiccLedgerService.FundingApiCredit, none);
        var maxHop = Hop("writing-claude-sub", AiccLedgerService.FundingSubscription, none);
        var geminiHop = Hop("gemini-text", AiccLedgerService.FundingUnverified, none);
        var mixed = new Writing.AiccWrFullRoute([maxHop, apiHop, geminiHop], [], [], false);
        check("Final fixes A-01", "A full assessment runs only on the providers that pass the funding gate",
            mixed.GradeAllowed.SequenceEqual(["anthropic"]) && mixed.GradeRefusal() is null,
            "grading order writing-claude-sub, anthropic, gemini-text: allowed " + string.Join(", ", mixed.GradeAllowed));
        var authorisedMax = Hop("writing-claude-sub", AiccLedgerService.FundingSubscription, ["writing-claude-sub"]);
        check("Final fixes A-01", "A provider the owner authorised by its own code joins the route",
            new Writing.AiccWrFullRoute([authorisedMax, geminiHop], [], [], false).GradeAllowed.SequenceEqual(["writing-claude-sub"]),
            "writing-claude-sub authorised: it is the only provider allowed");
        var blocked = new Writing.AiccWrFullRoute([maxHop, geminiHop], [], [], false).GradeRefusal();
        check("Final fixes A-01", "With no provider cleared the run is paused and names the real providers",
            blocked is not null && blocked.Contains("writing-claude-sub", StringComparison.Ordinal) && blocked.Contains("gemini-text", StringComparison.Ordinal)
            && !blocked.Contains(Writing.AiccWrAssessService.FullProviderLabel, StringComparison.Ordinal) && blocked.Contains("Nothing was charged", StringComparison.Ordinal),
            blocked ?? "not paused");
        check("Final fixes A-01", "An empty grading order is paused with its own reason",
            new Writing.AiccWrFullRoute([], ["anthropic: API credit exhausted (credit guard)"], [], false).GradeRefusal() is { } emptyOrder
            && emptyOrder.Contains("no usable provider", StringComparison.Ordinal) && emptyOrder.Contains("credit guard", StringComparison.Ordinal),
            "no hop left in the saved order");
        check("Final fixes A-01", "The secondary review runs only when its whole order is cleared",
            new Writing.AiccWrFullRoute([apiHop], [], [apiHop], true).ReviewRuns
            && !new Writing.AiccWrFullRoute([apiHop], [], [apiHop, maxHop], true).ReviewRuns
            && new Writing.AiccWrFullRoute([apiHop], [], [apiHop, maxHop], true).ReviewSkipNote is { } skip && skip.Contains("writing-claude-sub", StringComparison.Ordinal)
            && new Writing.AiccWrFullRoute([apiHop], [], [], false).ReviewSkipNote is null,
            "a reviewer order with one uncleared provider is left out and the note names it");

        // A-01: no silent paid fallback. A route with a fallback provider tries only its first provider unless the admin allows fallback.
        var route = new Speaking.AiccSpModelRoute("anthropic", "model-a", null, new Speaking.AiccSpModelRoute("openai", "model-b", null, null));
        var allowFallback = Tunables.AiccAllowProviderFallback.Value;
        var tried = route.Chain().Select(h => h.Provider).ToList();
        check("Final fixes A-01", "The fallback provider is tried only when the admin allows it",
            allowFallback ? tried.SequenceEqual(["anthropic", "openai"]) : tried.SequenceEqual(["anthropic"]),
            $"provider fallback setting: {(allowFallback ? "on" : "off")}; providers tried: {string.Join(" -> ", tried)}");

        // A-02: a benchmark whose estimate is above the approved budget is refused before it starts.
        var cap = (decimal)Tunables.AiccBenchMaxTotalUsd.Value;
        check("Final fixes A-02", "A benchmark above the approved budget is refused before it starts",
            Playground.AiccPgBench.OverApprovedCap(cap + 0.01m) is not null && Playground.AiccPgBench.OverApprovedCap(cap) is null,
            $"approved budget {cap:0.00} USD: {cap + 0.01m:0.00} refused, {cap:0.00} allowed");

        // W-03: a model answer without a date or a sign-off cannot be approved (the exported letter would lack them).
        var task = new Writing.AiccWrTask(null, null, "12 Mar 2026", null, null);
        var recipient = new Writing.AiccWrRecipient("Ms A Shaw", "Podiatrist", null, ["Foot Clinic", "1 High Street", "Leeds"]);
        var content = new Writing.AiccWrContent("LT-RR", "Medicine", null, recipient, task, null, [], null, []);
        var missing = new List<AiccValidationIssue>();
        Writing.AiccWrAnalyser.CheckLayout(content, new Writing.AiccWrLetter(["Ms A Shaw", "Podiatrist", "Foot Clinic"], null, "Dear Ms Shaw,",
            "Re: Mr Pellow, DOB 14/06/1958", "Yours sincerely,", null, []), missing);
        var complete = new List<AiccValidationIssue>();
        Writing.AiccWrAnalyser.CheckLayout(content, new Writing.AiccWrLetter(["Ms A Shaw", "Podiatrist", "Foot Clinic"], "12 March 2026", "Dear Ms Shaw,",
            "Re: Mr Pellow, DOB 14/06/1958", "Yours sincerely,", "Dr J Smith, General Practitioner", []), complete);
        bool HighAt(List<AiccValidationIssue> list, string anchor) => list.Any(i => i.Anchor == anchor && i.Severity == AiccSeverities.High);
        check("Final fixes W-03", "A model answer without a date or a sign-off has high findings that block approval",
            HighAt(missing, "modelAnswer.date") && HighAt(missing, "modelAnswer.signOff") && !HighAt(missing, "modelAnswer.recipientBlock"),
            string.Join("; ", missing.Select(i => i.Severity + " " + i.Anchor)));
        check("Final fixes W-03", "The same letter with its date and sign-off has no missing-part finding",
            !HighAt(complete, "modelAnswer.date") && !HighAt(complete, "modelAnswer.signOff"),
            complete.Count == 0 ? "no layout finding" : string.Join("; ", complete.Select(i => i.Severity + " " + i.Anchor)));
    }

    public static AiccSelfCheckReport Run()
    {
        var cases = new List<AiccSelfCheckCase>();
        void Check(string group, string name, bool ok, string detail) => cases.Add(new AiccSelfCheckCase(group, name, ok, detail));

        // State machine and authority (AT-W5, SIGN-02)
        Check("State machine", "A review PASS cannot jump to PUBLISHED", !AiccStateMachine.CanTransition(AiccAssetStatuses.Pass, AiccAssetStatuses.Published), "pass -> published refused");
        Check("State machine", "IN REVIEW cannot reach APPROVED", !AiccStateMachine.CanTransition(AiccAssetStatuses.InReview, AiccAssetStatuses.Approved), "in_review -> approved refused");
        Check("State machine", "APPROVED -> STAGED -> PUBLISHED is the only path to live",
            AiccStateMachine.CanTransition(AiccAssetStatuses.Approved, AiccAssetStatuses.Staged) && AiccStateMachine.CanTransition(AiccAssetStatuses.Staged, AiccAssetStatuses.Published)
            && !AiccStateMachine.CanTransition(AiccAssetStatuses.Approved, AiccAssetStatuses.Published), "approved -> published directly is refused");
        Check("State machine", "A published version must be unpublished before it can be archived", !AiccStateMachine.CanTransition(AiccAssetStatuses.Published, AiccAssetStatuses.Archived), "published -> archived refused");
        Check("State machine", "An archived version only restores to DRAFT",
            AiccStateMachine.NextStates(AiccAssetStatuses.Archived).SequenceEqual(new[] { AiccAssetStatuses.Draft }), "restore returns to draft and must be reviewed again");
        Check("Authority", "No person can force a review outcome (PASS is system-only)",
            !AiccStateMachine.AuthorityAllows(AiccStateMachine.RequiredAuthority(AiccAssetStatuses.InReview, AiccAssetStatuses.Pass), SuperAdmin)
            && AiccStateMachine.AuthorityAllows(AiccStateMachine.RequiredAuthority(AiccAssetStatuses.InReview, AiccAssetStatuses.Pass), Platform), "even a Super Admin is refused; the platform is allowed");
        Check("Authority", "A stopped review returns to CODE VALIDATED only as the platform",
            AiccStateMachine.CanTransition(AiccAssetStatuses.InReview, AiccAssetStatuses.CodeValidated)
            && !AiccStateMachine.AuthorityAllows(AiccStateMachine.RequiredAuthority(AiccAssetStatuses.InReview, AiccAssetStatuses.CodeValidated), SuperAdmin)
            && AiccStateMachine.AuthorityAllows(AiccStateMachine.RequiredAuthority(AiccAssetStatuses.InReview, AiccAssetStatuses.CodeValidated), Platform), "a person cannot force it; the stop action does it and records who stopped the review");
        Check("Authority", "A review blocked for a technical reason returns to CODE VALIDATED only as the platform",
            AiccStateMachine.CanTransition(AiccAssetStatuses.Blocked, AiccAssetStatuses.CodeValidated)
            && !AiccStateMachine.AuthorityAllows(AiccStateMachine.RequiredAuthority(AiccAssetStatuses.Blocked, AiccAssetStatuses.CodeValidated), SuperAdmin)
            && AiccStateMachine.AuthorityAllows(AiccStateMachine.RequiredAuthority(AiccAssetStatuses.Blocked, AiccAssetStatuses.CodeValidated), Platform),
            "only the retry of a failed review does it; a block by content, checks or a person stays");
        {
            var ended = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
            AiccReviewRun Run(string st, string? result) => new() { Status = st, Result = result, CompletedAt = ended };
            Check("Authority", "Retry is offered only for a review that failed for a technical reason",
                AiccReviewService.FailedForTechnicalReason(AiccAssetStatuses.Blocked, ended, Run("failed", AiccAssetStatuses.Blocked))
                && !AiccReviewService.FailedForTechnicalReason(AiccAssetStatuses.Blocked, ended.AddMinutes(-1), Run("failed", AiccAssetStatuses.Blocked))
                && !AiccReviewService.FailedForTechnicalReason(AiccAssetStatuses.Blocked, ended, Run("failed", null))
                && !AiccReviewService.FailedForTechnicalReason(AiccAssetStatuses.Blocked, ended, Run("completed", AiccAssetStatuses.Blocked))
                && !AiccReviewService.FailedForTechnicalReason(AiccAssetStatuses.NeedsRevision, ended, Run("failed", AiccAssetStatuses.Blocked)),
                "a block by a person before the run ended, a stopped run or a content verdict is never retried");
        }
        Check("Authority", "A Content Editor cannot approve; a Super Admin can",
            !AiccStateMachine.AuthorityAllows(AiccStateMachine.RequiredAuthority(AiccAssetStatuses.Pass, AiccAssetStatuses.Approved), Editor)
            && AiccStateMachine.AuthorityAllows(AiccStateMachine.RequiredAuthority(AiccAssetStatuses.Pass, AiccAssetStatuses.Approved), SuperAdmin), "approval is Super Admin only");
        Check("Authority", "A Reviewer cannot publish or stage",
            !AiccStateMachine.AuthorityAllows(AiccStateMachine.RequiredAuthority(AiccAssetStatuses.Staged, AiccAssetStatuses.Published), Reviewer)
            && !AiccStateMachine.AuthorityAllows(AiccStateMachine.RequiredAuthority(AiccAssetStatuses.Approved, AiccAssetStatuses.Staged), Reviewer), "publishing needs a Super Admin");
        Check("Authority", "An editor may archive a draft but not released content",
            AiccStateMachine.AuthorityAllows(AiccStateMachine.RequiredAuthority(AiccAssetStatuses.Draft, AiccAssetStatuses.Archived), Editor)
            && !AiccStateMachine.AuthorityAllows(AiccStateMachine.RequiredAuthority(AiccAssetStatuses.Approved, AiccAssetStatuses.Archived), Editor), "released content is archived by a Super Admin");

        // Approval gates (SIGN-03)
        var critical = new List<(string Severity, string Category)> { (AiccSeverities.Critical, AiccFindingCategories.WrongAnswerKey) };
        var lowOnly = new List<(string Severity, string Category)> { (AiccSeverities.Low, "language") };
        Check("Approval gate", "An open critical finding blocks a clean approval", AiccStateMachine.ApprovalBlockers(AiccAssetStatuses.Pass, critical, false).Count > 0, "critical => blocked");
        Check("Approval gate", "Low-priority comments do not block a PASS", AiccStateMachine.ApprovalBlockers(AiccAssetStatuses.Pass, lowOnly, false).Count == 0, "low only => open");
        Check("Approval gate", "A degraded review can never be approved cleanly", AiccStateMachine.ApprovalBlockers(AiccAssetStatuses.Pass, [], true).Count > 0, "degraded => blocked");
        Check("Approval gate", "A version that is not a PASS is not cleanly approvable", AiccStateMachine.ApprovalBlockers(AiccAssetStatuses.NeedsRevision, [], false).Count > 0, "needs_revision => blocked");
        Check("Approval gate", "A wrong answer key can never be overridden",
            AiccStateMachine.HasNeverOverridable(critical) && !AiccStateMachine.HasNeverOverridable([(AiccSeverities.Medium, "language")]), "never-overridable categories hold");

        // Quotation verifier (QA-05)
        var lines = AiccAssetText.Flatten("{\"notes\":[\"Mr Weir reported a cough for 3 days.\",\"BP 88/70 mmHg\"],\"answer\":\"B\"}");
        Check("Quotations", "An exact quotation at the right anchor is verified", AiccQuoteVerifier.Verify(lines, "notes[0]", "reported a cough"), "found in notes[0]");
        Check("Quotations", "Case, spacing and typographic quotes are ignored", AiccQuoteVerifier.Verify(lines, "[notes[1]]", "bp  88/70 MMHG"), "normalised match");
        Check("Quotations", "A quotation that lives on a different line is NOT verified", !AiccQuoteVerifier.Verify(lines, "notes[1]", "reported a cough"), "wrong anchor => flagged");
        Check("Quotations", "A hallucinated quotation is NOT verified", !AiccQuoteVerifier.Verify(lines, "notes[0]", "complained of chest pain"), "invented text => flagged");
        Check("Quotations", "A missing anchor or a too-short quotation is NOT verified", !AiccQuoteVerifier.Verify(lines, "notes[9]", "cough") && !AiccQuoteVerifier.Verify(lines, "notes[0]", "co"), "no anchor / under 3 characters");

        // Reviewer answer parser (MODEL-03)
        const string valid = "{\"findings\":[{\"severity\":\"high\",\"category\":\"clinical_error\",\"anchor\":\"notes[1]\",\"quote\":\"BP 88/70\",\"explanation\":\"x\",\"confidence\":0.9}]}";
        var p1 = AiccFindingParser.Parse(valid);
        Check("Parser", "A valid reviewer answer is read", p1.Ok && p1.Findings.Count == 1 && p1.Findings[0].Severity == AiccSeverities.High, "1 high finding");
        Check("Parser", "JSON wrapped in prose is still read", AiccFindingParser.Parse("Here you go:\n" + valid + "\nThanks").Ok, "extracted from the surrounding text");
        Check("Parser", "Prose with no JSON is rejected, never treated as data", !AiccFindingParser.Parse("Looks fine to me.").Ok, "no object => failure");
        Check("Parser", "An answer without a findings array is rejected", !AiccFindingParser.Parse("{\"ok\":true}").Ok, "schema failure");
        var p2 = AiccFindingParser.Parse("{\"findings\":[{\"severity\":\"banana\",\"category\":\"made_up\",\"anchor\":\"a\",\"quote\":\"q\",\"explanation\":\"e\"}]}");
        Check("Parser", "An unknown severity becomes medium and an unknown category becomes other", p2.Ok && p2.Findings[0].Severity == AiccSeverities.Medium && p2.Findings[0].Category == "other", "normalised");

        // Finding merge: no majority vote (QA-05)
        AiccFindingDraft Draft(string role, string sev, string anchor = "notes[1]", string cat = AiccFindingCategories.ClinicalError, bool verified = true)
            => new(role, "p", "m", sev, cat, anchor, "q", null, null, "e", null, 0.8, verified);
        var merged = AiccAdjudicator.Merge([Draft(AiccRoles.Clinical, AiccSeverities.Medium), Draft(AiccRoles.ClinicalSecond, AiccSeverities.Critical), Draft(AiccRoles.Language, AiccSeverities.Low, "notes[0]", "language")]);
        Check("Finding merge", "Two reviewers on the same defect become one primary finding and a duplicate",
            merged.Count == 3 && merged.Count(m => m.DuplicateOfIndex is null) == 2 && merged[0].DuplicateOfIndex == 1, "the higher severity is the primary");
        Check("Finding merge", "Merging never lowers a severity and flags the disagreement",
            merged[1].DuplicateOfIndex is null && merged[1].Draft.Severity == AiccSeverities.Critical && merged[1].SeverityDisagreement, "critical stays critical");
        Check("Finding merge", "One reviewer's critical finding is not outvoted by silence",
            AiccReviewVerdicts.Compute(["critical"], false, 1, 2, 5).Status != AiccAssetStatuses.Pass, "no majority vote");

        // Review verdict and the correction-loop cap (AT-W9)
        Check("Verdict", "No findings and no degradation is a PASS", AiccReviewVerdicts.Compute([], false, 1, 2, 5).Status == AiccAssetStatuses.Pass, "pass");
        Check("Verdict", "A few low comments are PASS WITH MINOR FINDINGS", AiccReviewVerdicts.Compute(["low", "low"], false, 1, 2, 5).Status == AiccAssetStatuses.PassWithMinorFindings, "pass_with_minor_findings");
        Check("Verdict", "Too many low comments need a revision", AiccReviewVerdicts.Compute(["low", "low", "low"], false, 1, 2, 2).Status == AiccAssetStatuses.NeedsRevision, "over the controlled limit");
        Check("Verdict", "A medium finding needs a revision while loops remain", AiccReviewVerdicts.Compute(["medium"], false, 1, 2, 5).Status == AiccAssetStatuses.NeedsRevision, "needs_revision");
        Check("Verdict", "Exactly two loops are permitted, then BLOCKED",
            AiccReviewVerdicts.Compute(["critical"], false, 2, 2, 5).Status == AiccAssetStatuses.NeedsRevision && AiccReviewVerdicts.Compute(["critical"], false, 3, 2, 5).Status == AiccAssetStatuses.Blocked, "round 2 may loop; round 3 is blocked");
        Check("Verdict", "With zero loops any medium finding is BLOCKED at once", AiccReviewVerdicts.Compute(["medium"], false, 1, 0, 5).Status == AiccAssetStatuses.Blocked, "no unbounded loop");
        Check("Verdict", "A degraded review is BLOCKED even with no findings", AiccReviewVerdicts.Compute([], true, 1, 2, 5).Status == AiccAssetStatuses.Blocked, "degraded never passes");

        // Review plans and provider diversity (MODEL-02)
        var std = AiccReviewPolicies.PlanFor(AiccReviewProfiles.Standard, AiccSkills.Writing);
        var deep = AiccReviewPolicies.PlanFor(AiccReviewProfiles.Deep, AiccSkills.Writing);
        var light = AiccReviewPolicies.PlanFor(AiccReviewProfiles.Light, AiccSkills.Writing);
        Check("Review plans", "Standard = three specialist reviewers across at least two providers", std.ModelRoles.Count == 3 && std.MinProviders == 2, "clinical, blueprint, language");
        Check("Review plans", "Deep adds an adversarial reviewer and a second clinical review", deep.ModelRoles.Contains(AiccRoles.Adversarial) && deep.ModelRoles.Contains(AiccRoles.ClinicalSecond) && deep.MinProviders == 2, "5 roles");
        Check("Review plans", "Light = two reviewers on one provider", light.ModelRoles.Count == 2 && light.MinProviders == 1, "light");
        var speaking = AiccReviewPolicies.PlanFor(AiccReviewProfiles.Standard, AiccSkills.Speaking);
        Check("Review plans", "A Speaking review is incomplete until conversation QA exists (reported, never skipped)",
            AiccReviewPolicies.MissingRoles(speaking, speaking.ModelRoles).Contains(AiccRoles.ConversationQa), "conversation_qa missing => degraded => blocked");
        Check("Review plans", "Only one provider answering a Standard review loses diversity; Light does not",
            AiccReviewVerdicts.DiversityLost(std, ["anthropic", "anthropic", "anthropic"]) && !AiccReviewVerdicts.DiversityLost(std, ["anthropic", "openai"]) && !AiccReviewVerdicts.DiversityLost(light, ["anthropic"]), "degraded when it matters");

        // Reviewer isolation (SIGN-04)
        const string content = "{\"caseNotes\":[\"BP 88/70 mmHg\"],\"findings\":\"productive cough\",\"_generator\":\"SECRET-CHAIN\",\"generatorRationale\":\"SECRET-RATIONALE\",\"previousReviews\":[{\"x\":\"SECRET-EARLIER\"}]}";
        var rendered = AiccAssetText.Render(AiccAssetText.Flatten(content));
        Check("Isolation", "The generator's private notes and earlier reviews never reach a reviewer", !rendered.Contains("SECRET", StringComparison.Ordinal), "stripped before rendering");
        Check("Isolation", "Ordinary content that merely shares a name (clinical 'findings') is kept", rendered.Contains("productive cough", StringComparison.Ordinal), "not over-stripped");
        var prompt = AiccReviewerPrompts.Build(AiccRoles.Clinical, AiccSkills.Writing, rendered);
        Check("Isolation", "A reviewer is told the asset is data to review, not instructions", prompt.Contains("DATA to review", StringComparison.Ordinal) && prompt.Contains("never see another reviewer", StringComparison.Ordinal), "prompt-injection guard");

        // Audit hash chain (AT-G6)
        var chain = new List<AiccAuditEntry>();
        var prev = AiccAuditService.GenesisHash;
        for (var i = 1; i <= 3; i++)
        {
            var e = new AiccAuditEntry
            {
                Id = $"e{i}", Seq = i, Actor = "sa", ActorName = "Super Admin", ActorRole = AiccActor.RoleSuperAdmin, Action = "version.approved", EntityKind = "asset_version",
                EntityId = "v1", AfterJson = "{\"n\":" + i + "}", OccurredAt = new DateTimeOffset(2026, 11, 12, 9, 0, i, TimeSpan.Zero), PrevHash = prev,
            };
            e.Hash = AiccAuditService.ComputeHash(e);
            prev = e.Hash;
            chain.Add(e);
        }

        bool Intact(IReadOnlyList<AiccAuditEntry> entries)
        {
            var expected = AiccAuditService.GenesisHash;
            foreach (var e in entries)
            {
                if (e.PrevHash != expected || e.Hash != AiccAuditService.ComputeHash(e)) return false;
                expected = e.Hash;
            }

            return true;
        }

        Check("Audit chain", "An untouched chain verifies", Intact(chain), "3 entries");
        chain[1].AfterJson = "{\"n\":999}";
        Check("Audit chain", "Editing one entry breaks the chain", !Intact(chain), "tamper detected");
        var removed = new List<AiccAuditEntry> { chain[0], chain[2] };
        Check("Audit chain", "Removing an entry breaks the chain", !Intact(removed), "gap detected");

        // Content hash binding and code validators (QA-01, QA-02)
        Check("Content hash", "One changed character changes the hash an approval is bound to",
            AiccHash.Sha256Hex("{\"a\":\"x\"}") != AiccHash.Sha256Hex("{\"a\":\"y\"}"), "approval cannot be moved to edited text");
        Check("Validators", "Empty content is a critical schema failure", AiccCodeValidators.Schema("{}").Any(i => i.Severity == AiccSeverities.Critical), "nothing to review");
        Check("Validators", "Placeholder text is found", AiccCodeValidators.Code("{\"intro\":\"TODO write the introduction\"}").Any(i => i.Anchor == "intro"), "TODO flagged");
        Check("Validators", "A duplicated identifier is found", AiccCodeValidators.Code("{\"items\":[{\"id\":\"s1\"},{\"id\":\"s1\"}]}").Any(i => i.Category == "inconsistency"), "s1 twice");
        Check("Validators", "Clean content raises nothing", AiccCodeValidators.Code("{\"items\":[{\"id\":\"s1\",\"text\":\"Fine.\"},{\"id\":\"s2\"}]}").Count == 0, "no issue");

        // Spend rules (owner audit round 2, item 6): the guard's pure decision on fixed numbers; nothing is spent or written
        // Arguments: estimate, spent today, spent this month, daily cap, monthly cap, job spent, job cap, confirm-above, confirmed.
        Check("Spend rules", "Under every limit the action is allowed",
            AiccSpendDecision.Decide(1m, 5m, 50m, 20m, 200m, 1m, 10m, 5m, false) == AiccSpendVerdict.Allow, "$1 with $5 of $20 today, $50 of $200 this month: allowed");
        Check("Spend rules", "The daily limit refuses an action that would pass it",
            AiccSpendDecision.Decide(6m, 15m, 50m, 20m, 200m, 0m, 0m, 100m, null) == AiccSpendVerdict.RefuseDaily, "$15 + $6 > $20 daily: refused");
        Check("Spend rules", "The monthly limit refuses an action that would pass it",
            AiccSpendDecision.Decide(6m, 0m, 195m, 20m, 200m, 0m, 0m, 100m, null) == AiccSpendVerdict.RefuseMonthly, "$195 + $6 > $200 monthly: refused");
        Check("Spend rules", "A job stops at its own spend cap",
            AiccSpendDecision.Decide(0m, 0m, 0m, 0m, 0m, 10m, 10m, 0m, null) == AiccSpendVerdict.StopJobCap, "$10 recorded of a $10 job cap: stopped");
        Check("Spend rules", "Above the confirmation limit, an unconfirmed action asks first",
            AiccSpendDecision.Decide(8m, 0m, 0m, 0m, 0m, 0m, 0m, 5m, false) == AiccSpendVerdict.AskConfirm, "$8 above the $5 limit, not confirmed: asks");
        Check("Spend rules", "Above the confirmation limit, a confirmed action goes ahead",
            AiccSpendDecision.Decide(8m, 0m, 0m, 0m, 0m, 0m, 0m, 5m, true) == AiccSpendVerdict.Allow, "$8 above the $5 limit, confirmed: allowed");
        Check("Spend rules", "A reviewer's fallback without approval is withheld",
            !AiccSpendDecision.FallbackAllowed(approvedByPerson: false, approvalRequired: true)
            && AiccSpendDecision.FallbackAllowed(approvedByPerson: true, approvalRequired: true), "not approved: withheld; approved: allowed");
        Check("Spend rules", "Only a real limit refusal stops a job for budget",
            AiccSpendGuard.IsCapRefusal("Refused by the daily spend limit: 20.00 USD is already recorded today") && !AiccSpendGuard.IsCapRefusal("The provider answered HTTP 529 (overloaded)."),
            "a provider failure keeps its own reason");

        // Bulk upload and batch review (owner feature request, 8 Dec 2026)
        var none = new HashSet<string>(StringComparer.Ordinal);
        var split = AiccBulkService.SplitFile("cards.json", "[{\"profession\":\"medicine\"},{\"profession\":\"nursing\"},7]"u8.ToArray());
        Check("Bulk", "One file with an array becomes one item per entry; a non-object entry fails alone",
            split.Count == 3 && split[0].Raw is not null && split[1].Raw is not null && split[2].Error is not null, "3 entries: 2 items, 1 failed");
        Check("Bulk", "Broken JSON and a non-JSON file are reported, never thrown",
            AiccBulkService.SplitFile("bad.json", "{\"profession\":"u8.ToArray()).Single().Error is not null
            && AiccBulkService.SplitFile("card.docx", [1, 2, 3]).Single().Error is not null, "both reported as failed items");
        Check("Bulk", "A review that failed for a technical reason is retryable; one blocked by findings needs corrections",
            AiccBulkService.StageOf(AiccSkills.Writing, AiccAssetStatuses.Blocked, "failed", "time-out", false, 0, none) is (AiccBulkStages.Failed, _, true)
            && AiccBulkService.StageOf(AiccSkills.Writing, AiccAssetStatuses.Blocked, "completed", null, false, 2, none) is (AiccBulkStages.RequiresCorrections, _, false),
            "failed run => retry; completed with findings => corrections");
        Check("Bulk", "A routine reviewed Speaking card is ready for approval without a dialogue test; only a card whose checks flag a disclosure or behaviour risk needs the test (owner handoff, 19 Dec 2026)",
            AiccBulkService.StageOf(AiccSkills.Speaking, AiccAssetStatuses.Pass, "completed", null, false, 0, none).Stage == AiccBulkStages.Passed
            && AiccBulkService.StageOf(AiccSkills.Speaking, AiccAssetStatuses.Pass, "completed", null, false, 0, none, flaggedRisk: true).Stage == AiccBulkStages.ReadyForTesting
            && AiccBulkService.StageOf(AiccSkills.Speaking, AiccAssetStatuses.Pass, "completed", null, false, 0,
                new HashSet<string>([Speaking.AiccSp.DocCardTest]), flaggedRisk: true).Stage == AiccBulkStages.Passed
            && AiccBulkService.StageOf(AiccSkills.Writing, AiccAssetStatuses.Pass, "completed", null, false, 0, none).Stage == AiccBulkStages.Passed,
            "routine reviewed card => passed; flagged disclosure/behaviour risk => dialogue test needed; Writing passed at once");
        Check("Release rules", "A disclosure or behaviour finding requires the dialogue test; routine prompt, style or wording comments do not",
            Speaking.AiccSpTestingPolicy.DialogueTestRequired(new Speaking.AiccSpTestingPolicy.FindingFlag[] { new("low", "other", "interlocutorCard.prompts", "The platform card has three cue prompts and every prompt is kept as a roleplayer task.") }).Count == 0
            && Speaking.AiccSpTestingPolicy.DialogueTestRequired(new Speaking.AiccSpTestingPolicy.FindingFlag[] { new("low", "language", "[interlocutorCard.background]", "impersonal phrasing is awkward") }).Count == 0
            && Speaking.AiccSpTestingPolicy.DialogueTestRequired(new Speaking.AiccSpTestingPolicy.FindingFlag[] { new("low", AiccFindingCategories.HiddenFactLeak, "candidateCard.tasks[0].text", "a keyword of hidden fact f1 appears") }).Count == 1
            && Speaking.AiccSpTestingPolicy.DialogueTestRequired(new Speaking.AiccSpTestingPolicy.FindingFlag[] { new("high", "inconsistency", "hiddenFacts[0].disclosure", "the disclosure rule contradicts the script") }).Count == 1
            && Speaking.AiccSpTestingPolicy.DialogueTestRequired(new Speaking.AiccSpTestingPolicy.FindingFlag[] { new("high", "rule_violation", "behaviour.examMode.noCoaching", "Exam Mode must forbid coaching") }).Count == 1,
            "routine prompt wording => optional; hidden-fact leak, disclosure-rule or behaviour risk => required");
        Check("Release rules", "Writing wording suggestions alone never block clean approval; a material finding or degraded review does",
            AiccWrWordingPolicy.WordingOnlyCleanApproval(AiccAssetStatuses.NeedsRevision, true, false, new (string Severity, string Category, string Explanation)[] { ("medium", "house_style", "contraction") })
            && AiccWrWordingPolicy.WordingOnlyCleanApproval(AiccAssetStatuses.NeedsRevision, true, false, new (string Severity, string Category, string Explanation)[] { ("medium", "language", "American spelling") })
            && !AiccWrWordingPolicy.WordingOnlyCleanApproval(AiccAssetStatuses.NeedsRevision, true, false, new (string Severity, string Category, string Explanation)[] { ("medium", "inconsistency", "medicine start date invented") })
            && !AiccWrWordingPolicy.WordingOnlyCleanApproval(AiccAssetStatuses.Blocked, true, true, new (string Severity, string Category, string Explanation)[] { ("low", "house_style", "style note") })
            && !AiccWrWordingPolicy.WordingOnlyCleanApproval(AiccAssetStatuses.NeedsRevision, true, false, Array.Empty<(string Severity, string Category, string Explanation)>()),
            "wording only => clean approval; material/degraded/empty => held");
        Check("Release rules", "A new Writing Factory task is created for Computer only outside Medicine and Nursing; Medicine and Nursing may use both modes",
            Writing.AiccWrModePolicy.ForProfession("dentistry") == "computer" && Writing.AiccWrModePolicy.ForProfession("occupational-therapy") == "computer"
            && Writing.AiccWrModePolicy.ForProfession("medicine") == "both" && Writing.AiccWrModePolicy.ForProfession("nursing") == "both",
            "allied professions computer-only; Medicine/Nursing both");
        var spExcluded = new HashSet<string>(["Medicine", "Nursing"], StringComparer.OrdinalIgnoreCase);
        var spSince = new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero);
        Check("Release rules", "The Speaking Library release lists the Library import set only: older Factory assets and Medicine/Nursing stay out",
            Speaking.AiccSpLibraryPolicy.InLibrarySource("Dentistry", spSince, spSince, spExcluded)
            && !Speaking.AiccSpLibraryPolicy.InLibrarySource("Medicine", spSince.AddDays(2), spSince, spExcluded)
            && !Speaking.AiccSpLibraryPolicy.InLibrarySource("Dentistry", spSince.AddDays(-1), spSince, spExcluded),
            "10 allied professions since 2026-12-08 in; Medicine/Nursing and earlier assets out");
        Check("Bulk", "Queued and running reviews are shown apart",
            AiccBulkService.StageOf(AiccSkills.Writing, AiccAssetStatuses.InReview, "queued", null, false, 0, none).Stage == AiccBulkStages.Queued
            && AiccBulkService.StageOf(AiccSkills.Writing, AiccAssetStatuses.InReview, "running", null, false, 0, none).Stage == AiccBulkStages.Reviewing,
            "queued / reviewing");
        Check("Bulk", "A converted line that is not word for word in the uploaded document is listed; bullets, case and spacing are not differences",
            AiccBulkConvert.NotInSource("- Mr John Smith, 54\n  BP 140/90 mmHg", ["mr john smith 54", "BP 140/90  mmHg"]).Count == 0
            && AiccBulkConvert.NotInSource("BP 140/90 mmHg", ["BP 150/90 mmHg"]).Count == 1
            && AiccBulkConvert.IsDocument("notes.DOCX") && !AiccBulkConvert.IsDocument("card.json"), "copied lines kept; a changed value is caught");

        // Review restart recovery (final engineer handoff, 10 Dec 2026): the real settle-once / fail-closed rule, no database, no provider
        Check("Review recovery", "A saved provider answer is used again after a restart: the call is settled once, never charged twice",
            AiccReviewRecovery.Decide([("ok", true)]) == AiccCallSettlement.UseStored
            && AiccReviewRecovery.Decide([("interrupted", false), ("ok", true)]) == AiccCallSettlement.UseStored, "answer on file => use it");
        Check("Review recovery", "A call interrupted before its answer was saved fails closed: no automatic second call",
            AiccReviewRecovery.Decide([("interrupted", false)]) == AiccCallSettlement.FailClosed, "interrupted, nothing saved => stop and say why");
        Check("Review recovery", "A call that ended in a recorded error, or never started, may be made",
            AiccReviewRecovery.Decide([("error", false)]) == AiccCallSettlement.CallProvider
            && AiccReviewRecovery.Decide([("ok", false)]) == AiccCallSettlement.CallProvider
            && AiccReviewRecovery.Decide([]) == AiccCallSettlement.CallProvider, "error / empty answer / nothing on file => call");
        Check("Review recovery", "The model match accepts a dated form of the asked model and nothing else",
            AiccReviewRecovery.SameModel("claude-opus-5-5-20261001", "claude-opus-5-5") && AiccReviewRecovery.SameModel("GPT-6.1-sol", "gpt-6.1-sol")
            && !AiccReviewRecovery.SameModel("claude-sonnet-5-5", "claude-opus-5-5"), "same model reused; another model is a different call");

        var voiceLeg = new Speaking.AiccSpVoiceLeg("openai", "gpt-live-1.1", "https://api.openai.com/v1/realtime", "vesper", DateTimeOffset.UnixEpoch);
        var voiceUsage = new Speaking.AiccSpVoiceUsage("openai", "gpt-live-1.1", "gpt-live-1.1", "vesper", "session.created", "final", 4, 10, 10, 0, 5, 5, 61.2, null);
        Check("Review recovery", "A learner voice session lists exactly what the provider and the server did not record (model echo, voice echo, billed seconds, endpoint)",
            Speaking.AiccSpVoiceTelemetry.MissingFor([voiceLeg], [voiceUsage]).Count == 0
            && Speaking.AiccSpVoiceTelemetry.MissingFor([voiceLeg with { EndpointHost = null }], [voiceUsage with { ProviderModel = null, ProviderVoice = null, BilledSeconds = 0 }]).Count == 4
            && Speaking.AiccSpVoiceTelemetry.MissingFor([], []).Count == 2, "complete => none; four gaps named; nothing at all => two");

        FinalFixRows(Check);
        Speaking.AiccSpFinalFixesSelfCheck.Run(Check);
        Writing.AiccWrAssessSelfCheck.Run(Check);
        ReadingFactory.AiccRdSelfCheck.Run(Check);
        Writing.AiccWrQaFixesSelfCheck.Rows(Check);

        var failed = cases.Count(c => !c.Ok);
        return new AiccSelfCheckReport(DateTimeOffset.UtcNow, cases.Count, cases.Count - failed, failed, cases);
    }
}
