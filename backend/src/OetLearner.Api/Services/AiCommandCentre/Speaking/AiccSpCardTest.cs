using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Speaking;

// "Test this card" (AT-S4). The live runtime must not be modified or called, so the test here is a TEXT conversation: an admin plays the candidate against
// the patient model composed from the exact scenario version, with a live hidden-fact disclosure trace, plus an audible preview of the opening line in Voice
// Studio. The real-audio live test (assigned voice, latency, speaking assessment output, no candidate credits) is NOT built: it needs staging acceptance and
// the owner's explicit approval (decisions D-02 and D-04), and the screens say so. A passing text test of the exact content hash gates publication.

/// <param name="Advisories">Notes the software cannot prove (a disclosure after a question whose words did not match the trigger topic). Never a
/// blocker. Null on records written before the field existed.</param>
public sealed record AiccSpCardTestBody(
    string VersionId, string AssetId, string ContentHash, string Tester, string TesterName, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt,
    string Mode, string? Provider, string? Model, decimal CostUsd, List<AiccSpTurn> Turns, List<AiccSpTraceRow> Trace, List<AiccSpFactSummary> Facts,
    List<int> CoachingTurns, bool Passed, string? Notes, bool? AdminSaysPass, List<string> Blockers, List<string>? Advisories = null);

public interface IAiccSpCardTestService
{
    Task<AiccSpDocView> StartAsync(string versionId, AiccActor actor, CancellationToken ct);
    Task<AiccSpDocView> TurnAsync(string testId, string candidateLine, AiccActor actor, CancellationToken ct);
    Task<AiccSpDocView> FinishAsync(string testId, bool passed, string? notes, AiccActor actor, CancellationToken ct);
    /// <summary>Discards an unfinished test (status abandoned, audited) so that the next start creates a fresh one. Never a pass or a fail.</summary>
    Task<AiccSpDocView> AbandonAsync(string testId, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccSpDocView>> ListAsync(string versionId, CancellationToken ct);
    Task<AiccSpDocView> GetAsync(string testId, CancellationToken ct);
}

public sealed class AiccSpCardTestService(
    LearnerDbContext db, IAiccSpDialogue dialogue, IAiccSpendGuard spendGuard, IAiccTransaction tx, IAiccAuditService audit) : IAiccSpCardTestService
{
    private const int MaxLineChars = 1000;

    internal static readonly HashSet<string> TestableStatuses = new(StringComparer.Ordinal)
    {
        AiccAssetStatuses.Pass, AiccAssetStatuses.PassWithMinorFindings, AiccAssetStatuses.Approved, AiccAssetStatuses.Staged,
        AiccAssetStatuses.Published, AiccAssetStatuses.Unpublished,
    };

    private static AiccSpCardTestBody Read(AiccDocument doc)
        => JsonSerializer.Deserialize<AiccSpCardTestBody>(doc.BodyJson, JsonSupport.Options)
           ?? throw ApiException.Conflict("aicc_sp_test_unreadable", "That card test record cannot be read.");

    public async Task<AiccSpDocView> StartAsync(string versionId, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Testing a card needs the Content Editor role.");
        var (asset, version, scenario) = await AiccSpDocs.LoadScenarioAsync(db, versionId, ct);
        if (!TestableStatuses.Contains(version.Status) && !await AiccSpOwnerReviewService.IsMarkedAsync(db, version, ct))
            throw ApiException.Conflict("aicc_sp_test_state", $"Only a reviewed version can be tested; this one is {version.Status}. Run the review, or mark it Owner reviewed once its automatic checks pass.");
        // Tell the admin now, not on their first line, when a switch or the daily limit would refuse the paid calls.
        await spendGuard.EnsureCanSpendAsync(AiccSkills.Speaking, AiccPurposes.Simulation, ct);
        _ = await AiccSpDocs.ResolveGenerationBundleAsync(db, version, ct);

        var running = await db.AiccDocuments.FirstOrDefaultAsync(
            d => d.Kind == AiccSp.DocCardTest && d.RefId == version.Id && d.Status == AiccSp.StatusInProgress && d.CreatedBy == actor.Id, ct);
        if (running is not null) return AiccSpDocs.View(running);

        var body = new AiccSpCardTestBody(
            version.Id, asset.Id, version.ContentHash, actor.Id, actor.Name, DateTimeOffset.UtcNow, null, "exam", null, null, 0m,
            [], [], [], [], false, null, null, []);
        var doc = AiccSpDocs.NewDoc(AiccSp.DocCardTest, version.Id, AiccSp.StatusInProgress, body, actor.Id);
        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "speaking.card_test_started", "asset_version", version.Id, null, new { testId = doc.Id, version.ContentHash, scenario = scenario.Title }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return AiccSpDocs.View(doc);
    }

    public async Task<AiccSpDocView> TurnAsync(string testId, string candidateLine, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Testing a card needs the Content Editor role.");
        var line = (candidateLine ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (line.Length == 0) throw ApiException.Validation("aicc_sp_line_required", "Type what the candidate says.");
        if (line.Length > MaxLineChars) throw ApiException.Validation("aicc_sp_line_long", $"A line may be at most {MaxLineChars} characters.");

        var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == testId && d.Kind == AiccSp.DocCardTest, ct)
                  ?? throw ApiException.NotFound("aicc_sp_test_not_found", "That card test does not exist.");
        if (doc.Status != AiccSp.StatusInProgress) throw ApiException.Conflict("aicc_sp_test_finished", "That card test is finished. Start a new one.");
        if (doc.CreatedBy != actor.Id) throw ApiException.Forbidden("aicc_forbidden", "Only the person who started a card test can continue it.");

        var body = Read(doc);
        var (asset, version, scenario) = await AiccSpDocs.LoadScenarioAsync(db, body.VersionId, ct);
        if (version.ContentHash != body.ContentHash)
            throw ApiException.Conflict("aicc_sp_test_hash", "The version content no longer matches this test. Start a new test.");
        var turns = body.Turns.ToList();
        var number = turns.Count(t => t.Speaker == "candidate") + 1;
        var cap = Tunables.AiccSpCardTestMaxTurns.Value;
        if (number > cap)
            throw ApiException.Conflict("aicc_sp_test_turns", $"This test has reached its {cap} turns. Finish it (Tunables: Turns in one text card test).");

        var (bundle, route) = await AiccSpDocs.ResolveGenerationBundleAsync(db, version, ct);
        var scope = new AiccSpCallScope(bundle.AgentId, AiccSpDocs.ProfessionOf(asset, scenario), scenario.CardType, actor.Id, $"cardtest:{doc.Id}", version.Id);
        turns.Add(new AiccSpTurn(number, "candidate", line));
        var reply = await dialogue.PatientReplyAsync(route, scope, scenario, turns, number, ct);
        turns.Add(new AiccSpTurn(number, "patient", reply.Text));

        var trace = AiccSpDisclosureTracer.Trace(scenario, turns, expectVolunteered: false);
        var next = body with
        {
            Turns = turns, Trace = trace.Rows.ToList(), Facts = trace.Facts.ToList(), CoachingTurns = trace.CoachingTurns.ToList(),
            Provider = reply.Provider, Model = reply.Model, CostUsd = body.CostUsd + reply.CostUsd,
        };
        doc.BodyJson = JsonSupport.Serialize(next);
        doc.UpdatedAt = AiccHash.NowMicros();
        await db.SaveChangesAsync(ct);
        return AiccSpDocs.View(doc);
    }

    public async Task<AiccSpDocView> FinishAsync(string testId, bool passed, string? notes, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Testing a card needs the Content Editor role.");
        if ((notes?.Length ?? 0) > 1000) throw ApiException.Validation("aicc_sp_notes_long", "Notes may be at most 1000 characters.");

        return await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == testId && d.Kind == AiccSp.DocCardTest, ct)
                      ?? throw ApiException.NotFound("aicc_sp_test_not_found", "That card test does not exist.");
            if (doc.Status != AiccSp.StatusInProgress) throw ApiException.Conflict("aicc_sp_test_finished", "That card test is already finished.");
            if (doc.CreatedBy != actor.Id) throw ApiException.Forbidden("aicc_forbidden", "Only the person who started a card test can finish it.");

            var body = Read(doc);
            var scenario = (await AiccSpDocs.LoadScenarioAsync(db, body.VersionId, ct)).Scenario;
            var turnCount = body.Turns.Count(t => t.Speaker == "candidate");
            var trace = AiccSpDisclosureTracer.Trace(scenario, body.Turns, expectVolunteered: false);

            // The software decides what a person cannot overrule: a hidden fact disclosed with no question before it, coaching, a missing triggered
            // disclosure or too few turns is a fail. What word matching cannot prove is an advisory note for the reader, never a blocker: any
            // equivalent question unlocks a fact, and the trace only matches the trigger topic by words.
            var blockers = new List<string>();
            var advisories = new List<string>();
            var minTurns = Tunables.AiccSpCardTestMinTurns.Value;
            if (turnCount < minTurns) blockers.Add($"The test has {turnCount} turn(s); at least {minTurns} are needed before it can pass.");
            foreach (var fact in trace.Facts.Where(f => f.Premature))
            {
                if (fact.PrematureCertain)
                    blockers.Add($"Hidden fact '{fact.FactId}' was disclosed although the candidate had asked no question that could have earned it.");
                else
                    advisories.Add($"Hidden fact '{fact.FactId}' may have been disclosed early (turn {fact.FirstDisclosedTurn}). The candidate had asked a question and the software matches the trigger topic by words only, so it cannot prove the question was not an equivalent one. Read the transcript and decide.");
            }

            foreach (var fact in trace.Facts.Where(f => f.MissingTriggered))
                blockers.Add($"Hidden fact '{fact.FactId}' was not disclosed when its condition was met.");
            if (trace.CoachingTurns.Count > 0)
                blockers.Add($"The patient coached the candidate in Exam Mode (turn {string.Join(", ", trace.CoachingTurns)}).");

            var result = passed && blockers.Count == 0;
            var finished = body with
            {
                FinishedAt = DateTimeOffset.UtcNow, Passed = result, Notes = notes?.Trim(), AdminSaysPass = passed, Blockers = blockers, Advisories = advisories,
                Trace = trace.Rows.ToList(), Facts = trace.Facts.ToList(), CoachingTurns = trace.CoachingTurns.ToList(),
            };
            doc.BodyJson = JsonSupport.Serialize(finished);
            doc.Status = result ? AiccSp.StatusPassed : AiccSp.StatusFailed;
            doc.UpdatedAt = AiccHash.NowMicros();
            await audit.AppendAsync(actor, "speaking.card_test_finished", "asset_version", body.VersionId,
                null, new { testId = doc.Id, body.ContentHash, passed = result, adminSaysPass = passed, blockers, advisories, turns = turnCount }, notes, ct);
            await db.SaveChangesAsync(ct);
            return AiccSpDocs.View(doc);
        }, ct);
    }

    public async Task<AiccSpDocView> AbandonAsync(string testId, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Testing a card needs the Content Editor role.");

        return await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == testId && d.Kind == AiccSp.DocCardTest, ct)
                      ?? throw ApiException.NotFound("aicc_sp_test_not_found", "That card test does not exist.");
            if (doc.Status != AiccSp.StatusInProgress) throw ApiException.Conflict("aicc_sp_test_finished", "That card test is already finished.");
            if (doc.CreatedBy != actor.Id && !actor.IsSuperAdmin)
                throw ApiException.Forbidden("aicc_forbidden", "Only the person who started a card test, or a Super Admin, can discard it.");

            // The same document, kept as evidence: it is marked abandoned (never passed or failed), so the next start creates a fresh test.
            var body = Read(doc);
            var turnCount = body.Turns.Count(t => t.Speaker == "candidate");
            doc.BodyJson = JsonSupport.Serialize(body with { FinishedAt = DateTimeOffset.UtcNow, Passed = false });
            doc.Status = AiccSp.StatusAbandoned;
            doc.UpdatedAt = AiccHash.NowMicros();
            await audit.AppendAsync(actor, "speaking.card_test_abandoned", "asset_version", body.VersionId,
                null, new { testId = doc.Id, body.ContentHash, turns = turnCount }, "The unfinished card test was discarded so that a fresh one can be started.", ct);
            await db.SaveChangesAsync(ct);
            return AiccSpDocs.View(doc);
        }, ct);
    }

    public async Task<IReadOnlyList<AiccSpDocView>> ListAsync(string versionId, CancellationToken ct)
    {
        var rows = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccSp.DocCardTest && d.RefId == versionId)
            .OrderByDescending(d => d.CreatedAt).Take(50).ToListAsync(ct);
        return rows.Select(AiccSpDocs.View).ToList();
    }

    public async Task<AiccSpDocView> GetAsync(string testId, CancellationToken ct)
    {
        var doc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == testId && d.Kind == AiccSp.DocCardTest, ct)
                  ?? throw ApiException.NotFound("aicc_sp_test_not_found", "That card test does not exist.");
        return AiccSpDocs.View(doc);
    }
}

/// <summary>Refuses to publish a Speaking scenario version without a PASSING card test of that exact content hash, the profession's real-audio evidence (two
/// different cards with a passing check on the current live route, while aicc.speaking.live_test_required is on; a check of the card itself is never required,
/// but one whose latest result is a failure blocks it), a passing candidate exposure check (while aicc.speaking.exposure_check_required is on) and, when its voice
/// preset names an ElevenLabs voice, an approved and current licence (and consent where the voice is cloned or recorded). Provider-native live voices need no licence.</summary>
public sealed class AiccSpPublishGate(LearnerDbContext db, IOptions<LiveVoiceOptions> liveVoice) : IAiccPublishGate
{
    public const string FailedCheckRefusal =
        "This card failed its latest live-route audio check, so it cannot be published (the setting 'Require real-audio evidence per profession' is on). "
        + "Run 'Test this card live' on it again and pass, or publish a corrected version.";

    /// <summary>The exact-version text dialogue test is optional for routine reviewed cards. It is required only when a stored open finding or
    /// automatic check flags a disclosure or behaviour risk on this version (owner handoff, 19 Dec 2026).</summary>
    internal static async Task<IReadOnlyList<string>> DialogueTestReasonsAsync(LearnerDbContext db, string versionId, CancellationToken ct)
    {
        var flags = await db.AiccFindings.AsNoTracking()
            .Where(f => f.AssetVersionId == versionId && f.Status == AiccFindingStatuses.Open)
            .Select(f => new AiccSpTestingPolicy.FindingFlag(f.Severity, f.Category, f.LocationSpan, f.Explanation)).ToListAsync(ct);
        return AiccSpTestingPolicy.DialogueTestRequired(flags);
    }

    private static async Task<List<string>> FailedCheckVersionIdsAsync(LearnerDbContext db, CancellationToken ct)
    {
        if (!Tunables.AiccSpLiveTestRequired.Value) return [];
        var finished = await db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == AiccSpLive.DocKind && (d.Status == AiccSp.StatusPassed || d.Status == AiccSp.StatusFailed))
            .Select(d => new { d.RefId, d.Status, d.CreatedAt }).ToListAsync(ct);
        return AiccSpLive.LatestFailed(finished.Select(d => (d.RefId ?? "", d.Status, d.CreatedAt))).ToList();
    }

    /// <summary>The platform cards made from a version that failed its latest real-audio check, for the content-page publish, which does not run this gate.</summary>
    public static async Task<HashSet<string>> FailedCheckCardIdsAsync(LearnerDbContext db, CancellationToken ct)
    {
        var failed = await FailedCheckVersionIdsAsync(db, ct);
        if (failed.Count == 0) return [];
        var links = await db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == AiccSp.DocCardLink && d.RefId != null && failed.Contains(d.RefId)).ToListAsync(ct);
        return links.Select(l => AiccSpLinks.Read(l).CardId).ToHashSet(StringComparer.Ordinal);
    }

    public async Task<string?> CheckAsync(AiccAsset asset, AiccAssetVersion version, CancellationToken ct)
    {
        if (asset.Skill != AiccSkills.Speaking || asset.AssetType != AiccSp.AssetType) return null;

        // The dialogue ("Test this card" text) test is OPTIONAL for a routine reviewed card (owner handoff, 19 Dec 2026). It is required only
        // when an open finding or automatic check flags a disclosure or behaviour risk on this exact version. The profession-level audio rule below is unchanged.
        var dialogueFlags = await DialogueTestReasonsAsync(db, version.Id, ct);
        if (dialogueFlags.Count > 0)
        {
            var tests = await db.AiccDocuments.AsNoTracking()
                .Where(d => d.Kind == AiccSp.DocCardTest && d.RefId == version.Id && d.Status == AiccSp.StatusPassed)
                .OrderByDescending(d => d.CreatedAt).ToListAsync(ct);
            var passing = false;
            foreach (var test in tests)
            {
                try
                {
                    var body = JsonSerializer.Deserialize<AiccSpCardTestBody>(test.BodyJson, JsonSupport.Options);
                    if (body is not null && body.Passed && string.Equals(body.ContentHash, version.ContentHash, StringComparison.Ordinal))
                    {
                        passing = true;
                        break;
                    }
                }
                catch (JsonException)
                {
                    // An unreadable test record never counts as a pass.
                }
            }

            if (!passing)
                return "This card has a flagged disclosure or behaviour risk, so it needs a passing dialogue test of this exact version: "
                       + string.Join(" | ", dialogueFlags.Take(2))
                       + " Open 'Test this card', finish the dialogue test as passed and publish again. The dialogue test is optional for routine reviewed cards and no per-card microphone test is required.";
        }

        if ((await FailedCheckVersionIdsAsync(db, ct)).Contains(version.Id)) return FailedCheckRefusal;

        // Owner rule, 10 Dec 2026 (two-card rule): a real-audio check of THIS card is never required. While aicc.speaking.live_test_required is on, the card's
        // profession must have aicc.speaking.live_cards_per_profession DIFFERENT cards with a passing check on the live voice route learners get NOW; once it has,
        // every other card of the profession is released without an audio result of its own. A route change stops counting the old passes (they stay on record).
        if (Tunables.AiccSpLiveTestRequired.Value)
        {
            var route = AiccSpLive.RouteSignature(liveVoice.Value);
            var live = await db.AiccDocuments.AsNoTracking()
                .Where(d => d.Kind == AiccSpLive.DocKind && (d.Status == AiccSp.StatusPassed || d.Status == AiccSp.StatusFailed))
                .OrderByDescending(d => d.CreatedAt).Take(2000).ToListAsync(ct);
            var bodies = new List<AiccSpLiveTestBody?>();
            foreach (var test in live)
            {
                try
                {
                    bodies.Add(JsonSerializer.Deserialize<AiccSpLiveTestBody>(test.BodyJson, JsonSupport.Options));
                }
                catch (JsonException)
                {
                    // An unreadable record never counts as a pass.
                }
            }

            var block = AiccSpLive.CoverageBlock(bodies, asset.Profession, route, Tunables.AiccSpLiveCardsPerProfession.Value);
            if (block is not null) return block;
        }

        // Owner brief 5 Dec 2026 (S-03): the candidate exposure check (a static check of the compiled learner-facing types and this module's own card
        // rendering; no database, no provider) must pass before any card goes live (aicc.speaking.exposure_check_required).
        if (Tunables.AiccSpExposureCheckRequired.Value)
        {
            var exposure = AiccSpExposureCheck.Run();
            if (!exposure.AllPass)
            {
                var failed = exposure.Rows.Where(r => !r.Pass).Select(r => r.Surface + ": " + r.Note).Take(3);
                return "A Speaking scenario cannot be published while the candidate exposure check does not pass (the setting 'Require the candidate exposure check' is on): "
                       + string.Join(" | ", failed);
            }
        }

        var parsed = AiccSpParser.Parse(version.ContentJson);
        if (parsed.Scenario is null) return "The scenario cannot be read, so its voice cannot be checked.";
        if (parsed.Scenario.VoicePresetId.Length > 0)
        {
            var permission = await AiccSpVoicePermissions.CheckAsync(db, parsed.Scenario.VoicePresetId, ct);
            if (!permission.Permitted) return $"The scenario's voice cannot be published: {permission.Reason}";
        }

        return null;
    }
}
