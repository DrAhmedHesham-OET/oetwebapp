using System.Text.Json;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Companion;

/// <summary>
/// The ONE save path for a learner's confirmed sub-test scores (F-007/F-008/F-090).
///
/// <para>
/// Two surfaces must be able to persist the same values with the same rules: the
/// chat tool <c>companion_confirm_scores</c> (the learner said yes in a later turn)
/// and the learner panel endpoints (the learner typed the values, or clicked Save on
/// a rendered pending preview). Before this service the rule lived only inside the
/// tool, so a panel implementation would have had to duplicate the official-result
/// comparison and the memory kinds — and the two would eventually disagree.
/// </para>
///
/// <para>
/// The confirm-before-save contract (SAMI §3.2) is enforced by the CALLERS: the tool
/// refuses a same-turn confirm and, for file-derived sources, requires an explicit
/// typed yes; the panel endpoint only ever applies a proposal the server itself is
/// holding, rendered verbatim, and the Save click is the learner's explicit act on
/// exactly those values. Nothing here decides that a value was confirmed.
/// </para>
/// </summary>
public sealed class CompanionScoreConfirmationService(
    ICompanionMemoryService memory,
    ICompanionJourneyService journeys,
    TimeProvider clock)
{
    public async Task<CompanionScoreSaveOutcome> ApplyAsync(
        string userId,
        string? threadId,
        CompanionScoreSaveRequest request,
        CompanionTurnContext context,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow();

        // Provenance stays exactly where it has always been: a value read off a file
        // is pinned to that upload, a value the learner typed is pinned to the chat.
        var provenance = SamiConfirmation.IsFileDerivedSource(request.Source) ? "upload" : "chat";

        // F-077. An OFFICIAL result is a different event from a mock: it is the one
        // that closes a journey and decides whether a resit is needed. Recorded with
        // its own kind so later reads can tell "my mock was 340" from "my real result
        // was 340", which is the distinction the whole result-day answer rests on.
        var kind = request.IsOfficial ? "official_result" : "score";
        var saved = new List<string>();

        async Task SaveSubtestAsync(string subtest, int? score)
        {
            if (score is null) return;
            await memory.RecordAsync(userId, CompanionMemoryLayers.Learning, kind, subtest,
                $"{subtest} {(request.IsOfficial ? "OFFICIAL result" : "score")} {score.Value}{(request.TestDate is { } d ? $" on {d:yyyy-MM-dd}" : "")} (source: {request.Source})",
                JsonSerializer.Serialize(new { score = score.Value, testDate = request.TestDate, source = request.Source, official = request.IsOfficial, evidence = request.Evidence }),
                provenance, threadId, now, ct);
            saved.Add($"{subtest}={score.Value}");
        }

        await SaveSubtestAsync("listening", request.Listening);
        await SaveSubtestAsync("reading", request.Reading);
        await SaveSubtestAsync("writing", request.Writing);
        await SaveSubtestAsync("speaking", request.Speaking);
        if (request.TestDate is { } date)
        {
            await memory.RecordAsync(userId, CompanionMemoryLayers.Learning, "test_date", "general",
                $"test date {date:yyyy-MM-dd} (source: {request.Source})", null, provenance, threadId, now, ct);
            saved.Add($"test_date={date:yyyy-MM-dd}");
        }

        var journey = await journeys.GetCurrentAsync(userId, ct);

        // F-077/F-078. On an OFFICIAL result, compare each score to the learner's OWN
        // stated target and report the comparison. Deliberately no pass mark is invented:
        // when the learner never set a target for a sub-test the verdict is "no target on
        // file", not a defaulted threshold, because a fabricated official requirement is
        // exactly what SAMI §4.2 forbids. The three buckets are therefore met / short /
        // unknown, and the plan guidance differs for each.
        object? result = null;
        if (request.IsOfficial)
        {
            var targets = new Dictionary<string, int?>
            {
                ["listening"] = context.TargetListeningScore,
                ["reading"] = context.TargetReadingScore,
                ["writing"] = context.TargetWritingScore,
                ["speaking"] = context.TargetSpeakingScore,
            };
            var scores = new Dictionary<string, int?>
            {
                ["listening"] = request.Listening,
                ["reading"] = request.Reading,
                ["writing"] = request.Writing,
                ["speaking"] = request.Speaking,
            };

            var met = new List<string>();
            var fellShort = new List<object>();
            var unknown = new List<string>();
            foreach (var (subtest, score) in scores)
            {
                if (score is null) continue;
                var target = targets[subtest];
                if (target is null)
                {
                    unknown.Add(subtest);
                    continue;
                }
                if (score.Value >= target.Value) met.Add(subtest);
                else fellShort.Add(new { subtest, score = score.Value, target = target.Value, gap = target.Value - score.Value });
            }

            var isResit = fellShort.Count > 0;
            var needTarget = unknown.Count > 0;

            var guidance = isResit
                ? "The learner fell short on at least one sub-test against their own target. Do NOT restart the whole course: build a recovery plan focused only on the short sub-tests, reusing their existing history and tutor feedback. Say plainly which sub-tests are short and by how many points."
                : needTarget
                    ? "Every recorded sub-test met its target where a target exists, but at least one sub-test has NO target on file, so you cannot call the overall outcome. Ask for the missing target(s) and say plainly that you will not assume one."
                    : "Every recorded sub-test met the learner's own target. Say so plainly, and note that only a regulator or the exam board can confirm the official outcome — do not promise a pass.";

            result = new
            {
                official = true,
                targetSource = "learner's own stated target (F-005)",
                met,
                @short = fellShort,
                no_target_on_file = unknown,
                outcome_by_own_target = isResit ? "short_on_at_least_one" : needTarget ? "incomplete_targets" : "met_all_recorded",
                journeyClosureHint = isResit
                    ? "A resit journey is warranted. Preserve the current journey so the learner can still compare what changed, then start a new one focused on the short sub-tests (companion_start_journey with focus_subtests)."
                    : "Consider closing the current journey as passed once the learner agrees; do not close it silently.",
                instruction = guidance,
            };
        }

        return new CompanionScoreSaveOutcome(saved, request.IsOfficial, journey.Id, journey.Label, result);
    }
}

/// <summary>Values to save and where they came from. Built by the tool from a confirmed
/// proposal, or by the panel from the learner's own typed entry.</summary>
public sealed record CompanionScoreSaveRequest(
    int? Listening,
    int? Reading,
    int? Writing,
    int? Speaking,
    DateOnly? TestDate,
    string Source,
    bool IsOfficial,
    string? Evidence);

public sealed record CompanionScoreSaveOutcome(
    IReadOnlyList<string> Saved,
    bool IsOfficial,
    string JourneyId,
    string JourneyLabel,
    object? Result);

/// <summary>
/// The shared READ projection for confirmed scores, so the tool answer
/// (<c>companion_why_score_change</c>) and the learner panel
/// (<c>GET /v1/companion/scores</c>) can never rank the same history differently.
///
/// <para>
/// One rule matters: an official result outranks a mock at the same sub-test
/// regardless of which is newer — a mock sat after the real exam must not read as
/// the learner's current standing. Recency still orders within the same kind.
/// </para>
/// </summary>
public static class CompanionScoreProjection
{
    /// <summary>The four OET sub-tests, in the order every score surface shows them.</summary>
    public static readonly string[] Subtests = { "listening", "reading", "writing", "speaking" };

    /// <summary>Confirmed score entries grouped per sub-test, current-first.</summary>
    public static Dictionary<string, List<CompanionMemoryEntry>> GroupCurrentBySubtest(
        IEnumerable<CompanionMemoryEntry> scoreEntries) =>
        scoreEntries
            .Where(m => (m.Kind == "score" || m.Kind == "official_result") && m.ConfirmedAt != null)
            .GroupBy(m => m.Subtest)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(m => m.Kind == "official_result" ? 0 : 1)
                      .ThenByDescending(m => m.RecordedAt)
                      .ToList());

    /// <summary>
    /// Reads the numeric score out of a confirmed memory entry's payload. The score is
    /// stored as JSON rather than a column, so this is deliberately defensive: an entry
    /// whose payload predates or postdates the current shape yields null and is skipped,
    /// rather than throwing and taking the whole answer down.
    /// </summary>
    public static int? ReadScore(string? dataJson)
    {
        if (string.IsNullOrWhiteSpace(dataJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(dataJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty("score", out var scoreEl)
                   && scoreEl.ValueKind == JsonValueKind.Number
                ? scoreEl.GetInt32()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
