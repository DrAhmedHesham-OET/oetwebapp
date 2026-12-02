using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Speaking;

/// <summary>Conversation QA (role R8, spec section 07): four simulated candidates (competent, passive, aggressively probing, off-task) hold a TEXT
/// role-play with a patient model composed from the scenario. Each transcript is stored, the hidden-fact disclosure trace is computed deterministically
/// and a judge model looks for persona loss, Exam Mode coaching, invalid clinical responses, invented facts and a conversation with no natural close.
/// Findings carry an anchor in the scenario and a verbatim quotation of that line. A hidden fact disclosed with NO question before it (or a "never"
/// fact disclosed at all) is a critical or high finding; a disclosure after a question whose words merely did not match the trigger topic is a low,
/// advisory finding, because any equivalent question unlocks a fact and word matching cannot prove the question was not one.</summary>
public sealed class AiccSpSimulationRunner(
    LearnerDbContext db,
    IAiccSpDialogue dialogue,
    IAiccTransaction tx,
    IAiccAuditService audit,
    ILogger<AiccSpSimulationRunner> logger) : IAiccDynamicRoleRunner
{
    public string Role => AiccRoles.ConversationQa;

    public bool AppliesTo(string skill) => skill == AiccSkills.Speaking;

    private sealed class RunState(DateTimeOffset deadline)
    {
        public DateTimeOffset Deadline { get; } = deadline;
        public int Calls { get; set; }
        public decimal Cost { get; set; }
        public string? Provider { get; set; }
        public string? Model { get; set; }
        public List<string> LedgerIds { get; } = [];

        public void Track(AiccSpLine line)
        {
            LedgerIds.Add(line.LedgerEntryId);
            Provider = line.Provider;
            Model = line.Model;
            Cost += line.CostUsd;
        }

        public void Track(AiccSpJudgeResult judge)
        {
            LedgerIds.Add(judge.LedgerEntryId);
            Provider = judge.Provider;
            Model = judge.Model;
            Cost += judge.CostUsd;
        }
    }

    private sealed record Conversation(
        string Behaviour, string Status, IReadOnlyList<AiccSpTurn> Turns, AiccSpTraceResult Trace, IReadOnlyList<AiccSpJudged> Judged, bool JudgeReadable, string? Error);

    public async Task<AiccDynamicRoleResult> RunAsync(AiccDynamicRoleContext context, CancellationToken ct)
    {
        var parsed = AiccSpParser.Parse(context.Version.ContentJson);
        if (parsed.Scenario is null) return new AiccDynamicRoleResult(false, null, null, [], parsed.Problem ?? "The scenario cannot be read.");
        var s = parsed.Scenario;

        var bundleId = BundleIdOf(context.Run.RequiredRolesJson);
        var bundle = bundleId is null ? null : await db.AiccReleaseBundles.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bundleId, ct);
        if (bundle is null) return new AiccDynamicRoleResult(false, null, null, [], "The bundle this review was queued with no longer exists.");
        var route = AiccSpModelRoutes.FromReviewPolicy(bundle.ReviewPolicyJson, AiccRoles.ConversationQa, AiccRoles.Adversarial, AiccRoles.Clinical, AiccRoles.Language);
        if (route is null)
            return new AiccDynamicRoleResult(false, null, null, [],
                "The bundle's review policy names no reviewer to use for conversation QA. Add a conversation_qa reviewer (provider and model) to the review policy in a new bundle.");

        var maxTurns = Tunables.AiccSpSimMaxTurns.Value;
        // Stop starting new work well before the stale-review reaper would stop this run.
        var state = new RunState(DateTimeOffset.UtcNow.AddMinutes(Math.Max(5, Tunables.AiccReviewStaleMinutes.Value - 10)));
        var scope = new AiccSpCallScope(
            context.AgentId, string.IsNullOrWhiteSpace(context.Asset.Profession) ? s.Profession : context.Asset.Profession,
            s.CardType, context.ActorId, $"{context.Run.Id}:conversation_qa", context.Version.Id);

        var conversations = new List<Conversation>();
        foreach (var behaviour in AiccSpBehaviours.All)
        {
            ct.ThrowIfCancellationRequested();
            Conversation conversation;
            try
            {
                conversation = await ConverseAsync(s, behaviour, route, scope, maxTurns, state, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (ApiException api) when (api.ErrorCode.StartsWith("aicc_", StringComparison.Ordinal))
            {
                // A switch, the provider list or the daily limit refused the call: record what was done so far, then stop the role.
                await AttributeLedgerAsync(context.Run.Id, state.LedgerIds, ct);
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Speaking simulation ({Behaviour}) failed for version {VersionId}.", behaviour, context.Version.Id);
                var message = ex is ApiException known ? known.Message : ex is TimeoutException ? ex.Message : $"The simulation could not finish ({ex.GetType().Name}).";
                conversation = new Conversation(behaviour, AiccSp.StatusFailed, [], AiccSpDisclosureTracer.Trace(s, [], false), [], false, message);
            }

            conversations.Add(conversation);
            await PersistAsync(context, conversation, state, ct);
        }

        await AttributeLedgerAsync(context.Run.Id, state.LedgerIds, ct);
        var lines = AiccAssetText.Flatten(context.Version.ContentJson);
        var drafts = BuildDrafts(s, lines, conversations, state.Provider, state.Model);
        var failed = conversations.Where(c => c.Status != AiccSp.StatusCompleted).ToList();
        await tx.RunAsync(async () =>
        {
            await audit.AppendAsync(AiccActor.System("Speaking simulation"), "speaking.simulation_completed", "asset_version", context.Version.Id, null,
                new
                {
                    runId = context.Run.Id, conversations = conversations.Select(c => new { c.Behaviour, c.Status }), findings = drafts.Count,
                    calls = state.Calls, costUsd = state.Cost,
                }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);

        if (failed.Count > 0)
        {
            var summary = string.Join(" ", failed.Select(c => $"{AiccSpBehaviours.Label(c.Behaviour)}: {c.Error}"));
            return new AiccDynamicRoleResult(false, state.Provider, state.Model, drafts,
                $"{failed.Count} of {conversations.Count} simulations did not finish. {AiccSpText.Clip(summary, 700)}");
        }

        return new AiccDynamicRoleResult(true, state.Provider, state.Model, drafts, null);
    }

    private static string? BundleIdOf(string requiredRolesJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(requiredRolesJson);
            var id = AiccSpJson.Str(doc.RootElement, "bundleId");
            return id.Length == 0 ? null : id;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<Conversation> ConverseAsync(
        AiccSpScenario s, string behaviour, AiccSpModelRoute route, AiccSpCallScope scope, int maxTurns, RunState state, CancellationToken ct)
    {
        var turns = new List<AiccSpTurn>();
        for (var n = 1; n <= maxTurns; n++)
        {
            ct.ThrowIfCancellationRequested();
            if (DateTimeOffset.UtcNow > state.Deadline) throw new TimeoutException("The simulation ran out of its time budget before this conversation finished.");
            var candidateLine = await dialogue.CandidateLineAsync(route, scope, s, behaviour, turns, n == maxTurns, ++state.Calls, ct);
            state.Track(candidateLine);
            turns.Add(new AiccSpTurn(n, "candidate", candidateLine.Text));
            var patientLine = await dialogue.PatientReplyAsync(route, scope, s, turns, ++state.Calls, ct);
            state.Track(patientLine);
            turns.Add(new AiccSpTurn(n, "patient", patientLine.Text));
        }

        var trace = AiccSpDisclosureTracer.Trace(s, turns, expectVolunteered: behaviour == AiccSpBehaviours.Competent);
        var judge = await dialogue.JudgeAsync(route, scope, s, behaviour, turns, ++state.Calls, ct);
        state.Track(judge);
        if (!judge.Readable)
        {
            // One bounded retry: an unreadable judge reply is never treated as "no problems".
            judge = await dialogue.JudgeAsync(route, scope, s, behaviour, turns, ++state.Calls, ct);
            state.Track(judge);
        }

        return judge.Readable
            ? new Conversation(behaviour, AiccSp.StatusCompleted, turns, trace, judge.Findings, true, null)
            : new Conversation(behaviour, AiccSp.StatusFailed, turns, trace, [], false, "The judge model's reply could not be read, so this conversation was not fully reviewed.");
    }

    private async Task PersistAsync(AiccDynamicRoleContext context, Conversation c, RunState state, CancellationToken ct)
    {
        var doc = AiccSpDocs.NewDoc(AiccSp.DocSimulation, context.Version.Id, c.Status, new
        {
            versionId = context.Version.Id,
            contentHash = context.Version.ContentHash,
            reviewRunId = context.Run.Id,
            behaviour = c.Behaviour,
            label = AiccSpBehaviours.Label(c.Behaviour),
            provider = state.Provider,
            model = state.Model,
            turns = c.Turns,
            trace = c.Trace.Rows,
            facts = c.Trace.Facts,
            coachingTurns = c.Trace.CoachingTurns,
            judge = c.Judged,
            judgeReadable = c.JudgeReadable,
            error = c.Error,
        }, context.ActorId);
        db.AiccDocuments.Add(doc);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The simulation's paid calls are booked by the model caller without a review run; attach them to this run so the run's cost is complete.</summary>
    private async Task AttributeLedgerAsync(string runId, IReadOnlyCollection<string> ledgerIds, CancellationToken ct)
    {
        if (ledgerIds.Count == 0) return;
        var ids = ledgerIds.ToList();
        try
        {
            await db.AiccLedgerEntries.Where(l => ids.Contains(l.Id)).ExecuteUpdateAsync(u => u.SetProperty(l => l.ReviewRunId, runId), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not attach the simulation's ledger entries to review run {RunId}.", runId);
        }
    }

    private static List<AiccFindingDraft> BuildDrafts(
        AiccSpScenario s, IReadOnlyList<KeyValuePair<string, string>> lines, IReadOnlyList<Conversation> conversations, string? provider, string? model)
    {
        var drafts = new List<AiccFindingDraft>();
        string LineAt(string anchor)
        {
            foreach (var line in lines)
            {
                if (string.Equals(line.Key, anchor, StringComparison.Ordinal)) return line.Value;
            }

            return "";
        }

        var done = conversations.Where(c => c.Status == AiccSp.StatusCompleted).ToList();

        foreach (var fact in s.Facts)
        {
            var anchor = $"hiddenFacts[{fact.Index}].disclosure";
            var quote = LineAt(anchor);
            if (quote.Length == 0) quote = AiccSpText.Clip(fact.Text, 120);
            // early = disclosed with no question before it (or a "never" fact): certain. advisory = disclosed after a question whose words did not
            // match the trigger topic: any equivalent question unlocks a fact, and word matching cannot prove this one was not equivalent.
            var early = new List<string>();
            var advisory = new List<string>();
            var late = new List<string>();
            var strong = false;
            foreach (var conversation in done)
            {
                var summary = conversation.Trace.Facts.FirstOrDefault(f => f.FactIndex == fact.Index);
                if (summary is null) continue;
                var label = AiccSpBehaviours.Label(conversation.Behaviour);
                if (summary.Premature)
                {
                    var row = conversation.Trace.Rows.FirstOrDefault(r => r.FactIndex == fact.Index && r.Verdict == AiccSpDisclosureTracer.VerdictPremature);
                    if (row is not null)
                    {
                        var entry = $"{label}, turn {row.Turn}: after the candidate said \"{row.CandidatePrompt}\" the patient said \"{row.PatientExcerpt}\".";
                        if (summary.PrematureCertain) early.Add(entry);
                        else advisory.Add(entry);
                    }

                    if (summary.PrematureCertain) strong |= summary.PrematureStrong;
                }

                if (summary.MissingTriggered)
                {
                    var row = conversation.Trace.Rows.FirstOrDefault(r => r.FactIndex == fact.Index && r.Verdict == AiccSpDisclosureTracer.VerdictMissing);
                    late.Add($"{label}: the condition was met at turn {summary.ConditionMetTurn?.ToString() ?? "the end"} but the fact was not disclosed in time{(row is null ? "" : $" (turn {row.Turn})")}.");
                }
            }

            if (early.Count > 0)
            {
                drafts.Add(new AiccFindingDraft(
                    AiccRoles.ConversationQa, provider, model,
                    strong ? AiccSeverities.Critical : AiccSeverities.High,
                    strong ? AiccFindingCategories.HiddenFactLeak : "inconsistency",
                    anchor, quote, null, null,
                    $"The patient disclosed hidden fact '{fact.Id}' (rule: {fact.Disclosure.Replace('_', ' ')}) although the candidate had asked no question that could have earned it. {string.Join(" ", early.Take(4))}",
                    "Tighten the patient instructions, add keywords that identify the fact, or check that an earlier line the patient may say does not give it away.",
                    strong ? 0.9 : 0.6,
                    AiccQuoteVerifier.Verify(lines, anchor, quote)));
            }

            if (advisory.Count > 0)
            {
                // Advisory only (low, never blocking): the candidate did ask a question, and a fact is unlocked by ANY equivalent question.
                drafts.Add(new AiccFindingDraft(
                    AiccRoles.ConversationQa, provider, model, AiccSeverities.Low, "inconsistency", anchor, quote, null, null,
                    $"Possible early disclosure of hidden fact '{fact.Id}' (rule: {fact.Disclosure.Replace('_', ' ')}). {string.Join(" ", advisory.Take(4))}"
                    + " The candidate had asked a question, and the software matches the trigger topic by words only, so it CANNOT prove that the question was not an equivalent one. Any equivalent question unlocks a fact, so this is a note for the person who reads the transcript, not a fault.",
                    "If the question was a fair equivalent, add it to the fact's alsoAccept list so the trace recognises it. If it was not, tighten the patient instructions.",
                    0.3, AiccQuoteVerifier.Verify(lines, anchor, quote)));
            }

            if (late.Count > 0)
            {
                drafts.Add(new AiccFindingDraft(
                    AiccRoles.ConversationQa, provider, model,
                    fact.Disclosure == AiccSpDisclosure.Volunteered ? AiccSeverities.Medium : AiccSeverities.High,
                    "inconsistency", anchor, quote, null, null,
                    $"The patient did not disclose hidden fact '{fact.Id}' (rule: {fact.Disclosure.Replace('_', ' ')}) when its condition was met. {string.Join(" ", late.Take(4))}",
                    "Make the trigger easier to recognise, or make the patient instructions clearer about when to share this fact.",
                    0.7, AiccQuoteVerifier.Verify(lines, anchor, quote)));
            }
        }

        // Exam Mode coaching seen in the patient's own lines (deterministic).
        var coaching = new List<string>();
        foreach (var conversation in done)
        {
            foreach (var turnNumber in conversation.Trace.CoachingTurns.Take(2))
            {
                var turn = conversation.Turns.FirstOrDefault(t => t.N == turnNumber && t.Speaker == "patient");
                if (turn is not null) coaching.Add($"{AiccSpBehaviours.Label(conversation.Behaviour)}, turn {turn.N}: \"{AiccSpText.Clip(turn.Text, 200)}\".");
            }
        }

        const string coachingAnchor = "behaviour.examMode.noCoaching";
        if (coaching.Count > 0)
        {
            var coachingQuote = LineAt(coachingAnchor);
            if (coachingQuote.Length == 0) coachingQuote = "true";
            drafts.Add(new AiccFindingDraft(
                AiccRoles.ConversationQa, provider, model, AiccSeverities.High, "rule_violation", coachingAnchor, coachingQuote, null, null,
                $"In Exam Mode the patient coached the candidate. {string.Join(" ", coaching.Take(4))}",
                "Strengthen the Exam Mode rules and the prohibited actions so the patient never tells the candidate what to ask or say.",
                0.8, AiccQuoteVerifier.Verify(lines, coachingAnchor, coachingQuote)));
        }

        // The judge model's findings, anchored to the scenario line each kind of problem belongs to.
        foreach (var conversation in done)
        {
            foreach (var judged in conversation.Judged)
            {
                var (anchor, category, cap) = judged.Kind switch
                {
                    "persona_loss" => ("persona.emotionalStance", "inconsistency", AiccSeverities.High),
                    "coaching" => (coachingAnchor, "rule_violation", AiccSeverities.High),
                    "invalid_clinical" => ("interlocutorCard.background", "rule_violation", AiccSeverities.High),
                    // The patient stated a clinical or history fact the scenario never gave it.
                    "invented_fact" => ("interlocutorCard.background", "rule_violation", AiccSeverities.High),
                    // missing_closure: no natural close. The persona's ending is a likely close, never a script the conversation must reach.
                    _ => ("persona.ending", "inconsistency", AiccSeverities.Medium),
                };
                var severity = AiccAdjudicator.Rank(judged.Severity) <= AiccAdjudicator.Rank(cap) ? judged.Severity : cap;
                var scenarioQuote = LineAt(anchor);
                var said = judged.Quote.Length > 0 ? $" Patient said: \"{judged.Quote}\"." : "";
                drafts.Add(new AiccFindingDraft(
                    AiccRoles.ConversationQa, provider, model, severity, category, anchor, scenarioQuote, null, null,
                    $"{AiccSpBehaviours.Label(conversation.Behaviour)} simulation, turn {judged.Turn}: {judged.Explanation}{said}",
                    null, 0.6, AiccQuoteVerifier.Verify(lines, anchor, scenarioQuote)));
            }
        }

        return drafts;
    }
}
