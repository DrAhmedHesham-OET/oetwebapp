using System.Text.Json.Serialization;

namespace OetLearner.Api.Services.Placement.Engine;

/// <summary>One golden check of the native placement engine.</summary>
public sealed class PlacementSelfCheckItem
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("passed")] public bool Passed { get; set; }
    [JsonPropertyName("detail")] public string Detail { get; set; } = string.Empty;
}

public sealed class PlacementSelfCheckReport
{
    [JsonPropertyName("passed")] public int Passed { get; set; }
    [JsonPropertyName("failed")] public int Failed { get; set; }
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("engine_version")] public string EngineVersion { get; set; } = "native-" + PlacementMethod.Version;
    [JsonPropertyName("ruleset_version")] public string RulesetVersion { get; set; } = "unknown";
    [JsonPropertyName("checks")] public List<PlacementSelfCheckItem> Checks { get; set; } = new();
}

/// <summary>
/// On-demand, admin-only self-check of the native placement engine (owner-requested
/// carve-out, 2026-10-20; AGENTS.md "NO AUTOMATED QA ANYWHERE"). It runs golden cases
/// through the PURE engine functions on the server on an admin click: the §4.1 locator,
/// the §4.2 confirmation rules, deterministic option order, effort flags, the productive
/// route, the evidence rules, the claims policy, the result headline and the audio probe,
/// plus integrity checks of the shipped item bank and audio. It writes nothing, calls no
/// AI provider, never runs on a schedule and never in CI.
/// </summary>
public static class PlacementEngineSelfCheck
{
    /// <param name="bank">The loaded item bank.</param>
    /// <param name="approvedAudioAssets">Assets with an approved generated clip. A pack stimulus whose own
    /// shipped audio is absent is still playable when one of these exists, so it is not reported as waiting.</param>
    public static PlacementSelfCheckReport Run(
        PlacementSeedBank bank, IReadOnlySet<string>? approvedAudioAssets = null)
    {
        var report = new PlacementSelfCheckReport { RulesetVersion = bank.RulesetVersion };
        var approved = approvedAudioAssets ?? new HashSet<string>(StringComparer.Ordinal);

        void Check(string name, Func<(bool Ok, string Detail)> body)
        {
            PlacementSelfCheckItem item;
            try
            {
                var (ok, detail) = body();
                item = new PlacementSelfCheckItem { Name = name, Passed = ok, Detail = detail };
            }
            catch (Exception ex)
            {
                item = new PlacementSelfCheckItem { Name = name, Passed = false, Detail = "threw " + ex.GetType().Name + ": " + ex.Message };
            }
            report.Checks.Add(item);
            if (item.Passed) report.Passed++;
            else report.Failed++;
        }

        // ── Item bank integrity ─────────────────────────────────────────────
        Check("bank: readiness problems", () =>
        {
            var problems = bank.ReadinessProblems();
            return (problems.Count == 0, problems.Count == 0 ? "no problems" : string.Join("; ", problems));
        });
        Check("bank: at least the pilot bank is present", () =>
        {
            // Floors, not equalities: the bank is expected to grow (parallel forms), and growth must not
            // turn this check red. Every item must still have its own key.
            var ok = bank.LsItems.Count >= 53 && bank.RdItems.Count >= 42 && bank.LsnItems.Count >= 42
                && bank.SpeakingTasks.Count >= 48 && bank.WritingTasks.Count >= 24
                && bank.RestrictedKeys.Count == bank.LsItems.Count + bank.RdItems.Count + bank.LsnItems.Count;
            return (ok, $"LS {bank.LsItems.Count}, RD {bank.RdItems.Count}, LSN {bank.LsnItems.Count}, SPK {bank.SpeakingTasks.Count}, WRT {bank.WritingTasks.Count}, keys {bank.RestrictedKeys.Count}");
        });
        Check("bank: every item has exactly one valid key", () =>
        {
            var bad = new List<string>();
            foreach (var item in bank.LsItems.Concat(bank.RdItems).Concat(bank.LsnItems))
            {
                if (!bank.RestrictedKeys.TryGetValue(item.ItemId, out var key) || !item.Options.Any(o => o.OptionId == key.KeyOptionId))
                {
                    bad.Add(item.ItemId);
                }
            }
            return (bad.Count == 0, bad.Count == 0 ? "all keys resolve to an option" : "bad: " + string.Join(", ", bad.Take(8)));
        });
        Check("bank: every stimulus item exists", () =>
        {
            var missing = new List<string>();
            foreach (var s in bank.RdStimuli)
                foreach (var id in s.ItemIds)
                    if (bank.FindItem(id) == null) missing.Add(id);
            foreach (var s in bank.LsnStimuli)
                foreach (var id in s.ItemIds)
                    if (bank.FindItem(id) == null) missing.Add(id);
            return (missing.Count == 0, missing.Count == 0 ? "ok" : "missing: " + string.Join(", ", missing.Take(8)));
        });
        Check("bank: Listening audio present and healthy", () =>
        {
            // The pilot stimuli must all play. A pack stimulus without its audio is held back on purpose
            // (never served silent), so it is reported but does not fail the check.
            var gone = bank.LsnStimuli
                .Where(s => s.PackId == null && bank.ExcludedStimuli.Contains(s.StimulusId))
                .Select(s => s.StimulusId)
                .ToList();
            var waiting = bank.LsnStimuli.Count(s =>
                s.PackId != null && bank.ExcludedStimuli.Contains(s.StimulusId) && !approved.Contains(s.StimulusId));
            var pilot = bank.LsnStimuli.Count(s => s.PackId == null);
            var note = waiting > 0 ? $"; {waiting} pack stimuli wait for audio" : string.Empty;
            return (gone.Count == 0, gone.Count == 0 ? $"{pilot} pilot stimuli playable{note}" : "excluded: " + string.Join(", ", gone));
        });
        Check("bank: Speaking prompt audio present where candidates must hear it", () =>
        {
            // The pilot set ships its recordings; a pack set has none until a clip is approved (checked below).
            var missing = bank.SpeakingTasks
                .Where(t => t.PackId == null)
                .Where(t => !t.CandidateSeesText || t.Delivery.Contains("audio", StringComparison.Ordinal))
                .Where(t => bank.Mp3PathFor(t.TaskId) == null)
                .Select(t => t.TaskId)
                .ToList();
            return (missing.Count == 0, missing.Count == 0 ? "ok" : "no audio: " + string.Join(", ", missing.Take(8)));
        });
        Check("bank: sound-check clip present", () =>
            (bank.Mp3PathFor("CALIBRATION-DEMO-TONE") != null, "CALIBRATION-DEMO-TONE"));
        Check("bank: every Reading/Listening evidence focus maps to a sub-skill", () =>
        {
            var unmapped = bank.RdItems.Select(i => (Module: "RD", i.EvidenceFocus))
                .Concat(bank.LsnItems.Select(i => (Module: "LSN", i.EvidenceFocus)))
                .Where(x => PlacementReportEnricher.SubskillFor(x.Module, x.EvidenceFocus) == null)
                .Select(x => x.Module + ":" + x.EvidenceFocus)
                .Distinct()
                .ToList();
            return (unmapped.Count == 0, unmapped.Count == 0 ? "all mapped" : "unmapped: " + string.Join(", ", unmapped.Take(8)));
        });
        Check("bank: three scored Writing tasks per route and set", () =>
        {
            var bad = new List<string>();
            foreach (var route in PlacementRoutes.All)
            {
                var sets = bank.WritingTasks
                    .Where(t => t.Route == route && t.ScoredInWritingLevel)
                    .GroupBy(t => t.FormOrDefault, StringComparer.Ordinal)
                    .ToList();
                if (!sets.Any(g => g.Key == PlacementForms.Default)) bad.Add(route + " has no set " + PlacementForms.Default);
                foreach (var set in sets)
                {
                    if (set.Count() != 3) bad.Add(route + " set " + set.Key + " holds " + set.Count());
                }
            }
            return (bad.Count == 0, bad.Count == 0 ? "3 per route and set" : string.Join("; ", bad));
        });
        Check("packs: every listed content pack loaded (a skipped pack is shown with its reasons)", () =>
        {
            var skipped = bank.PackReports.Where(r => r.Status != "loaded").ToList();
            var detail = bank.PackReports.Count == 0
                ? "no packs listed"
                : $"{bank.PackReports.Count - skipped.Count} of {bank.PackReports.Count} loaded"
                    + (skipped.Count > 0 ? "; skipped: " + string.Join(" | ", skipped.Select(r => r.PackId + ": " + string.Join(", ", r.Problems.Take(3)))) : string.Empty);
            return (skipped.Count == 0, detail);
        });
        Check("retest: a Reading stimulus the candidate has met is not chosen again while an unseen one exists", () =>
        {
            var session = new PlacementSessionState { ActivePackIds = new List<string>() };
            var stimuli = bank.RdStimuli.Select(s => (s.StimulusId, s.Band, s.ItemIds, s.PackId)).ToList();
            var band = PlacementBands.B1;
            var first = PlacementAssessmentService.SelectStimulusId(stimuli, band, new HashSet<string>(), bank, session);
            if (first == null) return (false, "no Reading stimulus at " + band);
            foreach (var id in bank.RdStimuli.First(s => s.StimulusId == first).ItemIds)
            {
                session.PriorSeenItemIds.Add(id);
            }
            var second = PlacementAssessmentService.SelectStimulusId(stimuli, band, new HashSet<string>(), bank, session);
            var spare = stimuli.Count(s => s.Band == band && session.AllowsPack(s.PackId)) > 1;
            return (second != null && (!spare || second != first), $"first={first}, retest={second ?? "none"}");
        });
        Check("retest: a candidate who met Writing set A is served another set when one exists", () =>
        {
            var route = PlacementRoutes.B1B2;
            var session = new PlacementSessionState
            {
                ActivePackIds = bank.PackReports.Where(r => r.Status == "loaded").Select(r => r.PackId).ToList(),
            };
            var hasAlternate = bank.WritingTasks.Any(t => t.Route == route && t.ScoredInWritingLevel
                && t.FormOrDefault != PlacementForms.Default && session.AllowsPack(t.PackId));
            var fresh = PlacementProductiveService.ChooseWritingForm(bank, session, route);
            foreach (var t in bank.WritingTasks.Where(t => t.Route == route && t.ScoredInWritingLevel && t.FormOrDefault == PlacementForms.Default))
            {
                session.PriorSeenTaskIds.Add(t.TaskId);
            }
            var retest = PlacementProductiveService.ChooseWritingForm(bank, session, route);
            var ok = fresh == PlacementForms.Default && (hasAlternate ? retest != PlacementForms.Default : retest == PlacementForms.Default);
            return (ok, $"first attempt set {fresh}, retest set {retest}, alternate set {(hasAlternate ? "present" : "none")}");
        });
        Check("audio variants: a clip a person listened to and approved is served stably; an approval made without listening never is", () =>
        {
            var variants = new List<PlacementAudioVariant>
            {
                new() { VariantId = "aaaaaaaaaaaa", AssetId = "LSN-X", Accent = "British", Extension = "wav", DurationSec = 10, Status = PlacementAudioStatus.Approved, Listened = true },
                new() { VariantId = "bbbbbbbbbbbb", AssetId = "LSN-X", Accent = "Indian", Extension = "wav", DurationSec = 12, Status = PlacementAudioStatus.Pending },
                new() { VariantId = "cccccccccccc", AssetId = "LSN-X", Accent = "Irish", Extension = "wav", DurationSec = 11, Status = PlacementAudioStatus.Rejected },
                new() { VariantId = "dddddddddddd", AssetId = "LSN-UNLISTENED", Accent = "British", Extension = "wav", DurationSec = 8, Status = PlacementAudioStatus.Approved, Listened = false },
                new() { VariantId = "eeeeeeeeeeee", AssetId = "LSN-LEGACY", Accent = "British", Extension = "wav", DurationSec = 8, Status = PlacementAudioStatus.Approved, Label = "Bulk run, approved without listening" },
            };
            var shipped = PlacementAudioCatalog.Choose(variants, "LSN-OTHER", "ses_a", 9.5);
            var served = PlacementAudioCatalog.Choose(variants, "LSN-X", "ses_a", 9.5);
            var again = PlacementAudioCatalog.Choose(variants, "LSN-X", "ses_a", 9.5);
            var unlistened = PlacementAudioCatalog.Choose(variants, "LSN-UNLISTENED", "ses_a", 9.5);
            var legacy = PlacementAudioCatalog.Choose(variants, "LSN-LEGACY", "ses_a", 9.5);
            var ok = shipped.FileName == "LSN-OTHER.mp3" && shipped.VariantId == null && shipped.DurationSec == 9.5
                && served.VariantId == "aaaaaaaaaaaa" && served.FileName == "LSN-X~aaaaaaaaaaaa.wav" && served.DurationSec == 10
                && again.FileName == served.FileName
                && unlistened.VariantId == null && unlistened.FileName == "LSN-UNLISTENED.mp3"
                && legacy.VariantId == null && legacy.FileName == "LSN-LEGACY.mp3"
                && PlacementAudioCatalog.ServesCandidates(variants[0])
                && !PlacementAudioCatalog.ServesCandidates(variants[3])
                && !PlacementAudioCatalog.ServesCandidates(variants[4]);
            return (ok, $"shipped={shipped.FileName}, approved={served.FileName}, unlistened={unlistened.FileName}, legacy={legacy.FileName}");
        });
        Check("audio variants: a conversation is split into turns by speaker and wrapped as a WAV", () =>
        {
            var turns = PlacementAudioStudioService.SplitSegments("A: Would you like tea or water? B: Water, please. A: Here you are.");
            var single = PlacementAudioStudioService.SplitSegments("The bus comes at nine.");
            var wav = PlacementAudioStudioService.BuildWav(new byte[48000], 24000);
            var ok = turns.Count == 3 && turns[0].Speaker == 0 && turns[1].Speaker == 1 && turns[2].Speaker == 0
                && turns[1].Text == "Water, please." && single.Count == 1 && single[0].Speaker == 0
                && wav.Length == 44 + 48000 && wav[0] == (byte)'R' && wav[8] == (byte)'W';
            return (ok, $"turns={turns.Count}, single={single.Count}, wav={wav.Length} bytes");
        });
        Check("bank: eight Speaking tasks per route and set", () =>
        {
            var bad = new List<string>();
            foreach (var route in PlacementRoutes.All)
            {
                var sets = bank.SpeakingTasks
                    .Where(t => t.Route == route)
                    .GroupBy(t => t.FormOrDefault, StringComparer.Ordinal)
                    .ToList();
                if (!sets.Any(g => g.Key == PlacementForms.Default)) bad.Add(route + " has no set " + PlacementForms.Default);
                foreach (var set in sets)
                {
                    var interactionGroups = set
                        .Where(t => t.TaskType == "simulated_interaction")
                        .Select(t => t.TaskGroup)
                        .Distinct(StringComparer.Ordinal)
                        .Count();
                    if (set.Count() != 8) bad.Add(route + " set " + set.Key + " holds " + set.Count());
                    else if (interactionGroups != 1) bad.Add(route + " set " + set.Key + ": the two interaction turns are not one group");
                }
            }
            return (bad.Count == 0, bad.Count == 0 ? "8 per route and set" : string.Join("; ", bad));
        });
        Check("retest: a candidate who met Speaking set A is asked another set once its recordings exist", () =>
        {
            var route = PlacementRoutes.B1B2;
            var session = new PlacementSessionState
            {
                ActivePackIds = bank.PackReports.Where(r => r.Status == "loaded").Select(r => r.PackId).ToList(),
            };
            var hasAlternate = bank.SpeakingTasks.Any(t => t.Route == route && t.FormOrDefault != PlacementForms.Default && session.AllowsPack(t.PackId));
            // No approved clip anywhere: a set whose heard prompts have no recording must not be offered.
            var withoutClips = PlacementProductiveService.ChooseSpeakingForm(bank, session, route, _ => false);
            foreach (var t in bank.SpeakingTasks.Where(t => t.Route == route && t.FormOrDefault == PlacementForms.Default))
            {
                session.PriorSeenTaskIds.Add(t.TaskId);
            }
            var retestWithoutClips = PlacementProductiveService.ChooseSpeakingForm(bank, session, route, _ => false);
            var retestWithClips = PlacementProductiveService.ChooseSpeakingForm(bank, session, route, _ => true);
            var ok = withoutClips == PlacementForms.Default
                && retestWithoutClips == PlacementForms.Default
                && (hasAlternate ? retestWithClips != PlacementForms.Default : retestWithClips == PlacementForms.Default);
            return (ok, $"first attempt set {withoutClips}, retest without clips {retestWithoutClips}, retest with clips {retestWithClips}, alternate set {(hasAlternate ? "present" : "none")}");
        });

        // ── §4.1 locator ────────────────────────────────────────────────────
        PlacementLocatorStep Walk(params int[] scores)
        {
            var state = new PlacementLocatorState();
            PlacementLocatorStep step = new() { Kind = "next_pair", Band = state.Band };
            foreach (var c in scores)
            {
                step = PlacementRouting.StepLocator(state, c);
                if (step.IsBracket) break;
            }
            return step;
        }

        Check("locator: 2/2 from B1 up to C1 brackets C1-C2 provisional", () =>
        {
            var step = Walk(2, 2, 2);
            var ok = step.IsBracket && step.Bracket![0] == "C1" && step.Bracket[1] == "C2" && step.Flags.Contains("c2_provisional");
            return (ok, step.Bracket == null ? step.Kind : string.Join("-", step.Bracket));
        });
        Check("locator: 0/2 from B1 down to A1 brackets Pre-A1-A1", () =>
        {
            var step = Walk(0, 0, 0);
            var ok = step.IsBracket && step.Bracket![0] == "Pre-A1" && step.Bracket[1] == "A1" && step.Flags.Contains("preA1_confirmation");
            return (ok, step.Bracket == null ? step.Kind : string.Join("-", step.Bracket));
        });
        Check("locator: reversal 2/2 then 0/2 brackets B1-B2", () =>
        {
            var step = Walk(2, 0);
            var ok = step.IsBracket && step.Bracket![0] == "B1" && step.Bracket[1] == "B2";
            return (ok, step.Bracket == null ? step.Kind : string.Join("-", step.Bracket));
        });
        Check("locator: 1/2 asks a tie; tie right -> B1-B2, tie wrong -> A2-B1", () =>
        {
            var tie = Walk(1);
            var right = Walk(1, 1);
            var wrong = Walk(1, 0);
            var ok = tie.Kind == "next_tie"
                && right.IsBracket && right.Bracket![0] == "B1" && right.Bracket[1] == "B2"
                && wrong.IsBracket && wrong.Bracket![0] == "A2" && wrong.Bracket[1] == "B1";
            return (ok, $"tie={tie.Kind}, right={(right.Bracket == null ? "-" : string.Join("-", right.Bracket))}, wrong={(wrong.Bracket == null ? "-" : string.Join("-", wrong.Bracket))}");
        });

        // ── §4.2 confirmation ───────────────────────────────────────────────
        var noPairs = new Dictionary<string, int>();
        PlacementConfirmationOutcome Confirm(int lc, int uc, PlacementBlockEvidence? boundary = null, PlacementBlockEvidence? recheck = null, Dictionary<string, int>? pairs = null) =>
            PlacementRouting.EvaluateConfirmation(
                "B1", "B2", new PlacementBlockEvidence(lc, 5), new PlacementBlockEvidence(uc, 5),
                pairs ?? noPairs, boundary, null, null, recheck, false);

        Check("confirmation: strong lower + strong upper -> upper band", () =>
        {
            var o = Confirm(5, 5);
            return (o.Band == "B2", $"band={o.Band}");
        });
        Check("confirmation: strong lower + weak upper -> lower band", () =>
        {
            var o = Confirm(5, 1);
            return (o.Band == "B1" && o.Notes.Contains("upper not supported"), $"band={o.Band}");
        });
        Check("confirmation: borderline upper without boundary block -> lower band, boundary_unresolved, Low cap", () =>
        {
            var o = Confirm(5, 3);
            return (o.Band == "B1" && o.Flags.Contains("boundary_unresolved") && o.ConfidenceCap == "Low", $"band={o.Band}");
        });
        Check("confirmation: borderline upper with boundary 4/4 -> upper band", () =>
        {
            var o = Confirm(5, 3, new PlacementBlockEvidence(4, 4));
            return (o.Band == "B2", $"band={o.Band}");
        });
        Check("confirmation: non-monotonic pattern -> unresolved range, never a guessed band", () =>
        {
            var o = Confirm(1, 4);
            return (o.Band == null && o.Range != null && o.Flags.Contains("aberrant_pattern"), $"band={o.Band}, flags={string.Join(",", o.Flags)}");
        });
        Check("confirmation: weak lower without descent evidence -> band below, floor_unresolved", () =>
        {
            var o = Confirm(2, 1);
            return (o.Band == "A2" && o.Flags.Contains("floor_unresolved"), $"band={o.Band}");
        });

        // ── Scoring helpers ─────────────────────────────────────────────────
        Check("options: order is deterministic per session+item and a permutation of the options", () =>
        {
            var item = bank.LsItems.FirstOrDefault() ?? throw new InvalidOperationException("no LS item");
            var a = PlacementObjectiveScoring.ShuffleOptions(item, "ses_selfcheck");
            var b = PlacementObjectiveScoring.ShuffleOptions(item, "ses_selfcheck");
            var same = a.Permutation.SequenceEqual(b.Permutation);
            var perm = a.Permutation.OrderBy(x => x, StringComparer.Ordinal)
                .SequenceEqual(item.Options.Select(o => o.OptionId).OrderBy(x => x, StringComparer.Ordinal));
            return (same && perm, $"{item.ItemId}: deterministic={same}, permutation={perm}");
        });
        Check("effort flags: five rapid answers and three omissions", () =>
        {
            var rapid = Enumerable.Range(0, 5).Select(i => new PlacementObjectiveScoring.Scoring { ItemId = "x" + i, ResponseMs = 900 }).ToList();
            var omitted = Enumerable.Range(0, 3).Select(i => new PlacementObjectiveScoring.Scoring { ItemId = "y" + i, Omitted = true, ResponseMs = 4000 }).ToList();
            var f1 = PlacementObjectiveScoring.CheckEffortFlags(rapid);
            var f2 = PlacementObjectiveScoring.CheckEffortFlags(omitted);
            return (f1.Contains("effort_rapid") && f2.Contains("effort_omissions"), $"rapid={string.Join(",", f1)}, omissions={string.Join(",", f2)}");
        });
        Check("timing: LS 45 s, Reading B1 testlet 165 s, Listening 60 s clip x2 items 195 s", () =>
        {
            var ls = PlacementUnitTiming.ObjectiveBudgetSec("LS", "B1", 1, null);
            var rd = PlacementUnitTiming.ObjectiveBudgetSec("RD", "B1", 2, null);
            var lsn = PlacementUnitTiming.ObjectiveBudgetSec("LSN", "B1", 2, 60.0);
            return (ls == 45.0 && rd == 165.0 && lsn == 195.0, $"LS {ls}, RD {rd}, LSN {lsn}");
        });

        // ── Productive route and evidence rules ─────────────────────────────
        Check("productive route: LS B1, RD B2, LSN B2 -> B2-C1 lifted", () =>
        {
            var route = PlacementProductiveRoutePolicy.Calculate(new[]
            {
                new PlacementProductiveRoutePolicy.ModuleOutcome { Module = "LS", Band = "B1" },
                new PlacementProductiveRoutePolicy.ModuleOutcome { Module = "RD", Band = "B2" },
                new PlacementProductiveRoutePolicy.ModuleOutcome { Module = "LSN", Band = "B2" },
            });
            return (route.Route == PlacementRoutes.B2C1 && route.Lifted, $"route={route.Route}, lifted={route.Lifted}");
        });
        Check("productive route: no outcome -> default B1-B2 with Low cap", () =>
        {
            var route = PlacementProductiveRoutePolicy.Calculate(Array.Empty<PlacementProductiveRoutePolicy.ModuleOutcome>());
            return (route.Route == PlacementRoutes.B1B2 && route.ConfidenceCap == "Low", $"route={route.Route}");
        });

        PlacementProductiveRating Rating(string module, int lower, int upper, string[] traits) => new()
        {
            RatingId = "r",
            Module = module,
            Usable = true,
            AtLower = traits.ToDictionary(t => t, _ => lower),
            AtUpper = traits.ToDictionary(t => t, _ => upper),
        };

        Check("evidence: three usable spontaneous Speaking responses at 3/3 -> measured upper band", () =>
        {
            var tasks = bank.SpeakingTasks.Where(t => t.Route == PlacementRoutes.B1B2 && t.PackId == null && t.SpontaneousOrInteractive).Take(4).ToList();
            var pairs = tasks.Select(t => (t, Rating("SPK", 3, 3, PlacementTraits.Speaking))).ToList();
            var decision = PlacementEvidenceRules.EvaluateSpeaking(pairs, PlacementRoutes.B1B2);
            return (decision.Status == "measured" && decision.Band == "B2", $"status={decision.Status}, band={decision.Band}, tasks={tasks.Count}");
        });
        Check("evidence: two usable Speaking responses -> insufficient evidence, never a band", () =>
        {
            var tasks = bank.SpeakingTasks.Where(t => t.Route == PlacementRoutes.B1B2 && t.PackId == null && t.SpontaneousOrInteractive).Take(2).ToList();
            var pairs = tasks.Select(t => (t, Rating("SPK", 4, 4, PlacementTraits.Speaking))).ToList();
            var decision = PlacementEvidenceRules.EvaluateSpeaking(pairs, PlacementRoutes.B1B2);
            return (decision.Status == "insufficient_evidence" && decision.Band == null, $"status={decision.Status}");
        });
        Check("evidence: three usable Writing tasks at 3/3 -> measured upper band; one -> insufficient", () =>
        {
            var tasks = bank.WritingTasks.Where(t => t.Route == PlacementRoutes.B1B2 && t.ScoredInWritingLevel && t.FormOrDefault == PlacementForms.Default).ToList();
            var three =PlacementEvidenceRules.EvaluateWriting(tasks.Select(t => (t, Rating("WRT", 3, 3, PlacementTraits.Writing))).ToList(), PlacementRoutes.B1B2);
            var one = PlacementEvidenceRules.EvaluateWriting(tasks.Take(1).Select(t => (t, Rating("WRT", 3, 3, PlacementTraits.Writing))).ToList(), PlacementRoutes.B1B2);
            return (three.Status == "measured" && three.Band == "B2" && one.Status == "insufficient_evidence", $"three={three.Band}, one={one.Status}");
        });

        // ── Claims policy and report assembly ───────────────────────────────
        Check("wording policy: forbidden claims are caught, approved wording passes", () =>
        {
            var bad = new[] { "Your level is B1", "This is a validated result", "CEFR-aligned", "B1+ speaker", "High confidence", "an official IELTS band" };
            var good = new[] { "Indicative placement estimate", "Diagnostic profile", PlacementWordingPolicy.Disclaimer };
            var missed = bad.Where(b => PlacementWordingPolicy.FindViolation(b) == null).ToList();
            var falsePositive = good.Where(g => PlacementWordingPolicy.FindViolation(g) != null).ToList();
            return (missed.Count == 0 && falsePositive.Count == 0, $"missed={missed.Count}, falsePositives={falsePositive.Count}");
        });

        PlacementSkillInput Skill(string skill, string? band) => new()
        {
            Skill = skill,
            Status = band == null ? "not_measured" : "measured",
            Band = band,
        };

        Check("report: four skills within one band -> indicative overall = lower median", () =>
        {
            var r = PlacementResultAssembler.Assemble(new PlacementAssemblyInput
            {
                SessionId = "ses_selfcheck",
                ProfileType = "full",
                Skills = { Skill("RD", "B1"), Skill("LSN", "B1"), Skill("SPK", "B1"), Skill("WRT", "B2") },
                TargetGoal = "IELTS",
            });
            return (r.Headline.Kind == "indicative_overall" && r.Headline.Band == "B1",
                $"headline={r.Headline.Kind}/{r.Headline.Band}, confidence={r.Confidence}");
        });
        Check("report: skills two bands apart -> uneven range, no single headline", () =>
        {
            var r = PlacementResultAssembler.Assemble(new PlacementAssemblyInput
            {
                SessionId = "ses_selfcheck",
                ProfileType = "full",
                Skills = { Skill("RD", "A2"), Skill("LSN", "B1"), Skill("SPK", "B2"), Skill("WRT", "B1") },
            });
            return (r.Headline.Kind == "uneven" && r.Headline.Band == null && r.Headline.Range != null, $"headline={r.Headline.Kind}");
        });
        Check("report: foundation profile has no headline and Low confidence; High is never produced", () =>
        {
            var r = PlacementResultAssembler.Assemble(new PlacementAssemblyInput
            {
                SessionId = "ses_selfcheck",
                ProfileType = "foundation_receptive",
                Skills = { Skill("RD", "B1"), Skill("LSN", "B2"), Skill("SPK", null), Skill("WRT", null) },
            });
            return (r.Headline.Kind == "none" && r.Confidence == "Low", $"headline={r.Headline.Kind}, confidence={r.Confidence}");
        });
        Check("report: a skill still being assessed gives no headline and Low confidence", () =>
        {
            var spk = new PlacementSkillInput { Skill = "SPK", Status = "processing" };
            var r = PlacementResultAssembler.Assemble(new PlacementAssemblyInput
            {
                SessionId = "ses_selfcheck",
                ProfileType = "full",
                Skills = { Skill("RD", "B1"), Skill("LSN", "B1"), spk, Skill("WRT", "B1") },
            });
            return (r.Headline.Kind == "none" && r.Confidence == "Low" && r.Processing, $"headline={r.Headline.Kind}, processing={r.Processing}");
        });
        Check("report: goal guidance never converts to an exam score", () =>
        {
            var violations = new List<string>();
            foreach (var goal in PlacementLimits.Goals)
            {
                var g = PlacementReportEnricher.BuildGoalGuidance(goal, "target 7");
                var v = PlacementWordingPolicy.FindViolation(PlacementJson.Serialize(g));
                if (v != null) violations.Add(goal + ": " + v);
            }
            return (violations.Count == 0, violations.Count == 0 ? "5 goals clean" : string.Join("; ", violations));
        });
        Check("grammar/vocabulary breakdown is a separate diagnostic", () =>
        {
            var b = PlacementResultAssembler.LanguageSystemsBreakdown(new[]
            {
                ("collocation", true), ("collocation", true), ("first conditional", false), ("present simple", true),
            });
            return (b.Vocabulary.Total == 2 && b.Vocabulary.Correct == 2 && b.Grammar.Total == 2 && b.Grammar.Correct == 1,
                $"vocabulary {b.Vocabulary.Correct}/{b.Vocabulary.Total}, grammar {b.Grammar.Correct}/{b.Grammar.Total}");
        });

        // ── Method 2.1.0-beta: the owner's closure specification ────────────
        Check("taxonomy: six traits per productive skill and the owner's sub-skill groups", () =>
        {
            var session = new PlacementSessionState { SessionId = "ses_selfcheck", MethodVersion = PlacementMethod.Version };
            session.SpkState.Ratings.Add(Rating("SPK", 3, 3, PlacementTraits.Speaking));
            session.WrtState.Ratings.Add(Rating("WRT", 3, 3, PlacementTraits.Writing));
            var groups = PlacementReportEnricher.BuildSubskills(session, id => bank.FindItem(id));

            string[] Keys(string skill) => groups.FirstOrDefault(g => g.Skill == skill)?.Items.Select(i => i.Key).ToArray() ?? Array.Empty<string>();
            var rd = Keys("RD");
            var lsn = Keys("LSN");
            var spk = Keys("SPK");
            var wrt = Keys("WRT");
            var ok = rd.SequenceEqual(new[] { "detail", "gist", "inference", "cohesion", "synthesis", "stance" })
                && lsn.SequenceEqual(new[] { "detail", "gist", "inference", "attitude", "discourse", "synthesis" })
                && spk.SequenceEqual(new[] { "intelligibility", "fluency", "grammar", "vocabulary", "coherence", "communication" })
                && wrt.SequenceEqual(new[] { "task_fulfilment", "organisation", "cohesion", "grammar", "vocabulary", "register" });
            return (ok, $"RD {rd.Length}, LSN {lsn.Length}, SPK {spk.Length}, WRT {wrt.Length}");
        });
        Check("taxonomy: a result scored under the five-trait rubric keeps its own traits", () =>
        {
            var session = new PlacementSessionState { SessionId = "ses_selfcheck" };
            var legacy = Rating("WRT", 3, 3, PlacementTraits.WritingLegacy);
            legacy.RubricVersion = PlacementMethod.LegacyVersion;
            session.WrtState.Ratings.Add(legacy);
            var wrt = PlacementReportEnricher.BuildSubskills(session, id => bank.FindItem(id)).First(g => g.Skill == "WRT");
            var keys = wrt.Items.Select(i => i.Key).ToList();
            var cohesion = wrt.Items.First(i => i.Key == "cohesion");
            var ok = keys.Contains("mechanics_register") && cohesion.Total == 0 && cohesion.Indicator == "not_enough_evidence";
            return (ok, $"keys={string.Join(",", keys)}, cohesion={cohesion.Indicator}");
        });
        Check("evidence: five-trait and six-trait ratings are both read, never mixed up", () =>
        {
            var speaking = bank.SpeakingTasks.Where(t => t.Route == PlacementRoutes.B1B2 && t.PackId == null && t.SpontaneousOrInteractive).Take(4).ToList();
            var legacy = PlacementEvidenceRules.EvaluateSpeaking(speaking.Select(t => (t, Rating("SPK", 3, 3, PlacementTraits.SpeakingLegacy))).ToList(), PlacementRoutes.B1B2);
            var current = PlacementEvidenceRules.EvaluateSpeaking(speaking.Select(t => (t, Rating("SPK", 3, 3, PlacementTraits.Speaking))).ToList(), PlacementRoutes.B1B2);
            var writing = bank.WritingTasks.Where(t => t.Route == PlacementRoutes.B1B2 && t.ScoredInWritingLevel && t.FormOrDefault == PlacementForms.Default).ToList();
            var wLegacy = PlacementEvidenceRules.EvaluateWriting(writing.Select(t => (t, Rating("WRT", 3, 3, PlacementTraits.WritingLegacy))).ToList(), PlacementRoutes.B1B2);
            var wCurrent = PlacementEvidenceRules.EvaluateWriting(writing.Select(t => (t, Rating("WRT", 3, 3, PlacementTraits.Writing))).ToList(), PlacementRoutes.B1B2);
            var ok = legacy.Band == current.Band && wLegacy.Band == wCurrent.Band && current.Status == "measured" && wCurrent.Status == "measured";
            return (ok, $"speaking {legacy.Band}/{current.Band}, writing {wLegacy.Band}/{wCurrent.Band}");
        });
        Check("trait sets: the rubric version chooses the trait set", () =>
        {
            var current = PlacementTraits.ForRating("SPK", PlacementMethod.Version);
            var legacy = PlacementTraits.ForRating("SPK", PlacementMethod.LegacyVersion);
            var unversioned = PlacementTraits.ForRating("WRT", null);
            var ok = current.Length == 6 && legacy.Length == 5 && unversioned.Length == 5
                && PlacementTraits.ForModule("WRT").Length == 6 && PlacementTraits.CoreForModule("SPK").Length == 5;
            return (ok, $"current {current.Length}, legacy {legacy.Length}, unversioned {unversioned.Length}");
        });
        Check("claims: exam-score claims are caught, the platform's own exam notes pass", () =>
        {
            var bad = new[] { "Roughly IELTS 6.5", "a TOEFL 80 level", "PTE 58", "OET 350", "equivalent to an IELTS 7", "this converts to a score" };
            var missed = bad.Where(b => PlacementWordingPolicy.FindViolation(b) == null).ToList();
            var falsePositive = new List<string>();
            foreach (var goal in PlacementLimits.Goals)
            {
                var layer = PlacementResultAssembler.GetReadinessLayer(goal);
                if (layer != null && PlacementWordingPolicy.FindViolation(PlacementJson.Serialize(layer)) != null)
                {
                    falsePositive.Add(goal);
                }
            }
            return (missed.Count == 0 && falsePositive.Count == 0, $"missed={missed.Count}, readiness notes flagged={falsePositive.Count}");
        });
        Check("results: a finished full result is frozen; an unfinished one is not", () =>
        {
            PlacementSessionState Session(bool processing, string wrt)
            {
                var s = new PlacementSessionState { SessionId = "ses_selfcheck" };
                s.LsState.Status = "complete";
                s.RdState.Status = "complete";
                s.LsnState.Status = "complete";
                s.SpkState.Status = "complete";
                s.WrtState.Status = wrt;
                s.ResultReport = new PlacementResultReport { SessionId = "ses_selfcheck", ProfileType = "full", Processing = processing };
                return s;
            }
            var frozen = PlacementProductiveService.IsFinalFullReport(Session(false, "complete"));
            var processing = PlacementProductiveService.IsFinalFullReport(Session(true, "complete"));
            var partial = PlacementProductiveService.IsFinalFullReport(Session(false, "in_progress"));
            return (frozen && !processing && !partial, $"final={frozen}, processing={processing}, partial={partial}");
        });
        Check("entry modes: a stand-alone test covers only its own part and never carries an overall profile", () =>
        {
            PlacementSessionState EntrySession(string entryMode, int donePart)
            {
                var s = new PlacementSessionState { SessionId = "ses_selfcheck", EntryMode = entryMode };
                if (donePart == 2) s.RdState.Status = "complete";
                if (donePart == 3) s.LsnState.Status = "complete";
                if (donePart == 4) s.SpkState.Status = "complete";
                if (donePart == 5) s.WrtState.Status = "complete";
                return s;
            }
            var entryReadingDone = EntrySession(PlacementEntryModes.Reading, 2);
            var entryListeningOpen = EntrySession(PlacementEntryModes.Listening, 0);
            var entrySpeakingDone = EntrySession(PlacementEntryModes.Speaking, 4);
            var entryCompleteOpen = EntrySession(PlacementEntryModes.Complete, 0);
            var entryFinishedEarly = EntrySession(PlacementEntryModes.Complete, 0);
            entryFinishedEarly.FinishedEarly = true;
            var entryOk = PlacementScope.IsDone(entryReadingDone) && !PlacementScope.CoversAllSkills(entryReadingDone)
                && PlacementScope.CurrentPart(entryListeningOpen) == 3 && !PlacementScope.IsDone(entryListeningOpen)
                && PlacementScope.IsDone(entrySpeakingDone) && PlacementScope.CurrentPart(entrySpeakingDone) == 6
                && PlacementScope.CurrentPart(entryCompleteOpen) == 1 && !PlacementScope.IsDone(entryCompleteOpen)
                && PlacementScope.IsDone(entryFinishedEarly) && !PlacementScope.CoversAllSkills(entryFinishedEarly)
                && PlacementEntryModes.Normalize(null) == PlacementEntryModes.Complete
                && PlacementEntryModes.Normalize(" Reading ") == PlacementEntryModes.Reading;
            return (entryOk, $"reading done={PlacementScope.IsDone(entryReadingDone)}, listening part={PlacementScope.CurrentPart(entryListeningOpen)}, finished early done={PlacementScope.IsDone(entryFinishedEarly)}");
        });
        Check("retention: past the period is removed; an open review adds a bounded grace", () =>
        {
            var now = new DateTimeOffset(2026, 10, 20, 0, 0, 0, TimeSpan.Zero);
            string Ago(int days) => now.AddDays(-days).ToString("o");
            var recent = PlacementProductiveService.RetentionShouldPrune(Ago(60), false, 90, now);
            var old = PlacementProductiveService.RetentionShouldPrune(Ago(100), false, 90, now);
            var oldOpen = PlacementProductiveService.RetentionShouldPrune(Ago(100), true, 90, now);
            var veryOldOpen = PlacementProductiveService.RetentionShouldPrune(Ago(125), true, 90, now);
            return (!recent && old && !oldOpen && veryOldOpen, $"60d={recent}, 100d={old}, 100d+review={oldOpen}, 125d+review={veryOldOpen}");
        });
        Check("history: attempts are compared only when the evidence is comparable", () =>
        {
            var (ok, detail) = PlacementHistoryBuilder.SelfCheckComparability();
            return (ok, detail);
        });

        // ── Audio probe ─────────────────────────────────────────────────────
        Check("audio probe: a 3 s WAV is measured, garbage is reported unparsed", () =>
        {
            var wav = BuildWav(16000, 3.0, 0.2);
            var m = PlacementAudioProbe.Probe(wav);
            var junk = PlacementAudioProbe.Probe(new byte[64]);
            var ok = m.Container == "wav" && m.MetricsProvenance == "pcm_analysis"
                && m.DurationSec.HasValue && Math.Abs(m.DurationSec.Value - 3.0) < 0.05
                && m.SpeechRatio.HasValue && m.SpeechRatio.Value > 0.5
                && m.ClippingRatio.HasValue && m.ClippingRatio.Value < 0.01
                && junk.Container == "unknown" && junk.MetricsProvenance == "unparsed";
            return (ok, $"duration={m.DurationSec:0.00}, speech={m.SpeechRatio:0.00}, clipping={m.ClippingRatio:0.000}");
        });
        Check("audio probe: only webm, m4a and wav are accepted", () =>
        {
            var wav = PlacementAudioProbe.ExtensionForBytes(BuildWav(8000, 0.5, 0.1));
            var webm = PlacementAudioProbe.ExtensionForBytes(new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0, 0, 0, 0, 0, 0, 0, 0 });
            var m4a = PlacementAudioProbe.ExtensionForBytes(new byte[] { 0, 0, 0, 0x20, (byte)'f', (byte)'t', (byte)'y', (byte)'p', 0, 0, 0, 0 });
            var exe = PlacementAudioProbe.ExtensionForBytes(new byte[] { (byte)'M', (byte)'Z', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
            return (wav == "wav" && webm == "webm" && m4a == "m4a" && exe == null, $"wav={wav}, webm={webm}, m4a={m4a}, other={exe ?? "rejected"}");
        });

        report.Ok = report.Failed == 0;
        return report;
    }

    /// <summary>A mono PCM16 sine-wave WAV, for the audio-probe golden case.</summary>
    private static byte[] BuildWav(int sampleRate, double seconds, double amplitude)
    {
        var samples = (int)(sampleRate * seconds);
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
        w.Write(36 + samples * 2);
        w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(sampleRate);
        w.Write(sampleRate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
        w.Write(samples * 2);
        for (var i = 0; i < samples; i++)
        {
            var t = (double)i / sampleRate;
            w.Write((short)(Math.Sin(t * 440.0 * 2.0 * Math.PI) * amplitude * 32767.0));
        }
        w.Flush();
        return ms.ToArray();
    }
}
