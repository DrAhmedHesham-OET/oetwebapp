using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.Ai.Review;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Seeding;

namespace OetLearner.Api.Services.Writing;

/// <summary>
/// On-demand evidence for the Package 32 / OET Mastery priority lane (owner directive 13 Oct 2026; owner-confirmed in-app
/// self-check carve-out, same pattern as the Writing validator self-check). An admin runs it from the Writing AI page and
/// the SERVER feeds fixed cases through the REAL deployed ordering, release-window and reviewer-gate code, then reports
/// pass/fail per case. It runs on an admin click only, never in CI, never on a schedule; it writes nothing, reads no
/// database row, calls no AI provider and touches no production queue (its reviewer gate is a private instance with its own
/// metrics).
/// </summary>
public static class WritingPriorityQueueSelfCheck
{
    public sealed record CaseResult(string Id, string Name, bool Passed, string Detail);

    public sealed record SelfCheckReport(DateTimeOffset RanAt, int Total, int Passed, int Failed, IReadOnlyList<CaseResult> Cases);

    private static readonly TimeSpan Aging = TimeSpan.FromMinutes(10);
    private static readonly IReadOnlySet<string> NoOwners = new HashSet<string>(StringComparer.Ordinal);

    private static IReadOnlySet<string> Owners(params string[] userIds) => new HashSet<string>(userIds, StringComparer.Ordinal);

    private static WritingGradePriority.QueueRow Row(string user, DateTimeOffset submittedAt, DateTimeOffset? dueAt = null)
        => new(Guid.NewGuid(), user, submittedAt, dueAt ?? submittedAt);

    private static string Names(IEnumerable<WritingGradePriority.QueueRow> rows, IReadOnlyDictionary<Guid, string> labels)
        => string.Join(" > ", rows.Select(r => labels.TryGetValue(r.Id, out var l) ? l : "?"));

    public static async Task<SelfCheckReport> RunAsync(DateTimeOffset now, CancellationToken ct)
    {
        var results = new List<CaseResult>();

        void Sync(string id, string name, Func<(bool Passed, string Detail)> run)
        {
            try
            {
                var (passed, detail) = run();
                results.Add(new CaseResult(id, name, passed, detail));
            }
            catch (Exception ex)
            {
                results.Add(new CaseResult(id, name, false, "check crashed: " + ex.GetType().Name));
            }
        }

        Sync("S1", "A standard letter submitted first and a Mastery letter second, both due: the Mastery letter is picked first",
            () =>
            {
                var standard = Row("standard-1", now.AddMinutes(-5));
                var mastery = Row("mastery-1", now.AddMinutes(-4));
                var labels = new Dictionary<Guid, string> { [standard.Id] = "standard", [mastery.Id] = "mastery" };
                var ordered = WritingGradePriority.Order([standard, mastery], Owners("mastery-1"), now, Aging);
                return (ordered[0].Id == mastery.Id && ordered.Count == 2, Names(ordered, labels));
            });

        Sync("S2", "Two Mastery letters: the older is picked first, and both come before a standard letter",
            () =>
            {
                var newer = Row("mastery-2", now.AddMinutes(-3));
                var older = Row("mastery-1", now.AddMinutes(-6));
                var standard = Row("standard-1", now.AddMinutes(-9));
                var labels = new Dictionary<Guid, string> { [newer.Id] = "mastery-newer", [older.Id] = "mastery-older", [standard.Id] = "standard" };
                var ordered = WritingGradePriority.Order([newer, standard, older], Owners("mastery-1", "mastery-2"), now, Aging);
                var expected = new[] { older.Id, newer.Id, standard.Id };
                var ok = ordered.Select(r => r.Id).SequenceEqual(expected);
                return (ok, Names(ordered, labels));
            });

        Sync("S3", "No Mastery owner among the rows: the order is exactly the legacy SubmittedAt order, even with an old retry",
            () =>
            {
                var a = Row("u1", now.AddMinutes(-30), dueAt: now.AddMinutes(-1)); // oldest, re-queued a minute ago
                var b = Row("u2", now.AddMinutes(-20));                            // waited 20 minutes, would be 'aged'
                var c = Row("u3", now.AddMinutes(-2));
                var rows = new[] { c, b, a };
                var legacy = rows.OrderBy(r => r.SubmittedAt).Select(r => r.Id).ToList();
                var emptySet = WritingGradePriority.Order(rows, NoOwners, now, Aging).Select(r => r.Id).ToList();
                var strangers = WritingGradePriority.Order(rows, Owners("someone-else"), now, Aging).Select(r => r.Id).ToList();
                var ok = emptySet.SequenceEqual(legacy) && strangers.SequenceEqual(legacy);
                return (ok, ok ? "identical to OrderBy(SubmittedAt)" : "order differs from the legacy sweep");
            });

        Sync("S4", "The ordering is a permutation: nothing is added or dropped",
            () =>
            {
                var rows = new List<WritingGradePriority.QueueRow>();
                for (var i = 0; i < 12; i++)
                {
                    rows.Add(Row(i % 3 == 0 ? "mastery-" + i : "standard-" + i, now.AddMinutes(-i * 2), i % 4 == 0 ? now.AddMinutes(-1) : null));
                }

                var owners = Owners(rows.Where(r => r.UserId.StartsWith("mastery-", StringComparison.Ordinal)).Select(r => r.UserId).ToArray());
                var ordered = WritingGradePriority.Order(rows, owners, now, Aging);
                var ok = ordered.Count == rows.Count
                         && ordered.Select(r => r.Id).Distinct().Count() == rows.Count
                         && rows.All(r => ordered.Any(o => o.Id == r.Id));
                return (ok, $"{ordered.Count} in, {rows.Count} out");
            });

        Sync("S5", "Aging: a standard letter due for the aging window beats a fresh Mastery letter at the boundary, not one second before",
            () =>
            {
                var mastery = Row("mastery-1", now);
                var atBoundary = Row("standard-1", now - Aging);                                  // waited exactly the window
                var justBefore = Row("standard-2", now - Aging + TimeSpan.FromSeconds(1));         // one second short
                var owners = Owners("mastery-1");
                var boundaryFirst = WritingGradePriority.Order([mastery, atBoundary], owners, now, Aging)[0].Id == atBoundary.Id;
                var beforeSecond = WritingGradePriority.Order([mastery, justBefore], owners, now, Aging)[0].Id == mastery.Id;
                var strict = WritingGradePriority.Order([mastery, atBoundary], owners, now, TimeSpan.Zero)[0].Id == mastery.Id;
                var ok = boundaryFirst && beforeSecond && strict;
                return (ok, $"at boundary: {(boundaryFirst ? "standard first" : "WRONG")}; 1 s before: {(beforeSecond ? "mastery first" : "WRONG")}; aging 0 = strict: {(strict ? "mastery first" : "WRONG")}");
            });

        Sync("S6", "A re-queued Mastery letter stays priority; once ownership is removed it is a normal letter again",
            () =>
            {
                var standard = Row("standard-1", now.AddMinutes(-5));
                var original = Row("mastery-1", now.AddMinutes(-2));
                // The same logical row after an automatic re-queue: same id and SubmittedAt, due later (back-off).
                var later = now.AddMinutes(2);
                var requeued = original with { DueAt = later };
                var owners = Owners("mastery-1");
                var before = WritingGradePriority.Order([standard, original], owners, now, Aging)[0].Id == original.Id;
                var after = WritingGradePriority.Order([standard, requeued], owners, later, Aging)[0].Id == original.Id;
                var removed = WritingGradePriority.Order([standard, requeued], NoOwners, later, Aging)[0].Id == standard.Id;
                var lane = WritingGradePriority.LaneOf(true, true) == WritingGradePriority.PriorityLane
                           && WritingGradePriority.LaneOf(true, false) == WritingGradePriority.NormalLane;
                var ok = before && after && removed && lane;
                return (ok, $"before re-queue: {(before ? "priority" : "WRONG")}; after: {(after ? "priority" : "WRONG")}; ownership removed: {(removed ? "normal" : "WRONG")}; lane rule: {(lane ? "ok" : "WRONG")}");
            });

        Sync("S7", "The 15-minute release hold is identical for both lanes: held at 14:59, released at 15:00",
            () =>
            {
                var submitted = now.AddHours(-2);
                var window = WritingGradeTimings.ResultReleaseWindow;
                var hold = true;
                var details = new List<string>();
                var ok = hold;
                foreach (var lane in new[] { WritingGradePriority.PriorityLane, WritingGradePriority.NormalLane })
                {
                    // Describe has no lane input at all: priority can never shorten the window.
                    var early = WritingResultRelease.Describe(
                        WritingSubmissionStatuses.Graded, submitted, unrestricted: false, now: submitted + window - TimeSpan.FromSeconds(1));
                    var due = WritingResultRelease.Describe(
                        WritingSubmissionStatuses.Graded, submitted, unrestricted: false, now: submitted + window);
                    var laneOk = early.State == WritingResultRelease.Held && due.State == WritingResultRelease.Released;
                    ok &= laneOk;
                    details.Add($"{lane}: 1 s before the window {early.State}, at the window {due.State}");
                }

                return (ok, $"window {window.TotalMinutes:0.##} min (admin setting); " + string.Join("; ", details));
            });

        results.Add(await GateCaseAsync(ct));

        Sync("S9", "Kill switch off: every run is the normal lane (no header, legacy order)",
            () =>
            {
                var off = WritingGradePriority.LaneOf(false, true);
                var on = WritingGradePriority.LaneOf(true, true);
                var flag = WritingGradePriority.FlagKey == "writing_priority_queue";
                return (off == WritingGradePriority.NormalLane && on == WritingGradePriority.PriorityLane && flag,
                    $"switch off + Mastery owner = {off}; switch on + Mastery owner = {on}; flag {WritingGradePriority.FlagKey}");
            });

        Sync("S10", "Lane header contract: the priority request leaves the request fingerprint unchanged and never reaches a public vendor",
            () =>
            {
                var plain = new AiGatewayRequest { FeatureCode = AiFeatureCodes.WritingGrade, UserId = "self-check", UserInput = "x" };
                var priority = plain with { LanePriority = true };
                var sameHash = CoordinatedAiGatewayService.BuildRequestHash(plain)
                               == CoordinatedAiGatewayService.BuildRequestHash(priority);
                var kept = (priority with { Provider = "writing-claude-sub", ResourceVersion = 100_000 }).LanePriority;
                var header = WritingSubscriptionProviderDefaults.LaneHeaderName == "x-oet-lane"
                             && WritingSubscriptionProviderDefaults.LanePriorityValue == "priority";
                var markerOnly = WritingSubscriptionProviderDefaults.IsMarkerKey(WritingSubscriptionProviderDefaults.MarkerKey)
                                 && !WritingSubscriptionProviderDefaults.IsMarkerKey("sk-ant-example");
                var ok = sameHash && kept && header && markerOnly;
                return (ok, $"fingerprint unchanged: {sameHash}; survives per-attempt copies: {kept}; header x-oet-lane=priority: {header}; sidecar marker key only: {markerOnly}");
            });

        var sorted = results.OrderBy(r => r.Id.Length).ThenBy(r => r.Id, StringComparer.Ordinal).ToList();
        var passCount = sorted.Count(r => r.Passed);
        return new SelfCheckReport(now, sorted.Count, passCount, sorted.Count - passCount, sorted);
    }

    /// <summary>
    /// S8: the REAL <see cref="CodexReviewerGate"/> class, built as a private instance (capacity 1, its own metrics, so the
    /// production gate and counters are never touched). A priority waiter that queued AFTER a standard waiter is granted
    /// first; cancelling a priority waiter never blocks the standard waiter.
    /// </summary>
    private static async Task<CaseResult> GateCaseAsync(CancellationToken ct)
    {
        const string Id = "S8";
        const string Name = "Reviewer gate (capacity 1): a priority waiter queued after a standard waiter is granted first; cancelling it never blocks the standard waiter";
        try
        {
            var gate = new CodexReviewerGate(capacity: 1, maxQueueWaitSeconds: 30, metrics: new ReviewerQueueMetrics());
            var timeout = TimeSpan.FromSeconds(5);

            // Part 1: standard waits first, priority second, the slot frees: priority is granted first.
            var holder = await gate.WaitAsync("writing", "self-check-holder", ct);
            var standardTask = gate.WaitAsync("writing", "self-check-standard", ct);
            var priorityTask = gate.WaitAsync("writing", "self-check-priority", ct, priority: true);
            holder.Dispose();
            var first = await Task.WhenAny(standardTask, priorityTask).WaitAsync(timeout, ct);
            var priorityFirst = object.ReferenceEquals(first, priorityTask) && !standardTask.IsCompleted;
            var priorityPermit = await priorityTask.WaitAsync(timeout, ct);
            priorityPermit.Dispose(); // frees the slot: the standard waiter now runs
            var standardPermit = await standardTask.WaitAsync(timeout, ct);
            standardPermit.Dispose();

            // Part 2: a cancelled priority waiter is skipped; the standard waiter still gets the slot.
            var holder2 = await gate.WaitAsync("writing", "self-check-holder-2", ct);
            using var cancel = new CancellationTokenSource();
            var cancelledTask = gate.WaitAsync("writing", "self-check-cancelled", cancel.Token, priority: true);
            var standard2Task = gate.WaitAsync("writing", "self-check-standard-2", ct);
            cancel.Cancel();
            var cancelledSkipped = false;
            try
            {
                (await cancelledTask.WaitAsync(timeout, ct)).Dispose();
            }
            catch (OperationCanceledException)
            {
                cancelledSkipped = true;
            }

            holder2.Dispose();
            var standard2Permit = await standard2Task.WaitAsync(timeout, ct);
            standard2Permit.Dispose();

            var ok = priorityFirst && cancelledSkipped;
            return new CaseResult(Id, Name, ok,
                $"priority granted before the earlier standard waiter: {priorityFirst}; cancelled priority waiter skipped and standard waiter granted: {cancelledSkipped}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new CaseResult(Id, Name, false, "check crashed: " + ex.GetType().Name);
        }
    }
}
