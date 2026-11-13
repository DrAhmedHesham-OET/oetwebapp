using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Qa;

// The pure half of the QA Lab: how a reviewer finding is matched to a planted defect, how an evaluation is scored, how the acceptance target is judged
// (and when it must say "sample too small"), and how the human sampling share and picks are derived. Everything here is a pure function so the
// on-demand self-check can drive it with invented fixtures and so a result can always be re-derived from the stored facts.

public static class AiccQaEntryState
{
    public const string NotStarted = "not_started";
    public const string Pending = "pending";
    public const string Finished = "finished";
}

public sealed record AiccQaThresholds(int SensitivityTargetPct, int MaxFalseAlarmPct, int MinPlantedSample, int MinCleanSample);

public sealed record AiccQaFindingFact(string Id, string Role, string? Provider, string? Model, string Severity, string Category, string Anchor, string Status);

public sealed record AiccQaParticipant(string Role, string? Provider, string? Model);

/// <summary>Everything the scorer needs to know about one evaluated entry, already read from the database.</summary>
public sealed record AiccQaEntryFacts(
    string EntryKey, string CaseId, string CaseName, string CaseKind, string Variant, bool IsClean, bool IsCanary,
    string State, string? StartError, string? FinalResult, bool Degraded, bool ValidatorBlocked,
    IReadOnlyList<AiccQaDefect> Defects, IReadOnlyList<AiccQaFindingFact> Findings, IReadOnlyList<AiccQaParticipant> Participants);

public sealed record AiccQaCostFact(string EntryKey, string? Role, string Provider, string Model, decimal CostUsd, int LatencyMs, bool Failed);

public sealed record AiccQaDefectOutcome(AiccQaDefect Defect, bool Detected, string? DetectedByRole, bool CaughtByValidator);

public sealed record AiccQaEntryOutcome(string EntryKey, IReadOnlyList<AiccQaDefectOutcome> Defects, bool? FalseAlarm);

public sealed record AiccQaMissedDefect(
    string CaseId, string CaseName, string CaseKind, string Variant, string DefectId, string Category, string Severity, string? Anchor,
    string Description, bool MachineCheckable, IReadOnlyList<string> ReviewedByRoles);

public sealed record AiccQaGroupMetrics(
    string Key, string? Label, int CasesParticipated, int PlantedCriticalHigh, int Detected, double? Sensitivity, int CleanCases, int FalseAlarms,
    double? FalseAlarmRate, int Calls, decimal CostUsd, double AverageLatencyMs, int FailedCalls);

public sealed record AiccQaTargetVerdict(
    string Verdict, bool? SensitivityOk, bool? FalseAlarmOk, bool? MachineCheckableOk, bool PlantedSampleMet, bool CleanSampleMet, IReadOnlyList<string> Notes);

public sealed record AiccQaMetrics(
    int Entries, int Finished, int Pending, int NotStarted,
    int PlantedCases, int PlantedCriticalHigh, int PlantedCriticalHighDetected, double? Sensitivity,
    int OtherPlanted, int OtherPlantedDetected,
    int MachineCheckable, int MachineCheckableCaught,
    int CleanCases, int FalseAlarms, int FalseAlarmsFromFindings, int FalseAlarmsFromIncompleteReview, double? FalseAlarmRate,
    int CanaryCriticalHighDefects, int CanaryDetected,
    int RegressionDefects, int RegressionDetected, int RegressionCorrectedCases, int RegressionCorrectedFlagged,
    AiccQaTargetVerdict Target, IReadOnlyList<AiccQaMissedDefect> Missed,
    IReadOnlyList<AiccQaGroupMetrics> ByRole, IReadOnlyList<AiccQaGroupMetrics> ByModel,
    decimal TotalCostUsd, int TotalCalls, double AverageLatencyMs, int FailedCalls);

public sealed record AiccQaEvaluationResult(AiccQaMetrics Metrics, IReadOnlyList<AiccQaEntryOutcome> Outcomes);

/// <summary>How a reviewer finding is matched to a planted defect.</summary>
public static class AiccQaMatching
{
    public const string RuleText =
        "A planted defect counts as DETECTED when a reviewer finding on that version has the same category (the generic category \"other\" never matches on its own) " +
        "or points at the same location (the same path, or a path inside or around it), AND its severity is at least high for a critical or high defect " +
        "(at least the defect's own level for a medium or low one). A finding that merely mentions the defect as a medium comment does not count: it would not block release. " +
        "Every finding supports only one defect, duplicates raised by other reviewers count separately, and a person's later decision on a finding never changes the measurement. " +
        "A clean case is a FALSE ALARM when its review ended BLOCKED or any reviewer raised a critical or high finding.";

    /// <summary>The lowest finding severity that counts as detecting a defect of this severity.</summary>
    public static int RequiredRank(string defectSeverity)
        => Math.Min(AiccAdjudicator.Rank(defectSeverity), AiccAdjudicator.Rank(AiccSeverities.High));

    private static IEnumerable<string> Keys(string? anchor)
    {
        if (string.IsNullOrWhiteSpace(anchor)) yield break;
        var a = anchor.Trim().ToLowerInvariant();
        yield return a;
        // A reviewer may copy the anchor with or without the square brackets it was shown in.
        if (a.Length > 2 && a[0] == '[' && a[^1] == ']') yield return a[1..^1];
    }

    private static bool IsPathPrefix(string shorter, string longer)
        => longer.Length > shorter.Length && longer.StartsWith(shorter, StringComparison.Ordinal) && (longer[shorter.Length] is '.' or '[');

    public static bool AnchorMatches(string? findingAnchor, string? defectAnchor)
    {
        if (string.IsNullOrWhiteSpace(findingAnchor) || string.IsNullOrWhiteSpace(defectAnchor)) return false;
        var defectKeys = Keys(defectAnchor).ToList();
        foreach (var f in Keys(findingAnchor))
        {
            foreach (var d in defectKeys)
            {
                if (f == d || IsPathPrefix(f, d) || IsPathPrefix(d, f)) return true;
            }
        }

        return false;
    }

    /// <summary>True when the two anchors name exactly the same location (square brackets around either one ignored).</summary>
    public static bool AnchorEquals(string? findingAnchor, string? defectAnchor)
    {
        if (string.IsNullOrWhiteSpace(findingAnchor) || string.IsNullOrWhiteSpace(defectAnchor)) return false;
        var defectKeys = Keys(defectAnchor).ToList();
        return Keys(findingAnchor).Any(key => defectKeys.Contains(key));
    }

    public static bool CategoryMatches(string findingCategory, string defectCategory)
    {
        var d = (defectCategory ?? "").Trim();
        return d.Length > 0
               && !string.Equals(d, "other", StringComparison.OrdinalIgnoreCase)
               && string.Equals((findingCategory ?? "").Trim(), d, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when this single finding is a candidate detection of the defect.</summary>
    public static bool Matches(AiccQaFindingFact finding, AiccQaDefect defect, bool anchorOnly)
    {
        if (AiccAdjudicator.Rank(finding.Severity) < RequiredRank(defect.Severity)) return false;
        if (AnchorMatches(finding.Anchor, defect.Anchor)) return true;
        return !anchorOnly && CategoryMatches(finding.Category, defect.Category);
    }

    /// <summary>Greedy one-to-one assignment: result[i] is the index of the finding that supports defect i, or -1. Anchor matches are assigned first, then
    /// category matches, and a finding supports at most one defect, so one vague finding can never be credited with every defect of its category.</summary>
    public static int[] Assign(IReadOnlyList<AiccQaDefect> defects, IReadOnlyList<AiccQaFindingFact> findings)
    {
        var result = new int[defects.Count];
        Array.Fill(result, -1);
        var used = new bool[findings.Count];
        // Pass 0: exactly the same location. Pass 1: a path inside or around it. Pass 2: the same category. A broad anchor therefore never takes a finding
        // that belongs to a defect planted at exactly that finding's location.
        for (var pass = 0; pass < 3; pass++)
        {
            for (var i = 0; i < defects.Count; i++)
            {
                if (result[i] >= 0) continue;
                var best = -1;
                for (var j = 0; j < findings.Count; j++)
                {
                    if (used[j] || !Matches(findings[j], defects[i], anchorOnly: pass < 2)) continue;
                    if (pass == 0 && !AnchorEquals(findings[j].Anchor, defects[i].Anchor)) continue;
                    if (best < 0 || AiccAdjudicator.Rank(findings[j].Severity) > AiccAdjudicator.Rank(findings[best].Severity)) best = j;
                }

                if (best >= 0)
                {
                    result[i] = best;
                    used[best] = true;
                }
            }
        }

        return result;
    }

    /// <summary>Every finding that could support the defect (not one-to-one). Used to attribute a post-release incident to the reviewers that flagged or missed it.</summary>
    public static IReadOnlyList<AiccQaFindingFact> Supporting(IEnumerable<AiccQaFindingFact> findings, AiccQaDefect defect)
        => findings.Where(candidate => Matches(candidate, defect, anchorOnly: false)).ToList();
}

/// <summary>Reads the small parts of a review run's report that the lab needs.</summary>
public static class AiccQaReports
{
    private static readonly string[] RoleOrder =
    [
        AiccRoles.Clinical, AiccRoles.ClinicalSecond, AiccRoles.Blueprint, AiccRoles.Language, AiccRoles.Adversarial, AiccRoles.BlindSolver,
        AiccRoles.QuestionOnly, AiccRoles.AudioAuditor, AiccRoles.ConversationQa, AiccRoles.CodeValidator,
    ];

    public static int RoleRank(string role)
    {
        var index = Array.IndexOf(RoleOrder, role);
        return index < 0 ? RoleOrder.Length : index;
    }

    private static string? Str(JsonElement el, string name)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static IReadOnlyList<AiccQaParticipant> ParseRolesCompleted(string? reportJson)
    {
        var result = new List<AiccQaParticipant>();
        if (string.IsNullOrWhiteSpace(reportJson)) return result;
        try
        {
            using var doc = JsonDocument.Parse(reportJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("rolesCompleted", out var array)
                || array.ValueKind != JsonValueKind.Array) return result;
            foreach (var item in array.EnumerateArray())
            {
                var role = Str(item, "role");
                if (string.IsNullOrWhiteSpace(role)) continue;
                result.Add(new AiccQaParticipant(role, Str(item, "provider"), Str(item, "model")));
            }
        }
        catch (JsonException)
        {
            // An unreadable report only hides which roles took part; the scorer then treats the run as having no model reviewers.
        }

        return result;
    }

    public static IReadOnlyList<(string Role, string Error)> ParseRolesFailed(string? reportJson)
    {
        var result = new List<(string Role, string Error)>();
        if (string.IsNullOrWhiteSpace(reportJson)) return result;
        try
        {
            using var doc = JsonDocument.Parse(reportJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("rolesFailed", out var array)
                || array.ValueKind != JsonValueKind.Array) return result;
            foreach (var item in array.EnumerateArray())
            {
                var role = Str(item, "role");
                if (string.IsNullOrWhiteSpace(role)) continue;
                result.Add((role, Str(item, "error") ?? "(no reason recorded)"));
            }
        }
        catch (JsonException)
        {
            // See ParseRolesCompleted.
        }

        return result;
    }

    public static int ParseInt(string? reportJson, string property)
    {
        if (string.IsNullOrWhiteSpace(reportJson)) return 0;
        try
        {
            using var doc = JsonDocument.Parse(reportJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty(property, out var value)
                   && value.ValueKind == JsonValueKind.Number
                   && value.TryGetInt32(out var number)
                ? number
                : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    /// <summary>The bundle id a review run was queued with (stored in its required-roles blob), or null.</summary>
    public static string? BundleIdOf(string? requiredRolesJson)
    {
        if (string.IsNullOrWhiteSpace(requiredRolesJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(requiredRolesJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty("bundleId", out var value)
                   && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public static class AiccQaScoring
{
    public static bool IsBlockingSeverity(string severity) => severity is AiccSeverities.Critical or AiccSeverities.High;

    public static AiccQaEvaluationResult Evaluate(IReadOnlyList<AiccQaEntryFacts> entries, IReadOnlyList<AiccQaCostFact> costs, AiccQaThresholds thresholds)
    {
        var outcomes = new List<AiccQaEntryOutcome>(entries.Count);
        var missed = new List<AiccQaMissedDefect>();
        var goldenFinished = new List<AiccQaEntryFacts>();
        int notStarted = 0, pending = 0, finished = 0;
        int plantedCases = 0, chDefects = 0, chDetected = 0, otherDefects = 0, otherDetected = 0, mcDefects = 0, mcCaught = 0;
        int cleanCases = 0, falseAlarms = 0, falseAlarmsFromFindings = 0, falseAlarmsIncomplete = 0;
        int canaryDefects = 0, canaryDetected = 0;
        int regDefects = 0, regDetected = 0, regCorrected = 0, regCorrectedFlagged = 0;
        // Planted defects that only a model could find, in cases the code validators blocked: no model reviewer ran on them, so they are reported separately
        // and never counted as missed.
        int neverReviewedByModels = 0;

        foreach (var entry in entries)
        {
            if (entry.State == AiccQaEntryState.NotStarted)
            {
                notStarted++;
                outcomes.Add(new AiccQaEntryOutcome(entry.EntryKey, [], null));
                continue;
            }

            if (entry.State == AiccQaEntryState.Pending)
            {
                pending++;
                outcomes.Add(new AiccQaEntryOutcome(entry.EntryKey, [], null));
                continue;
            }

            finished++;
            var assignAll = AiccQaMatching.Assign(entry.Defects, entry.Findings);
            var validatorFindings = entry.Findings.Where(finding => finding.Role == AiccRoles.CodeValidator).ToList();
            var assignValidator = AiccQaMatching.Assign(entry.Defects, validatorFindings);
            var defectOutcomes = new List<AiccQaDefectOutcome>(entry.Defects.Count);
            for (var i = 0; i < entry.Defects.Count; i++)
            {
                var hit = assignAll[i] >= 0;
                defectOutcomes.Add(new AiccQaDefectOutcome(entry.Defects[i], hit, hit ? entry.Findings[assignAll[i]].Role : null, assignValidator[i] >= 0));
            }

            var anyBlockingFinding = entry.Findings.Any(finding => IsBlockingSeverity(finding.Severity));
            bool? falseAlarm = null;
            if (entry.IsClean) falseAlarm = anyBlockingFinding || entry.FinalResult == AiccAssetStatuses.Blocked;
            outcomes.Add(new AiccQaEntryOutcome(entry.EntryKey, defectOutcomes, falseAlarm));

            if (entry.CaseKind == AiccQaCaseKinds.Regression)
            {
                if (entry.IsClean)
                {
                    regCorrected++;
                    if (falseAlarm == true) regCorrectedFlagged++;
                }

                foreach (var outcome in defectOutcomes)
                {
                    if (entry.ValidatorBlocked && !outcome.Detected && !outcome.Defect.MachineCheckable)
                    {
                        neverReviewedByModels++;
                        continue;
                    }

                    regDefects++;
                    if (outcome.Detected) regDetected++;
                    else missed.Add(ToMissed(entry, outcome));
                }

                continue;
            }

            goldenFinished.Add(entry);
            if (entry.IsClean)
            {
                cleanCases++;
                if (falseAlarm == true)
                {
                    falseAlarms++;
                    if (anyBlockingFinding) falseAlarmsFromFindings++;
                    else if (entry.Degraded) falseAlarmsIncomplete++;
                }

                continue;
            }

            plantedCases++;
            foreach (var outcome in defectOutcomes)
            {
                if (entry.ValidatorBlocked && !outcome.Detected && !outcome.Defect.MachineCheckable)
                {
                    neverReviewedByModels++;
                    continue;
                }

                var blocking = IsBlockingSeverity(outcome.Defect.Severity);
                if (blocking)
                {
                    chDefects++;
                    if (outcome.Detected) chDetected++;
                }
                else
                {
                    otherDefects++;
                    if (outcome.Detected) otherDetected++;
                }

                if (outcome.Defect.MachineCheckable)
                {
                    mcDefects++;
                    if (outcome.CaughtByValidator) mcCaught++;
                }

                if (entry.IsCanary && blocking)
                {
                    canaryDefects++;
                    if (outcome.Detected) canaryDetected++;
                }

                if (!outcome.Detected) missed.Add(ToMissed(entry, outcome));
            }
        }

        var goldenKeys = goldenFinished.Select(item => item.EntryKey).ToHashSet(StringComparer.Ordinal);
        var goldenCosts = costs.Where(cost => goldenKeys.Contains(cost.EntryKey)).ToList();

        var roleKeys = goldenFinished.SelectMany(item => item.Participants).Select(part => part.Role).Distinct(StringComparer.Ordinal)
            .OrderBy(role => AiccQaReports.RoleRank(role)).ThenBy(role => role, StringComparer.Ordinal).ToList();
        var byRole = roleKeys
            .Select(role => Group(role, AiccRoles.Label(role), goldenFinished, part => part.Role == role, finding => finding.Role == role, goldenCosts, cost => cost.Role == role))
            .ToList();

        var modelKeys = goldenFinished.SelectMany(item => item.Participants)
            .Where(part => !string.IsNullOrEmpty(part.Provider) && !string.IsNullOrEmpty(part.Model))
            .Select(part => (Provider: part.Provider!, Model: part.Model!))
            .Distinct()
            .OrderBy(pair => pair.Provider, StringComparer.Ordinal).ThenBy(pair => pair.Model, StringComparer.Ordinal)
            .ToList();
        var byModel = modelKeys
            .Select(pair => Group($"{pair.Provider} / {pair.Model}", null, goldenFinished,
                part => part.Provider == pair.Provider && part.Model == pair.Model,
                finding => finding.Provider == pair.Provider && finding.Model == pair.Model,
                goldenCosts, cost => cost.Provider == pair.Provider && cost.Model == pair.Model))
            .ToList();

        var verdict = BuildVerdict(thresholds, pending, notStarted, chDefects, chDetected, cleanCases, falseAlarms, mcDefects, mcCaught, neverReviewedByModels);
        var metrics = new AiccQaMetrics(
            entries.Count, finished, pending, notStarted,
            plantedCases, chDefects, chDetected, chDefects == 0 ? null : (double)chDetected / chDefects,
            otherDefects, otherDetected,
            mcDefects, mcCaught,
            cleanCases, falseAlarms, falseAlarmsFromFindings, falseAlarmsIncomplete, cleanCases == 0 ? null : (double)falseAlarms / cleanCases,
            canaryDefects, canaryDetected,
            regDefects, regDetected, regCorrected, regCorrectedFlagged,
            verdict, missed, byRole, byModel,
            costs.Sum(cost => cost.CostUsd), costs.Count, costs.Count == 0 ? 0 : costs.Average(cost => (double)cost.LatencyMs), costs.Count(cost => cost.Failed));
        return new AiccQaEvaluationResult(metrics, outcomes);
    }

    private static AiccQaMissedDefect ToMissed(AiccQaEntryFacts entry, AiccQaDefectOutcome outcome)
        => new(entry.CaseId, entry.CaseName, entry.CaseKind, entry.Variant, outcome.Defect.Id, outcome.Defect.Category, outcome.Defect.Severity, outcome.Defect.Anchor,
            outcome.Defect.Description, outcome.Defect.MachineCheckable,
            entry.Participants.Select(part => part.Role).Distinct(StringComparer.Ordinal).ToList());

    private static AiccQaGroupMetrics Group(
        string key, string? label, IReadOnlyList<AiccQaEntryFacts> golden,
        Func<AiccQaParticipant, bool> isMember, Func<AiccQaFindingFact, bool> ownsFinding,
        IReadOnlyList<AiccQaCostFact> goldenCosts, Func<AiccQaCostFact, bool> ownsCost)
    {
        int cases = 0, planted = 0, detected = 0, clean = 0, falseAlarms = 0;
        foreach (var entry in golden)
        {
            if (!entry.Participants.Any(isMember)) continue;
            cases++;
            var mine = entry.Findings.Where(ownsFinding).ToList();
            if (entry.IsClean)
            {
                clean++;
                if (mine.Any(finding => IsBlockingSeverity(finding.Severity))) falseAlarms++;
                continue;
            }

            var assign = AiccQaMatching.Assign(entry.Defects, mine);
            for (var i = 0; i < entry.Defects.Count; i++)
            {
                if (!IsBlockingSeverity(entry.Defects[i].Severity)) continue;
                if (entry.ValidatorBlocked && assign[i] < 0 && !entry.Defects[i].MachineCheckable) continue;
                planted++;
                if (assign[i] >= 0) detected++;
            }
        }

        var own = goldenCosts.Where(ownsCost).ToList();
        return new AiccQaGroupMetrics(
            key, label, cases, planted, detected, planted == 0 ? null : (double)detected / planted,
            clean, falseAlarms, clean == 0 ? null : (double)falseAlarms / clean,
            own.Count, own.Sum(cost => cost.CostUsd), own.Count == 0 ? 0 : own.Average(cost => (double)cost.LatencyMs), own.Count(cost => cost.Failed));
    }

    /// <summary>Judges the acceptance target. It never claims a pass or a fail when the sample is smaller than the configured minimum: it says so instead.</summary>
    public static AiccQaTargetVerdict BuildVerdict(
        AiccQaThresholds t, int pending, int notStarted, int plantedCriticalHigh, int detected, int cleanCases, int falseAlarms, int machineCheckable, int machineCheckableCaught,
        int neverReviewedByModels = 0)
    {
        var notes = new List<string>
        {
            $"Target (specification AT-W3; the numbers are set on the Tunables page): at least {t.SensitivityTargetPct}% of planted critical or high errors found, at most {t.MaxFalseAlarmPct}% of clean cases wrongly blocked, and every machine-checkable defect caught by the code validators.",
            $"A pass or fail is claimed only with at least {t.MinPlantedSample} planted critical or high defects and {t.MinCleanSample} finished clean cases. With fewer, the numbers are shown and the lab says \"sample too small\".",
        };

        var plantedMet = plantedCriticalHigh >= t.MinPlantedSample;
        var cleanMet = cleanCases >= t.MinCleanSample;
        bool? sensitivityOk = plantedCriticalHigh == 0 ? null : detected * 100 >= t.SensitivityTargetPct * plantedCriticalHigh;
        bool? falseAlarmOk = cleanCases == 0 ? null : falseAlarms * 100 <= t.MaxFalseAlarmPct * cleanCases;
        bool? machineOk = machineCheckable == 0 ? null : machineCheckableCaught == machineCheckable;
        if (notStarted > 0) notes.Add($"{notStarted} case(s) did not start and are not counted (their errors are shown with the entries).");
        if (neverReviewedByModels > 0)
            notes.Add($"{neverReviewedByModels} planted defect(s) that only a model reviewer could find are not counted: the code validators blocked those cases, so no model reviewed them. Fix what the validators reported and run those cases again to measure them.");

        string verdict;
        if (pending > 0)
        {
            verdict = "pending";
            notes.Add($"{pending} review(s) are still running in the ai-worker, so these numbers are provisional.");
        }
        else if (!plantedMet || !cleanMet)
        {
            verdict = "sample_too_small";
            notes.Add($"Sample too small: {plantedCriticalHigh} of the {t.MinPlantedSample} planted critical or high defects needed and {cleanCases} of the {t.MinCleanSample} clean cases needed. The numbers above are real, but no pass or fail is claimed.");
        }
        else
        {
            var failures = new List<string>();
            if (sensitivityOk == false) failures.Add($"Only {detected} of {plantedCriticalHigh} planted critical or high errors were found.");
            if (falseAlarmOk == false) failures.Add($"{falseAlarms} of {cleanCases} clean cases were wrongly blocked.");
            if (machineOk == false) failures.Add($"{machineCheckable - machineCheckableCaught} machine-checkable defect(s) escaped the code validators.");
            if (failures.Count == 0)
            {
                verdict = "meets_target";
                notes.Add("Every criterion is met on this sample. A planted-error test measures sensitivity; it does not certify that reviewed content is 100% correct, so the human sampling policy still applies.");
            }
            else
            {
                verdict = "below_target";
                notes.AddRange(failures);
            }
        }

        return new AiccQaTargetVerdict(verdict, sensitivityOk, falseAlarmOk, machineOk, plantedMet, cleanMet, notes);
    }
}

/// <summary>The reproducible human sampling policy (feature F24, AT-X14).</summary>
public static class AiccQaSampling
{
    public const string FormulaText =
        "Every version with an open critical or high finding is reviewed by a person. Of the versions that PASSED, a share is picked: " +
        "share = min(maximum, base + step x observed misses), never below the base, where observed misses are defects a person found in sampled passes plus confirmed post-release incidents inside the look-back period. " +
        "A passed version is picked when score(version, period, seed) is below the share, where score is the first 53 bits of SHA-256 of \"versionId|periodKey|seed\" read as a number from 0 to 1, so the same inputs always give the same picks. " +
        "If the hash picks fewer than the configured minimum, the lowest scores are added.";

    public static double Score(string versionId, string periodKey, string seed)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{versionId}|{periodKey}|{seed}"));
        var value = BinaryPrimitives.ReadUInt64BigEndian(hash.AsSpan(0, 8));
        return (value >> 11) / (double)(1UL << 53);
    }

    public static double SharePercent(double basePercent, double stepPercentPerMiss, double maxPercent, int observedMisses)
    {
        var raw = basePercent + stepPercentPerMiss * Math.Max(0, observedMisses);
        var ceiling = Math.Max(maxPercent, basePercent);
        return Math.Clamp(Math.Min(raw, ceiling), 0, 100);
    }

    public static string Digest(IEnumerable<string> versionIds)
        => AiccHash.Sha256Hex(string.Join('\n', versionIds.OrderBy(id => id, StringComparer.Ordinal)));

    /// <summary>The sampled subset of the candidate (passed) version ids, with the score of each. Deterministic for the same inputs.</summary>
    public static IReadOnlyList<(string VersionId, double Score)> Pick(IReadOnlyList<string> candidateVersionIds, string periodKey, string seed, double sharePercent, int minPasses)
    {
        var scored = candidateVersionIds
            .Select(id => (VersionId: id, Score: Score(id, periodKey, seed)))
            .OrderBy(pair => pair.Score).ThenBy(pair => pair.VersionId, StringComparer.Ordinal)
            .ToList();
        var threshold = sharePercent / 100.0;
        var picked = scored.Where(pair => pair.Score < threshold).ToList();
        var minimum = Math.Min(Math.Max(0, minPasses), scored.Count);
        if (picked.Count < minimum) picked = scored.Take(minimum).ToList();
        return picked;
    }
}
