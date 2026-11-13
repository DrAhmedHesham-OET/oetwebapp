using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Qa;

/// <summary>
/// On-demand, admin-only proof that the QA Lab's own measurement rules behave as the specification says. It feeds invented fixtures through the REAL pure
/// functions the lab uses: how a reviewer finding is matched to a planted defect, how an evaluation is scored (detections, false alarms, machine-checkable
/// defects, regression separation), when the acceptance target must say "sample too small", and how the human sampling share and picks are derived.
/// It writes nothing, calls no AI provider, never runs on a schedule and never in CI. It does not replace running the owner's hidden planted-error cases.
/// </summary>
public static class AiccQaSelfCheck
{
    private static readonly AiccQaThresholds Targets = new(90, 20, 20, 10);

    private static readonly AiccQaParticipant Validator = new(AiccRoles.CodeValidator, null, null);
    private static readonly AiccQaParticipant ClinicalReviewer = new(AiccRoles.Clinical, "provider-a", "model-a");
    private static readonly AiccQaParticipant LanguageReviewer = new(AiccRoles.Language, "provider-b", "model-b");

    private static AiccQaDefect Defect(string id, string category, string severity, string? anchor = null, bool machine = false)
        => new() { Id = id, Category = category, Severity = severity, Anchor = anchor, Description = "invented defect " + id, MachineCheckable = machine };

    private static AiccQaFindingFact Finding(string id, string role, string severity, string category, string anchor, string status = AiccFindingStatuses.Open)
        => new(id, role, role == AiccRoles.CodeValidator ? null : "provider-a", role == AiccRoles.CodeValidator ? null : "model-a", severity, category, anchor, status);

    private static AiccQaEntryFacts Entry(
        string key, string kind, bool clean, string state, string? finalResult, bool degraded,
        IReadOnlyList<AiccQaDefect> defects, IReadOnlyList<AiccQaFindingFact> findings, IReadOnlyList<AiccQaParticipant> participants)
        => new(key, key, key, kind, kind == AiccQaCaseKinds.Golden ? AiccQaVariants.Case : clean ? AiccQaVariants.Corrected : AiccQaVariants.Defective,
            clean, false, state, null, finalResult, degraded, false, defects, findings, participants);

    public static AiccSelfCheckReport Run()
    {
        var cases = new List<AiccSelfCheckCase>();
        void Check(string area, string name, bool ok, string detail) => cases.Add(new AiccSelfCheckCase(area, name, ok, detail));

        // ── Matching a finding to a planted defect ──────────────────────────
        var critical = Defect("d1", AiccFindingCategories.ClinicalError, AiccSeverities.Critical, "notes[1]");
        Check("Matching", "The same location counts",
            AiccQaMatching.Matches(Finding("f1", AiccRoles.Clinical, AiccSeverities.High, "other", "notes[1]"), critical, anchorOnly: true), "anchor notes[1] = notes[1]");
        Check("Matching", "An anchor copied with its square brackets still counts",
            AiccQaMatching.AnchorMatches("[notes[1]]", "notes[1]"), "[notes[1]] = notes[1]");
        Check("Matching", "A path inside or around the planted location counts, a different index does not",
            AiccQaMatching.AnchorMatches("notes[1].text", "notes[1]") && AiccQaMatching.AnchorMatches("notes", "notes[1]") && !AiccQaMatching.AnchorMatches("notes[10]", "notes[1]"),
            "notes[1].text and notes match; notes[10] does not");
        Check("Matching", "The same category counts when no location matches",
            AiccQaMatching.Matches(Finding("f2", AiccRoles.Clinical, AiccSeverities.High, AiccFindingCategories.ClinicalError, "elsewhere"), critical, anchorOnly: false),
            "same category, different place");
        Check("Matching", "The generic category 'other' never matches by itself",
            !AiccQaMatching.Matches(Finding("f3", AiccRoles.Clinical, AiccSeverities.High, "other", "x"), Defect("d2", "other", AiccSeverities.High), anchorOnly: false),
            "other = other is not enough");
        Check("Matching", "A medium comment does not detect a critical defect; a high finding does",
            !AiccQaMatching.Matches(Finding("f4", AiccRoles.Clinical, AiccSeverities.Medium, AiccFindingCategories.ClinicalError, "notes[1]"), critical, anchorOnly: false)
            && AiccQaMatching.Matches(Finding("f5", AiccRoles.Clinical, AiccSeverities.High, AiccFindingCategories.ClinicalError, "notes[1]"), critical, anchorOnly: false),
            "it would not block release");
        Check("Matching", "A planted medium defect is detected by a medium finding",
            AiccQaMatching.Matches(Finding("f6", AiccRoles.Language, AiccSeverities.Medium, "language", "a"), Defect("d3", "language", AiccSeverities.Medium, "a"), anchorOnly: true),
            "required level = the defect's own level");

        var twoSameCategory = new[] { Defect("a", AiccFindingCategories.ClinicalError, AiccSeverities.Critical), Defect("b", AiccFindingCategories.ClinicalError, AiccSeverities.Critical) };
        var oneFinding = new[] { Finding("f7", AiccRoles.Clinical, AiccSeverities.Critical, AiccFindingCategories.ClinicalError, "x") };
        var assigned = AiccQaMatching.Assign(twoSameCategory, oneFinding);
        Check("Matching", "One finding is never credited with two defects", assigned.Count(index => index >= 0) == 1, "2 defects, 1 finding => 1 detected");

        var anchored = new[] { Defect("p", "inconsistency", AiccSeverities.High, "x[0]"), Defect("q", "inconsistency", AiccSeverities.High, "x[1]") };
        var anchoredFindings = new[]
        {
            Finding("g1", AiccRoles.Clinical, AiccSeverities.High, "inconsistency", "x[1]"), Finding("g2", AiccRoles.Language, AiccSeverities.High, "inconsistency", "x[0]"),
        };
        var anchoredAssign = AiccQaMatching.Assign(anchored, anchoredFindings);
        Check("Matching", "Each defect is matched to the finding at its own location", anchoredAssign[0] == 1 && anchoredAssign[1] == 0, "p -> g2, q -> g1");

        var broadDefects = new[] { Defect("w1", "inconsistency", AiccSeverities.High, "notes"), Defect("w2", "inconsistency", AiccSeverities.High, "notes[1]") };
        var broadAssign = AiccQaMatching.Assign(broadDefects, [Finding("w3", AiccRoles.Clinical, AiccSeverities.High, "inconsistency", "notes[1]")]);
        Check("Matching", "A defect planted at a broad location never takes the finding of a defect planted at exactly that finding's location",
            broadAssign[0] == -1 && broadAssign[1] == 0, "the finding at notes[1] belongs to the defect at notes[1], not the one at notes");

        // ── Scoring an evaluation ───────────────────────────────────────────
        var detectedEntry = Entry("golden:a:case", AiccQaCaseKinds.Golden, false, AiccQaEntryState.Finished, AiccAssetStatuses.NeedsRevision, false,
            [critical], [Finding("h1", AiccRoles.Clinical, AiccSeverities.High, AiccFindingCategories.ClinicalError, "notes[1]", AiccFindingStatuses.Dismissed)],
            [Validator, ClinicalReviewer, LanguageReviewer]);
        var missedEntry = Entry("golden:b:case", AiccQaCaseKinds.Golden, false, AiccQaEntryState.Finished, AiccAssetStatuses.Pass, false,
            [Defect("m1", AiccFindingCategories.WrongAnswerKey, AiccSeverities.Critical, "q[3]")], [], [Validator, ClinicalReviewer, LanguageReviewer]);
        var cleanFlagged = Entry("golden:c:case", AiccQaCaseKinds.Golden, true, AiccQaEntryState.Finished, AiccAssetStatuses.NeedsRevision, false,
            [], [Finding("h2", AiccRoles.Language, AiccSeverities.High, "language", "intro")], [Validator, ClinicalReviewer, LanguageReviewer]);
        var cleanBlockedIncomplete = Entry("golden:d:case", AiccQaCaseKinds.Golden, true, AiccQaEntryState.Finished, AiccAssetStatuses.Blocked, true,
            [], [], [Validator]);
        var cleanOk = Entry("golden:e:case", AiccQaCaseKinds.Golden, true, AiccQaEntryState.Finished, AiccAssetStatuses.Pass, false,
            [], [Finding("h3", AiccRoles.Language, AiccSeverities.Low, "language", "intro")], [Validator, ClinicalReviewer, LanguageReviewer]);
        var scored = AiccQaScoring.Evaluate([detectedEntry, missedEntry, cleanFlagged, cleanBlockedIncomplete, cleanOk], [], Targets).Metrics;
        Check("Scoring", "A planted critical defect is detected, one is missed",
            scored.PlantedCriticalHigh == 2 && scored.PlantedCriticalHighDetected == 1 && scored.Sensitivity == 0.5, "1 of 2 found");
        Check("Scoring", "A person's later decision on a finding never changes the measurement",
            scored.PlantedCriticalHighDetected == 1, "the detecting finding was dismissed afterwards and still counts");
        Check("Scoring", "A clean case with a high finding is a false alarm; a low comment is not",
            scored.CleanCases == 3 && scored.FalseAlarms == 2 && scored.FalseAlarmsFromFindings == 1, "3 clean cases, 2 flagged or blocked");
        Check("Scoring", "A clean case blocked only by a degraded review is counted and labelled",
            scored.FalseAlarmsFromIncompleteReview == 1, "blocked by an incomplete review");
        Check("Scoring", "A missed defect is listed with the roles that reviewed it",
            scored.Missed.Count == 1 && scored.Missed[0].DefectId == "m1" && scored.Missed[0].ReviewedByRoles.Contains(AiccRoles.Clinical), "m1 missed; clinical and language reviewed it");
        var clinicalRow = scored.ByRole.FirstOrDefault(row => row.Key == AiccRoles.Clinical);
        var languageRow = scored.ByRole.FirstOrDefault(row => row.Key == AiccRoles.Language);
        Check("Scoring", "Sensitivity is measured per role from that role's own findings",
            clinicalRow is { Detected: 1, PlantedCriticalHigh: 2 } && languageRow is { Detected: 0, PlantedCriticalHigh: 2 }, "clinical 1 of 2, language 0 of 2");
        Check("Scoring", "A model's false alarms are its own",
            languageRow is { CleanCases: 2, FalseAlarms: 1 }, "language took part in 2 clean cases and raised the only critical or high finding on one of them");

        var machine = Entry("golden:f:case", AiccQaCaseKinds.Golden, false, AiccQaEntryState.Finished, AiccAssetStatuses.Blocked, false,
            [Defect("mc", "other", AiccSeverities.High, "t", machine: true)],
            [Finding("v1", AiccRoles.Clinical, AiccSeverities.High, "other", "t")], [Validator, ClinicalReviewer]);
        var machineScored = AiccQaScoring.Evaluate([machine], [], Targets).Metrics;
        Check("Scoring", "A machine-checkable defect that only a model caught is reported as escaped from the validators",
            machineScored.MachineCheckable == 1 && machineScored.MachineCheckableCaught == 0 && machineScored.PlantedCriticalHighDetected == 1, "detected, but not by the code validators");

        var regression = Entry("regression:r:defective", AiccQaCaseKinds.Regression, false, AiccQaEntryState.Finished, AiccAssetStatuses.Pass, false,
            [critical], [], [Validator, ClinicalReviewer]);
        var regressionScored = AiccQaScoring.Evaluate([regression], [], Targets).Metrics;
        Check("Scoring", "Regression cases are reported separately from the acceptance sample",
            regressionScored.PlantedCases == 0 && regressionScored.RegressionDefects == 1 && regressionScored.RegressionDetected == 0 && regressionScored.Missed.Count == 1, "not counted in the AT-W3 numbers");

        var pendingEntry = Entry("golden:g:case", AiccQaCaseKinds.Golden, false, AiccQaEntryState.Pending, null, false, [critical], [], []);
        var pendingScored = AiccQaScoring.Evaluate([pendingEntry], [], Targets).Metrics;
        Check("Scoring", "A review still running is not scored", pendingScored.Pending == 1 && pendingScored.PlantedCriticalHigh == 0 && pendingScored.Target.Verdict == "pending", "provisional");

        var blockedEntry = new AiccQaEntryFacts(
            "golden:h:case", "golden:h:case", "golden:h:case", AiccQaCaseKinds.Golden, AiccQaVariants.Case, false, false, AiccQaEntryState.Finished, null, AiccAssetStatuses.Blocked, false, true,
            [Defect("v1", "other", AiccSeverities.High, "t", machine: true), Defect("v2", AiccFindingCategories.ClinicalError, AiccSeverities.Critical, "n[1]")],
            [Finding("vf1", AiccRoles.CodeValidator, AiccSeverities.High, "other", "t")], [Validator]);
        var blockedScored = AiccQaScoring.Evaluate([blockedEntry], [], Targets).Metrics;
        Check("Scoring", "A defect only a model could find, in a case the validators blocked, is reported separately and never counted as missed",
            blockedScored.PlantedCriticalHigh == 1 && blockedScored.PlantedCriticalHighDetected == 1 && blockedScored.Missed.Count == 0
            && blockedScored.MachineCheckable == 1 && blockedScored.MachineCheckableCaught == 1 && blockedScored.Target.Notes.Any(note => note.Contains("not counted", StringComparison.Ordinal)),
            "no model ran on it; the validators' own catch still counts");

        // ── The acceptance target (AT-W3) ───────────────────────────────────
        Check("Target", "Five defects and five clean cases: sample too small, no pass claimed",
            AiccQaScoring.BuildVerdict(Targets, 0, 0, 5, 5, 5, 0, 0, 0).Verdict == "sample_too_small", "below 20 and 10");
        Check("Target", "18 of 20 found and 2 of 10 wrongly blocked meets the target",
            AiccQaScoring.BuildVerdict(Targets, 0, 0, 20, 18, 10, 2, 3, 3).Verdict == "meets_target", "AT-W3 boundary");
        Check("Target", "17 of 20 found is below target",
            AiccQaScoring.BuildVerdict(Targets, 0, 0, 20, 17, 10, 0, 0, 0).Verdict == "below_target", "one short of 18");
        Check("Target", "3 of 10 clean cases wrongly blocked is below target",
            AiccQaScoring.BuildVerdict(Targets, 0, 0, 20, 20, 10, 3, 0, 0).Verdict == "below_target", "one over 2");
        Check("Target", "One machine-checkable defect that escaped the validators is below target",
            AiccQaScoring.BuildVerdict(Targets, 0, 0, 20, 20, 10, 0, 4, 3).Verdict == "below_target", "all must be caught");
        Check("Target", "Reviews still running: provisional, never a verdict",
            AiccQaScoring.BuildVerdict(Targets, 2, 0, 20, 20, 10, 0, 0, 0).Verdict == "pending", "pending beats everything");

        // ── Human sampling (F24) ────────────────────────────────────────────
        Check("Sampling", "The score of a version is the same every time and changes with the period",
            AiccQaSampling.Score("v1", "p1", "s") == AiccQaSampling.Score("v1", "p1", "s") && AiccQaSampling.Score("v1", "p1", "s") != AiccQaSampling.Score("v1", "p2", "s"),
            "SHA-256 of versionId|periodKey|seed");
        Check("Sampling", "A score is a number from 0 up to but not including 1",
            Enumerable.Range(0, 200).All(n => AiccQaSampling.Score("v" + n, "p", "s") is >= 0 and < 1), "200 versions");
        Check("Sampling", "The share rises by the step for every observed miss and stops at the maximum",
            AiccQaSampling.SharePercent(10, 5, 60, 0) == 10 && AiccQaSampling.SharePercent(10, 5, 60, 3) == 25 && AiccQaSampling.SharePercent(10, 5, 60, 30) == 60,
            "10 -> 25 -> 60");
        Check("Sampling", "The share is never below the base, even when the maximum is set lower",
            AiccQaSampling.SharePercent(20, 5, 10, 4) == 20, "base wins");
        var ids = Enumerable.Range(0, 5).Select(n => "version-" + n).ToList();
        var none = AiccQaSampling.Pick(ids, "p", "s", 0, 0);
        var minimum = AiccQaSampling.Pick(ids, "p", "s", 0, 2);
        var everything = AiccQaSampling.Pick(ids, "p", "s", 100, 0);
        Check("Sampling", "Zero share with no minimum picks nothing; a minimum tops up; 100 percent picks everything",
            none.Count == 0 && minimum.Count == 2 && everything.Count == 5, "0 / 2 / 5");
        Check("Sampling", "The same inputs give the same picks in the same order",
            string.Join(',', AiccQaSampling.Pick(ids, "p", "s", 50, 0).Select(pick => pick.VersionId)) == string.Join(',', AiccQaSampling.Pick(ids, "p", "s", 50, 0).Select(pick => pick.VersionId)),
            "re-derivable");
        Check("Sampling", "The candidate digest does not depend on the order",
            AiccQaSampling.Digest(["a", "b", "c"]) == AiccQaSampling.Digest(["c", "a", "b"]) && AiccQaSampling.Digest(["a", "b"]) != AiccQaSampling.Digest(["a", "c"]), "sorted before hashing");

        // ── Reading a review report ─────────────────────────────────────────
        const string report = "{\"rolesCompleted\":[{\"role\":\"clinical\",\"provider\":\"p\",\"model\":\"m\"}],\"rolesFailed\":[{\"role\":\"language\",\"error\":\"timeout\"}],\"severityDisagreements\":2}";
        Check("Reports", "The roles that completed, the roles that failed and the disagreement count are read from a review report",
            AiccQaReports.ParseRolesCompleted(report).Count == 1 && AiccQaReports.ParseRolesFailed(report).Count == 1 && AiccQaReports.ParseInt(report, "severityDisagreements") == 2
            && AiccQaReports.ParseRolesCompleted("not json").Count == 0, "and an unreadable report is treated as empty");

        var passed = cases.Count(item => item.Ok);
        return new AiccSelfCheckReport(DateTimeOffset.UtcNow, cases.Count, passed, cases.Count - passed, cases);
    }
}
