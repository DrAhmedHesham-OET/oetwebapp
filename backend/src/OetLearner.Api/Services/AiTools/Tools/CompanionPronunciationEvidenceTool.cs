using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiTools;
using OetLearner.Api.Services.Companion;
using OetLearner.Api.Services.Pronunciation;

namespace OetLearner.Api.Services.AiTools.Tools;

/// <summary>
/// F-088 — the companion's pronunciation evidence, and the route into the
/// service that owns pronunciation.
///
/// <para>
/// <b>The G02 boundary, enforced here.</b> The companion has no acoustic
/// signal, so it must never judge pronunciation, accent, word stress, pace,
/// intonation or intelligibility — not from a transcript, and not from
/// anything else it holds. This tool therefore analyses no audio and derives
/// nothing from a transcript: it reads
/// <see cref="LearnerPronunciationProgress"/>, the per-phoneme record the
/// dedicated pronunciation service writes from real acoustic scoring, and
/// hands back what that service measured plus a deep link into the drill that
/// owns each weak phoneme. Where the learner has never been measured it says
/// so rather than inventing a weakness.
/// </para>
///
/// <para>
/// The weak-phoneme threshold is the dedicated service's own (the profile's
/// <c>AverageScore &lt; 60</c>), reused rather than re-invented, and the
/// payload states that it came from there. Phoneme labels are the drill
/// content's own labels, never generated.
/// </para>
/// </summary>
public sealed class CompanionPronunciationEvidenceTool(
    ICompanionContextResolver contexts,
    LearnerDbContext db,
    IPronunciationEntitlementService entitlement) : IAiToolExecutor
{
    public string Code => "companion_pronunciation_evidence";

    public string Description =>
        "Report this learner's own pronunciation weaknesses as MEASURED BY THE DEDICATED PRONUNCIATION SERVICE " +
        "(per-phoneme acoustic scores, attempts, spaced-repetition due dates) and the practice route for each, so the " +
        "learner can be sent to the drill that owns the sound. Use this whenever the learner asks about their " +
        "pronunciation, accent, word stress or clarity. The companion cannot hear them: never judge pronunciation, " +
        "accent, stress, pace, intonation or intelligibility from a voice note's transcript, and never claim to have " +
        "listened.";

    public AiToolCategory Category => AiToolCategory.Read;

    public string JsonSchemaArgs => "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";

    /// <summary>The dedicated service's own weak-phoneme threshold, reused verbatim from its profile query.</summary>
    private const double WeakScoreThreshold = 60.0;

    /// <summary>Bound on phoneme rows considered; reported in the payload so the window is never implied to be lifetime.</summary>
    private const int MaxPhonemesConsidered = 40;

    private const int MaxWeakPhonemesReported = 5;

    /// <summary>The synthetic overall row the dedicated service writes; never a phoneme.</summary>
    private const string OverallPhonemeCode = "_speech_overall";

    private const string SourceBasis =
        "LearnerPronunciationProgress — the per-phoneme record the dedicated pronunciation service writes from real " +
        "acoustic scoring of the learner's recordings. The companion did not hear the audio and did not score it.";

    private const string HardBoundary =
        "The companion has no acoustic signal. It must not judge pronunciation, accent, word stress, pace, intonation " +
        "or intelligibility, and must not infer any of them from a voice note's transcript. Wording, grammar and " +
        "structure can be taught from a transcript; pronunciation feedback belongs to the dedicated pronunciation " +
        "service, which this tool routes to.";

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();
        var context = await contexts.ResolveAsync(ctx.UserId!, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled) return CompanionToolGuards.ActionsOff();

        // Same rule as the other evidence tools: no coaching inside a protected
        // attempt. The learner's measured history is still there afterwards.
        if (context.ExamMode)
        {
            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
            {
                can_report = false,
                reason = "exam_in_progress",
                instruction = "The learner is inside a protected attempt right now. Do not open or coach pronunciation practice; say you will pick it up after the attempt.",
            }));
        }

        return await BuildAsync(ctx.UserId!, ct);
    }

    private async Task<AiToolExecutionResult> BuildAsync(string userId, CancellationToken ct)
    {
        var measured = await db.LearnerPronunciationProgress
            .AsNoTracking()
            .Where(p => p.UserId == userId && p.PhonemeCode != OverallPhonemeCode)
            .OrderBy(p => p.AverageScore)
            .ThenBy(p => p.PhonemeCode)
            .Select(p => new
            {
                p.PhonemeCode,
                p.AverageScore,
                p.AttemptCount,
                p.LastPracticedAt,
                p.NextDueAt,
                p.IntervalDays,
            })
            .Take(MaxPhonemesConsidered)
            .ToListAsync(ct);

        var gate = await entitlement.CheckAsync(userId, ct);
        var now = DateTimeOffset.UtcNow;

        if (measured.Count == 0)
        {
            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
            {
                can_report = false,
                reason = "no_pronunciation_measurements",
                source = SourceBasis,
                hard_boundary = HardBoundary,
                destination = Destination(),
                entitlement = EntitlementBlock(gate),
                how_it_gets_measured =
                    "Pronunciation is measured only by the dedicated service, from the learner's own recordings. " +
                    "Nothing is measured until they record a drill attempt there.",
                instruction =
                    "There is no measured pronunciation evidence for this learner, so there is no weakness to report " +
                    "and none may be guessed. Say plainly that the companion cannot hear them and cannot judge " +
                    "pronunciation, and that their pronunciation profile appears once they record an attempt in the " +
                    "dedicated pronunciation practice — then offer that route.",
                not_measured = NotMeasured(),
            }));
        }

        // Real labels from real drill content: the phoneme code alone (an IPA
        // symbol) is not something to read back to a learner. An ACTIVE drill is
        // preferred when a phoneme has more than one, because the dedicated
        // service's own browse list shows only active drills — a deep link
        // should not send the learner somewhere its own service would not list.
        var codes = measured.Select(m => m.PhonemeCode).ToList();
        var drillRows = await db.PronunciationDrills
            .AsNoTracking()
            .Where(d => codes.Contains(d.TargetPhoneme))
            .Select(d => new { d.Id, d.TargetPhoneme, d.Label, d.Focus, d.Status })
            .ToListAsync(ct);
        var drillByPhoneme = drillRows
            .GroupBy(d => d.TargetPhoneme)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(d => d.Status == "active")
                    .ThenBy(d => d.Id, StringComparer.Ordinal)
                    .First());

        object PhonemeRow(string code, double score, int attempts, DateTimeOffset lastPracticed, DateTimeOffset? nextDue, int intervalDays)
        {
            drillByPhoneme.TryGetValue(code, out var drill);
            return new
            {
                phoneme = code,
                label = drill?.Label,
                average_score = Math.Round(score, 1),
                attempts,
                last_practiced_at = lastPracticed,
                due_for_review = nextDue is not null && nextDue <= now,
                next_due_at = nextDue,
                interval_days = intervalDays,
                // A deep link into the drill that owns this sound. Null when the
                // corpus has no drill for it yet — then the hub is the route,
                // and the companion must not name a drill that does not exist.
                drill_id = drill?.Id,
                practice_path = drill is not null ? $"/pronunciation/{drill.Id}" : null,
            };
        }

        var weak = measured
            .Where(m => m.AverageScore < WeakScoreThreshold)
            .Take(MaxWeakPhonemesReported)
            .Select(m => PhonemeRow(m.PhonemeCode, m.AverageScore, m.AttemptCount, m.LastPracticedAt, m.NextDueAt, m.IntervalDays))
            .ToList();

        var strongest = measured
            .Where(m => m.AverageScore >= WeakScoreThreshold)
            .OrderByDescending(m => m.AverageScore)
            .Take(3)
            .Select(m => PhonemeRow(m.PhonemeCode, m.AverageScore, m.AttemptCount, m.LastPracticedAt, m.NextDueAt, m.IntervalDays))
            .ToList();

        var dueNow = measured.Where(m => m.NextDueAt is not null && m.NextDueAt <= now).ToList();

        return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
        {
            can_report = true,
            reason = (string?)null,
            source = SourceBasis,
            hard_boundary = HardBoundary,
            scope = new
            {
                measured_phonemes = measured.Count,
                phoneme_rows_considered = MaxPhonemesConsidered,
                basis = "Every phoneme the dedicated service has measured for this learner, weakest first. A phoneme " +
                        "they have never recorded is absent, not scored zero.",
            },
            weak_threshold = WeakScoreThreshold,
            weak_threshold_basis =
                "The dedicated pronunciation service's own weak-phoneme threshold (its profile reports the same " +
                "< 60 rule). It is reused here rather than re-invented, and it is a measurement convention of that " +
                "service, not a pass mark and not a target.",
            weak_phonemes = weak,
            strongest_phonemes = strongest,
            due_for_review = new
            {
                count = dueNow.Count,
                phonemes = dueNow.Take(MaxWeakPhonemesReported)
                    .Select(m => PhonemeRow(m.PhonemeCode, m.AverageScore, m.AttemptCount, m.LastPracticedAt, m.NextDueAt, m.IntervalDays))
                    .ToList(),
                basis = "The dedicated service's spaced-repetition schedule (NextDueAt). Due means its own scheduler " +
                        "would put the sound back in front of them now.",
            },
            destination = Destination(),
            entitlement = EntitlementBlock(gate),
            not_measured = NotMeasured(),
            instruction = BuildInstruction(weak.Count, dueNow.Count),
        }));
    }

    private static object Destination() => new
    {
        path = "/pronunciation",
        label = "Pronunciation practice",
        registry_id = "pronunciation.practice",
        basis = "The dedicated pronunciation service's own learner surface. The companion routes here; it does not " +
                "perform pronunciation analysis itself.",
    };

    private static object EntitlementBlock(PronunciationEntitlement gate) => new
    {
        allowed = gate.Allowed,
        tier = gate.Tier,
        remaining = gate.Remaining,
        limit_per_window = gate.LimitPerWindow,
        window_days = gate.WindowDays,
        reset_at = gate.ResetAt,
        reason = gate.Reason,
        basis = "The dedicated pronunciation service's own attempt entitlement, read live. If it is not allowed, say " +
                "so before sending the learner there — a route that lands on a refusal is not a route.",
    };

    private static object[] NotMeasured() =>
    [
        new
        {
            signal = "anything about how this learner actually sounds",
            reason = "The companion never receives the audio. It cannot hear accent, stress, pace, intonation or " +
                     "intelligibility, so it makes no claim about any of them.",
        },
        new
        {
            signal = "pronunciation from a voice note's transcript",
            reason = "A voice note reaches the companion as text produced by speech recognition. Judging pronunciation " +
                     "from it would be inventing evidence: the words can be taught, the sound cannot.",
        },
        new
        {
            signal = "words the learner mispronounced in a specific recording",
            reason = "That is per-attempt acoustic feedback, owned by the dedicated service and surfaced on its own " +
                     "result screens. This tool reports the aggregated per-phoneme measurement only.",
        },
        new
        {
            signal = "difficulty or patient role-play performance",
            reason = "Speaking difficulty and live role-play stay in the dedicated Speaking service; the companion " +
                     "neither simulates them nor grades them.",
        },
    ];

    private static string BuildInstruction(int weakCount, int dueCount)
    {
        var parts = new List<string>
        {
            "Route the learner into the dedicated pronunciation service with the SPECIFIC sounds this payload names — " +
            "that is the whole point of this tool. Use each row's `practice_path` when it is present, and the hub " +
            "`destination.path` when it is not.",
            "Never say you listened to them, heard them, or can tell how they sound: you have no acoustic signal. Say " +
            "these are the dedicated service's measurements of their recordings.",
        };

        parts.Add(weakCount == 0
            ? "No measured phoneme is below the service's own weak threshold, so do not name a weakness. Offer the " +
              "route for maintenance practice instead."
            : "Name at most the top three weak sounds with their measured scores, and say the score is the service's " +
              "measurement, not a judgement of theirs.");

        parts.Add(dueCount == 0
            ? "Nothing is currently due on the service's spaced-repetition schedule — say that rather than implying " +
              "they are behind."
            : $"{dueCount} sound(s) are due for review on the service's own schedule; mention that when it helps them " +
              "choose what to practise first.");

        parts.Add(
            "If the learner asks whether their pronunciation is good enough for the exam, do not answer with a verdict: " +
            "that is the dedicated service's assessment to give. Point them at their measured scores and the route.");

        return string.Join(" ", parts);
    }
}
