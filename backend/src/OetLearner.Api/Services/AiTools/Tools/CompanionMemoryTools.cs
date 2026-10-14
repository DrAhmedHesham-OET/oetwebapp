using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiTools;
using OetLearner.Api.Services.Companion;
using OetLearner.Api.Services.Planner;

namespace OetLearner.Api.Services.AiTools.Tools;

/// <summary>
/// Holds one score-import proposal per user+thread, set by
/// <c>companion_record_scores</c> and consumed by <c>companion_confirm_scores</c>.
/// Replaced by a newer preview; expires 2 h. Backed by
/// <c>CompanionPendingProposals</c> under kind <c>score</c> (the study-plan
/// proposal store shares the table under its own kind): the model can never
/// write scores directly — a later human turn confirms.
/// </summary>
public sealed class CompanionScoreProposalStore(LearnerDbContext db, TimeProvider clock)
{
    private static readonly TimeSpan ProposalLifetime = TimeSpan.FromHours(2);

    public async Task StoreAsync(string userId, string threadId, CompanionScoreProposal proposal, CancellationToken ct)
    {
        var now = clock.GetUtcNow();

        // One pending proposal per (user, thread): a newer preview replaces the
        // older one, and stale rows (past their 2 h window) are garbage rather
        // than confirmable state.
        // Only this store's own kind: a score preview must not delete a pending
        // study-plan proposal the learner has not answered yet.
        var stale = await db.CompanionPendingProposals
            .Where(p => p.UserId == userId && p.ThreadId == threadId && p.Kind == "score")
            .ToListAsync(ct);
        db.CompanionPendingProposals.RemoveRange(stale);

        db.CompanionPendingProposals.Add(new CompanionPendingProposal
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ThreadId = threadId,
            Kind = "score",
            PayloadJson = JsonSerializer.Serialize(proposal),
            PreviewTurnId = proposal.PreviewTurnId,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task<CompanionScoreProposal?> GetAsync(string userId, string threadId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var row = await db.CompanionPendingProposals
            .Where(p => p.UserId == userId && p.ThreadId == threadId && p.Kind == "score")
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (row is null) return null;

        if (now - row.CreatedAt > ProposalLifetime)
        {
            // Expired previews are unconfirmable state: drop them rather than
            // letting a learner confirm numbers they were shown hours ago.
            db.CompanionPendingProposals.Remove(row);
            await db.SaveChangesAsync(ct);
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<CompanionScoreProposal>(row.PayloadJson);
        }
        catch (JsonException)
        {
            // An unreadable payload can never be confirmed safely; consume it so
            // the next preview starts clean rather than failing forever.
            db.CompanionPendingProposals.Remove(row);
            await db.SaveChangesAsync(ct);
            return null;
        }
    }

    /// <summary>
    /// The learner's newest pending score proposal across ALL their threads — what the
    /// scores panel shows (F-008/F-090), because a learner who uploaded a score report
    /// in one conversation must not have to remember which thread it was to act on it.
    /// Same expiry and unreadable-payload rules as <see cref="GetAsync"/>: an expired or
    /// unreadable row is consumed rather than returned, so a panel confirmation can never
    /// act on numbers the learner was shown hours ago.
    /// </summary>
    public async Task<(CompanionScoreProposal? Proposal, string? ThreadId)> GetLatestForUserAsync(
        string userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var row = await db.CompanionPendingProposals
            .Where(p => p.UserId == userId && p.Kind == "score")
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (row is null) return (null, null);

        if (now - row.CreatedAt > ProposalLifetime)
        {
            db.CompanionPendingProposals.Remove(row);
            await db.SaveChangesAsync(ct);
            return (null, null);
        }

        try
        {
            var proposal = JsonSerializer.Deserialize<CompanionScoreProposal>(row.PayloadJson);
            return (proposal, row.ThreadId);
        }
        catch (JsonException)
        {
            db.CompanionPendingProposals.Remove(row);
            await db.SaveChangesAsync(ct);
            return (null, null);
        }
    }

    public async Task ConsumeAsync(string userId, string threadId, CancellationToken ct)
    {
        await db.CompanionPendingProposals
            .Where(p => p.UserId == userId && p.ThreadId == threadId && p.Kind == "score")
            .ExecuteDeleteAsync(ct);
    }
}

/// <summary>A server-held score-import proposal awaiting learner confirmation (F-008/F-090).</summary>
public sealed record CompanionScoreProposal(
    string ThreadId,
    string PreviewTurnId,
    int? Listening,
    int? Reading,
    int? Writing,
    int? Speaking,
    DateOnly? TestDate,
    string Source,
    DateTimeOffset CreatedAt,
    /// <summary>
    /// F-077. True when these are the learner's OFFICIAL result rather than a mock or
    /// a practice score. This is the difference between two very different turns: a
    /// mock updates the trend, whereas an official result closes the journey and
    /// decides whether a resit plan is needed. Defaults to false so an unlabelled
    /// import is never silently treated as official — that would let a practice score
    /// retire a real exam journey.
    /// </summary>
    bool IsOfficial = false,
    /// <summary>Where on the file the values were read (e.g. "result card, dated 12 Oct"). Shown, never trusted.</summary>
    string? Evidence = null,
    /// <summary>Fields the file did not yield confidently; never saved, the learner is asked to type them.</summary>
    IReadOnlyList<string>? UnconfirmedFields = null);

/// <summary>
/// SAMI Wave 1 memory/planning tools. Every write tool goes through the confirm-before-save
/// contract where the fact is consequential (scores, exam dates): preview first, persist only
/// after an explicit learner yes in a LATER turn (UAT Pack 3 Tests 01/02).
/// </summary>
public sealed class CompanionRecordScoresTool(
    ICompanionContextResolver contexts,
    CompanionScoreProposalStore store) : IAiToolExecutor
{
    public string Code => "companion_record_scores";
    public string Description => "Preview saving OET sub-test scores (and/or a test date) the learner reported or that you read from their uploaded image, PDF or voice note. Shows exactly what will be stored and waits for the learner to confirm. Does not save yet. For a value read from a file or voice note you MUST declare field_confidence per field: use \"high\" only for a value you could read clearly; anything else is not saved and the learner is asked to type it.";
    public AiToolCategory Category => AiToolCategory.Read;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "listening":{"type":"integer","minimum":100,"maximum":500},
        "reading":{"type":"integer","minimum":100,"maximum":500},
        "writing":{"type":"integer","minimum":100,"maximum":500},
        "speaking":{"type":"integer","minimum":100,"maximum":500},
        "test_date":{"type":"string","maxLength":10},
        "source":{"type":"string","enum":["learner_reported","screenshot","result_pdf","voice_note","admin"],"maxLength":24},
        "is_official":{"type":"boolean","description":"True only when these are the learner's OFFICIAL OET result, not a mock or practice score. An official result closes the current journey and decides whether a resit plan is needed."},
        "field_confidence":{
          "type":"object",
          "description":"Per field: high | low | unreadable. Required for screenshot, result_pdf and voice_note sources.",
          "properties":{
            "listening":{"type":"string","enum":["high","low","unreadable"]},
            "reading":{"type":"string","enum":["high","low","unreadable"]},
            "writing":{"type":"string","enum":["high","low","unreadable"]},
            "speaking":{"type":"string","enum":["high","low","unreadable"]},
            "test_date":{"type":"string","enum":["high","low","unreadable"]}
          },
          "additionalProperties":false
        },
        "evidence":{"type":"string","maxLength":200,"description":"Where on the file each value was read, for the learner to check."}
      },
      "additionalProperties":false
    }
    """;

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();
        if (string.IsNullOrEmpty(ctx.ThreadId) || string.IsNullOrEmpty(ctx.TurnId))
            return new AiToolExecutionResult(AiToolOutcome.RbacDenied, null, "no_thread", "thread and turn ids required");
        var context = await contexts.ResolveAsync(ctx.UserId!, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled) return CompanionToolGuards.ActionsOff();

        int? Get(string name) => args.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number ? el.GetInt32() : null;
        var listening = Get("listening");
        var reading = Get("reading");
        var writing = Get("writing");
        var speaking = Get("speaking");

        DateOnly? testDate = null;
        if (args.TryGetProperty("test_date", out var dateEl) && dateEl.ValueKind == JsonValueKind.String
            && DateOnly.TryParse(dateEl.GetString(), out var parsed))
        {
            testDate = parsed;
        }
        var source = args.TryGetProperty("source", out var srcEl) && srcEl.ValueKind == JsonValueKind.String
            ? srcEl.GetString()! : "learner_reported";
        var isOfficial = args.TryGetProperty("is_official", out var offEl)
                         && offEl.ValueKind == JsonValueKind.True;

        // SAMI query bank section 6 / 176 / 189: a value READ from a file or a voice note
        // is kept only when the model declared it legible. Anything else is dropped from the
        // proposal here, in code, and the learner is asked to type it — a faint "3?0" never
        // becomes a saved score because the model chose to round it.
        var unconfirmed = new List<string>();
        if (SamiConfirmation.IsFileDerivedSource(source))
        {
            string Confidence(string field) =>
                args.TryGetProperty("field_confidence", out var fc) && fc.ValueKind == JsonValueKind.Object
                && fc.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString() ?? string.Empty
                    : string.Empty;

            int? Keep(string field, int? score)
            {
                if (score is null) return null;
                if (string.Equals(Confidence(field), "high", StringComparison.OrdinalIgnoreCase)) return score;
                unconfirmed.Add(field);
                return null;
            }

            listening = Keep("listening", listening);
            reading = Keep("reading", reading);
            writing = Keep("writing", writing);
            speaking = Keep("speaking", speaking);
            if (testDate is not null && !string.Equals(Confidence("test_date"), "high", StringComparison.OrdinalIgnoreCase))
            {
                unconfirmed.Add("test_date");
                testDate = null;
            }
        }

        if (listening is null && reading is null && writing is null && speaking is null && testDate is null)
        {
            return unconfirmed.Count > 0
                ? new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "no_confident_values",
                    "Nothing could be read confidently from the file, so nothing was proposed. Tell the learner exactly which values "
                    + "you could not read (" + string.Join(", ", unconfirmed) + ") and ask them to type them. If they were legible, "
                    + "call again with field_confidence set to high for those fields.")
                : new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "no_scores", "provide at least one sub-test score or a test date");
        }

        var evidence = args.TryGetProperty("evidence", out var evEl) && evEl.ValueKind == JsonValueKind.String
            ? evEl.GetString() : null;
        if (evidence is { Length: > 200 }) evidence = evidence[..200];

        var proposal = new CompanionScoreProposal(
            ctx.ThreadId!, ctx.TurnId!, listening, reading, writing, speaking, testDate, source,
            DateTimeOffset.UtcNow, isOfficial, evidence, unconfirmed);
        await store.StoreAsync(ctx.UserId!, ctx.ThreadId!, proposal, ct);

        return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
        {
            status = "awaiting_confirmation",
            extracted = new
            {
                listening = proposal.Listening,
                reading = proposal.Reading,
                writing = proposal.Writing,
                speaking = proposal.Speaking,
                test_date = proposal.TestDate?.ToString("yyyy-MM-dd"),
                is_official = proposal.IsOfficial,
                source = proposal.Source,
                evidence = proposal.Evidence,
            },
            // Read from the file but not confident: shown as "could not read", never as a value.
            needs_typing = unconfirmed,
            instruction = unconfirmed.Count > 0
                ? "Show the learner exactly what was read and say plainly which fields could not be read confidently ("
                  + string.Join(", ", unconfirmed) + "): ask them to type those. Ask them to reply yes to confirm the rest. "
                  + "Only call companion_confirm_scores after they explicitly agree in a later message."
                : SamiConfirmation.IsFileDerivedSource(source)
                    ? "Show the learner exactly what was read from the file and ask them to reply yes to confirm before anything is saved. Only call companion_confirm_scores after they explicitly agree in a later message."
                    : "Tell the learner exactly what you extracted and ask them to confirm before anything is saved. Only call companion_confirm_scores after they explicitly agree.",
        }));
    }
}

public sealed class CompanionConfirmScoresTool(
    ICompanionContextResolver contexts,
    CompanionScoreProposalStore proposals,
    CompanionScoreConfirmationService scoreSaver,
    LearnerDbContext db) : IAiToolExecutor
{
    public string Code => "companion_confirm_scores";
    public string Description => "Save the previously previewed scores to the learner's memory after they explicitly confirmed them. Applies the server-held proposal from companion_record_scores.";
    public AiToolCategory Category => AiToolCategory.Write;
    public string JsonSchemaArgs => "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();
        if (string.IsNullOrEmpty(ctx.ThreadId) || string.IsNullOrEmpty(ctx.TurnId))
            return new AiToolExecutionResult(AiToolOutcome.RbacDenied, null, "no_thread", "thread and turn ids required");
        var context = await contexts.ResolveAsync(ctx.UserId!, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled) return CompanionToolGuards.ActionsOff();

        var proposal = await proposals.GetAsync(ctx.UserId!, ctx.ThreadId!, ct);
        if (proposal is null)
            return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "no_proposal",
                "no pending score proposal — call companion_record_scores first");

        if (string.Equals(proposal.PreviewTurnId, ctx.TurnId, StringComparison.Ordinal))
            return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "same_turn",
                "the learner must confirm in a later message before scores are saved");

        // Values read from a screenshot, a PDF or a voice note need the learner's own
        // explicit yes in THIS turn's message — checked here, against what they typed, not
        // against the model's belief that they agreed. "thanks", a question, or text that
        // came from a stored document can never be the confirmation.
        var fileDerived = SamiConfirmation.IsFileDerivedSource(proposal.Source);
        if (fileDerived)
        {
            var confirming = await db.AiAssistantMessages
                .AsNoTracking()
                .Where(m => m.Id == ctx.TurnId && m.ThreadId == ctx.ThreadId && m.Role == "user")
                .Select(m => m.Content)
                .FirstOrDefaultAsync(ct);

            if (!SamiConfirmation.IsExplicit(confirming))
            {
                return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "confirmation_not_explicit",
                    "The learner has not explicitly confirmed these values in their latest message, so nothing was saved. "
                    + "Show them the values again and ask them to reply yes (or tell you what to correct).");
            }
        }

        // The save itself is shared with the learner panel endpoint (one rule set for
        // memory kinds, provenance and the official-result comparison). Everything above
        // this line is the chat-specific part of the contract: a later turn, an explicit
        // typed yes for file-derived values, and the proposal still being live.
        var outcome = await scoreSaver.ApplyAsync(ctx.UserId!, ctx.ThreadId!, new CompanionScoreSaveRequest(
            proposal.Listening, proposal.Reading, proposal.Writing, proposal.Speaking,
            proposal.TestDate, proposal.Source, proposal.IsOfficial, proposal.Evidence), context, ct);

        await proposals.ConsumeAsync(ctx.UserId!, ctx.ThreadId!, ct);

        return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
        {
            status = "saved",
            saved = outcome.Saved,
            isOfficial = outcome.IsOfficial,
            journey = new { id = outcome.JourneyId, label = outcome.JourneyLabel },
            result = outcome.Result,
            instruction = proposal.IsOfficial
                ? "Confirm what was saved, give the learner the comparison against their own target, then act on the result guidance."
                : "Confirm what was saved, then explain what this means for the learner's priorities and plan.",
        }));
    }
}

public sealed class CompanionSetAvailabilityTool(
    ICompanionContextResolver contexts,
    ICompanionAvailabilityService availability) : IAiToolExecutor
{
    public string Code => "companion_set_availability";
    public string Description => "Save when and how long the learner can study: minutes per weekday (Monday-first), night-shift and long-day-shift days, and travel mode. Replanning uses this.";
    public AiToolCategory Category => AiToolCategory.Write;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "daily_minutes":{"type":"array","items":{"type":"integer","minimum":0,"maximum":600},"minItems":7,"maxItems":7},
        "night_shift_days":{"type":"array","items":{"type":"integer","minimum":0,"maximum":6},"maxItems":7},
        "long_day_shift_days":{"type":"array","items":{"type":"integer","minimum":0,"maximum":6},"maxItems":7},
        "travel_mode":{"type":"boolean"},
        "travel_minutes_per_day":{"type":"integer","minimum":0,"maximum":600},
        "travel_until":{"type":"string","maxLength":10},
        "preferred_study_time":{"type":"string","maxLength":5}
      },
      "additionalProperties":false
    }
    """;

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();
        var context = await contexts.ResolveAsync(ctx.UserId!, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled) return CompanionToolGuards.ActionsOff();

        int[]? Daily(string name)
        {
            if (!args.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.Array) return null;
            return el.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt32()).ToArray();
        }
        DateOnly? travelUntil = null;
        if (args.TryGetProperty("travel_until", out var untilEl) && untilEl.ValueKind == JsonValueKind.String
            && DateOnly.TryParse(untilEl.GetString(), out var until)) travelUntil = until;
        string? preferred = args.TryGetProperty("preferred_study_time", out var prefEl)
            && prefEl.ValueKind == JsonValueKind.String ? prefEl.GetString() : null;

        try
        {
            var row = await availability.UpsertAsync(
                ctx.UserId!,
                Daily("daily_minutes"),
                Daily("night_shift_days"),
                Daily("long_day_shift_days"),
                args.TryGetProperty("travel_mode", out var tmEl) && tmEl.ValueKind == JsonValueKind.True ? true : null,
                args.TryGetProperty("travel_minutes_per_day", out var tmpEl) && tmpEl.ValueKind == JsonValueKind.Number ? tmpEl.GetInt32() : null,
                travelUntil,
                preferred,
                ct);
            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
            {
                status = "saved",
                availability = new
                {
                    daily_minutes = JsonSerializer.Deserialize<int[]>(row.DailyMinutesJson),
                    night_shift_days = JsonSerializer.Deserialize<int[]>(row.NightShiftDaysJson),
                    long_day_shift_days = JsonSerializer.Deserialize<int[]>(row.LongDayShiftDaysJson),
                    travel_mode = row.TravelMode,
                    travel_until = row.TravelUntil?.ToString("yyyy-MM-dd"),
                    preferred_study_time = row.PreferredStudyTime,
                },
            }));
        }
        catch (ArgumentException ex)
        {
            return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "invalid_availability", ex.Message);
        }
    }
}

public sealed class CompanionStartJourneyTool(
    ICompanionContextResolver contexts,
    ICompanionJourneyService journeys,
    ICompanionMemoryService memory,
    LearnerDbContext db) : IAiToolExecutor
{
    public string Code => "companion_start_journey";
    public string Description => "Start a new exam-preparation journey (for example a Writing-only resit) while keeping all previous journeys and history readable for comparison. "
        + "Two steps: call without confirm to PREVIEW (nothing changes) and ask the learner to confirm; only after they agree in a later message call again with confirm=true.";
    public AiToolCategory Category => AiToolCategory.Write;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "label":{"type":"string","minLength":1,"maxLength":128},
        "exam_date":{"type":"string","maxLength":10},
        "focus_subtests":{"type":"array","items":{"type":"string","enum":["reading","writing","listening","speaking"]},"maxItems":4},
        "confirm":{"type":"boolean"}
      },
      "required":["label"],
      "additionalProperties":false
    }
    """;

    private const string ProposalKind = "journey";

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();
        var context = await contexts.ResolveAsync(ctx.UserId!, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled) return CompanionToolGuards.ActionsOff();

        var label = args.GetProperty("label").GetString()!;
        DateOnly? examDate = null;
        if (args.TryGetProperty("exam_date", out var dateEl) && dateEl.ValueKind == JsonValueKind.String
            && DateOnly.TryParse(dateEl.GetString(), out var parsed)) examDate = parsed;
        var focus = args.TryGetProperty("focus_subtests", out var focusEl) && focusEl.ValueKind == JsonValueKind.Array
            ? focusEl.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String)
                .Select(x => x.GetString()!).ToList()
            : null;

        // A journey changes the learner's profile and becomes the active one, so it follows the same
        // two-step rule as a study plan or a score import (owner, 14 Oct 2026): a preview first, then
        // the change only when the learner has agreed in a LATER message. The proposal is held
        // server-side, so the model cannot confirm in the turn that proposed it.
        var confirm = args.TryGetProperty("confirm", out var confirmEl) && confirmEl.ValueKind == JsonValueKind.True;
        var vetted = false;
        if (string.IsNullOrEmpty(ctx.ThreadId))
            return new AiToolExecutionResult(AiToolOutcome.RbacDenied, null, "no_thread", "thread id required");

        var pending = await db.CompanionPendingProposals
            .Where(p => p.UserId == ctx.UserId && p.ThreadId == ctx.ThreadId && p.Kind == ProposalKind)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (pending is not null && DateTimeOffset.UtcNow - pending.CreatedAt > TimeSpan.FromHours(2))
        {
            db.CompanionPendingProposals.Remove(pending);
            await db.SaveChangesAsync(ct);
            pending = null;
        }

        if (!confirm)
        {
            // The exam-date rule (a date is high-impact) is applied when the journey is PROPOSED, against
            // what the learner typed in this turn, so the confirming turn does not have to repeat the date.
            if (examDate is { } proposedDateToVet && context.ExamDate != proposedDateToVet)
            {
                var typedNow = await db.AiAssistantMessages
                    .AsNoTracking()
                    .Where(m => m.Id == ctx.TurnId && m.ThreadId == ctx.ThreadId && m.Role == "user")
                    .Select(m => m.Content)
                    .FirstOrDefaultAsync(ct);
                if (!SamiConfirmation.MessageStatesDate(typedNow, proposedDateToVet)) examDate = null;
            }

            var stale = await db.CompanionPendingProposals
                .Where(p => p.UserId == ctx.UserId && p.ThreadId == ctx.ThreadId && p.Kind == ProposalKind)
                .ToListAsync(ct);
            db.CompanionPendingProposals.RemoveRange(stale);
            db.CompanionPendingProposals.Add(new CompanionPendingProposal
            {
                Id = Guid.NewGuid(),
                UserId = ctx.UserId!,
                ThreadId = ctx.ThreadId!,
                Kind = ProposalKind,
                PayloadJson = JsonSerializer.Serialize(new JourneyProposal(label, examDate?.ToString("yyyy-MM-dd"), focus)),
                PreviewTurnId = ctx.TurnId ?? string.Empty,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct);

            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
            {
                status = "needs_confirmation",
                started = false,
                proposed = new { label, exam_date = examDate?.ToString("yyyy-MM-dd"), focus_subtests = focus },
                instruction = "NOTHING has changed yet. Say in plain words what would happen (a new journey becomes active; previous "
                    + "journeys, scores and history stay readable) and ask the learner to confirm. Do not say it is started, done or "
                    + "active. Only after they agree in a later message call this tool again with confirm=true.",
            }));
        }

        if (pending is null)
        {
            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
            {
                status = "no_proposal",
                started = false,
                instruction = "There is no previewed journey to confirm. Call this tool without confirm first, describe the change and ask the learner to confirm.",
            }));
        }

        if (string.Equals(pending.PreviewTurnId, ctx.TurnId, StringComparison.Ordinal))
        {
            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
            {
                status = "needs_later_turn",
                started = false,
                instruction = "The learner has not yet had a chance to confirm. Ask them and wait for their reply; do not say it is started.",
            }));
        }

        // Apply exactly what was previewed, never what the model now passes.
        var proposed = JsonSerializer.Deserialize<JourneyProposal>(pending.PayloadJson);
        if (proposed is not null)
        {
            label = proposed.Label;
            examDate = DateOnly.TryParse(proposed.ExamDate, out var proposedDate) ? proposedDate : null;
            focus = proposed.Focus;
            vetted = true;
        }

        db.CompanionPendingProposals.Remove(pending);
        await db.SaveChangesAsync(ct);

        // An exam date is a high-impact fact (SAMI query bank section 6). It is applied here
        // only when it is the date already on file or the learner typed it themselves in this
        // turn; a date the model read from a file or a voice note is NOT applied, and the
        // journey still starts so the learner is never blocked.
        string? examDateNote = null;
        if (!vetted && examDate is { } requestedDate && context.ExamDate != requestedDate)
        {
            var typed = await db.AiAssistantMessages
                .AsNoTracking()
                .Where(m => m.Id == ctx.TurnId && m.ThreadId == ctx.ThreadId && m.Role == "user")
                .Select(m => m.Content)
                .FirstOrDefaultAsync(ct);

            if (!SamiConfirmation.MessageStatesDate(typed, requestedDate))
            {
                examDate = null;
                examDateNote = "The exam date was NOT saved: it is not the date on file and the learner has not stated or confirmed "
                    + $"{requestedDate:yyyy-MM-dd} in their own message. Show them the date and ask them to confirm it "
                    + "(companion_record_scores with test_date) before it is used.";
            }
        }

        var journey = await journeys.StartAsync(ctx.UserId!, label, examDate, focus, ct);
        await memory.RecordAsync(ctx.UserId!, CompanionMemoryLayers.Journey, "journey_marker", "general",
            $"journey started: {label}{(examDate is { } d ? $" (exam {d:yyyy-MM-dd})" : "")}{(focus is { Count: > 0 } ? $" focusing {string.Join(',', focus)}" : "")}",
            JsonSerializer.Serialize(new { journeyId = journey.Id, focus }),
            "chat", ctx.ThreadId, DateTimeOffset.UtcNow, ct);

        return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
        {
            status = "started",
            journey = new { id = journey.Id, label = journey.Label, exam_date = journey.TargetExamDate?.ToString("yyyy-MM-dd"), focus_subtests = focus },
            exam_date_note = examDateNote,
            instruction = "Previous journeys and scores are preserved; say so, then propose what this journey's plan should focus on.",
        }));
    }
}

internal sealed record JourneyProposal(string Label, string? ExamDate, List<string>? Focus);

public sealed class CompanionRequestHandoffTool(
    ICompanionContextResolver contexts,
    OetLearner.Api.Services.Companion.ICompanionHandoffService handoffs,
    ICompanionDestinationRegistry destinations) : IAiToolExecutor
{
    public string Code => "companion_request_handoff";
    public string Description => "Prepare a tutor or support handoff from this chat: the learner's issue, their recorded scores and evidenced errors, and the thread reference. Creates the handoff and returns the summary plus where it went.";
    public AiToolCategory Category => AiToolCategory.Write;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "route":{"type":"string","enum":["tutor","support"],"maxLength":16},
        "issue":{"type":"string","minLength":3,"maxLength":1024}
      },
      "required":["route","issue"],
      "additionalProperties":false
    }
    """;

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();
        var context = await contexts.ResolveAsync(ctx.UserId!, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled) return CompanionToolGuards.ActionsOff();

        var route = args.TryGetProperty("route", out var routeEl) && routeEl.ValueKind == JsonValueKind.String
            ? routeEl.GetString()! : "tutor";
        var issue = args.TryGetProperty("issue", out var issueEl) && issueEl.ValueKind == JsonValueKind.String
            ? issueEl.GetString()! : string.Empty;
        if (issue.Trim().Length < 3)
            return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "issue_required", "state the learner's issue in their words");

        var threadId = string.IsNullOrEmpty(ctx.ThreadId) ? "no-thread" : ctx.ThreadId!;
        var handoff = await handoffs.CreateAsync(ctx.UserId!, threadId, route, issue, ct);
        var destinationId = route == "support" ? "support" : "escalations";
        var destination = await destinations.ResolveAsync(destinationId, context, ct);

        // F-107 — a support handoff also opened the deterministic support case
        // (companion-{handoffId}); the learner can track that ticket.
        var supportTicket = route == "support" ? $"companion-{handoff.Id}" : null;

        return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
        {
            handoff_id = handoff.Id,
            route = handoff.Route,
            status = handoff.Status,
            support_ticket = supportTicket,
            summary = handoff.Summary,
            track_url = destination.Url,
            instruction = supportTicket is null
                ? "Show the learner the summary (it is built from their real scores and errors), tell them which route it went to, and point them to the tracking page."
                : "Show the learner the summary (it is built from their real scores and errors), tell them it went to support with that ticket, and point them to the companion page aside where the case status is shown.",
        }));
    }
}

/// <summary>
/// F-111/F-142 (completion plan P08): the contextual upgrade, resolved from LIVE
/// catalogue truth. The choices are the ACTIVE, VISIBLE billing plans that
/// CompanionPackagePolicy counts as companion-eligible (Full Courses, crash
/// bundles, Mega/Double Specials) — never a separate Sami subscription, which the
/// owner has removed — with their live prices exactly as the catalogue stores
/// them.
///
/// <para>
/// The server also stores a checkout-return continuation (user, thread, blocked
/// need) and hands the learner only the opaque reference: after checkout, the
/// return endpoint resolves it with the caller's ownership, polls the
/// AUTHORITATIVE access decision, and restores the same conversation. A pending
/// manual approval stays pending; a cancelled, duplicate, foreign or invented
/// reference executes nothing.
/// </para>
/// </summary>
public sealed class CompanionUpgradeTool(
    ICompanionContextResolver contexts,
    LearnerDbContext db,
    ICompanionDestinationRegistry destinations,
    TimeProvider clock) : IAiToolExecutor
{
    public string Code => "companion_upgrade";
    public string Description => "Show the packages that include what the learner is blocked on (resolved from the live catalogue), with a return reference so this same conversation continues after checkout.";
    public AiToolCategory Category => AiToolCategory.Read;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "need":{"type":"string","maxLength":200}
      },
      "additionalProperties":false
    }
    """;

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();
        var context = await contexts.ResolveAsync(ctx.UserId!, new CompanionContextEnvelope(), ct);
        var need = args.TryGetProperty("need", out var needEl) && needEl.ValueKind == JsonValueKind.String
            ? needEl.GetString()!.Trim()
            : "more practice features";

        // Live catalogue truth: ACTIVE, VISIBLE plans the package policy counts as
        // companion-eligible. Prices are the stored catalogue prices (any Sami
        // uplift was applied to them by the admin pricing screen) — nothing is
        // computed or guessed here.
        var eligible = await db.BillingPlans.AsNoTracking()
            .Where(p => p.Status == BillingPlanStatus.Active
                        && p.IsVisible
                        && p.ProductCategory != "")
            .OrderBy(p => p.DisplayOrder)
            .Select(p => new { p.Code, p.Name, p.Price, p.Currency, p.Interval, p.ProductCategory })
            .ToListAsync(ct);
        var choices = eligible
            .Where(p => OetLearner.Api.Services.Entitlements.CompanionPackagePolicy.IsEligible(p.ProductCategory, p.Code))
            .Take(5)
            .Select(p => new
            {
                code = p.Code,
                name = p.Name,
                price = p.Price.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " " + p.Currency,
                interval = p.Interval,
                sami_included = true,
            })
            .ToList();

        var packages = await destinations.ResolveAsync("ai.packages", context, ct);

        // Server-owned continuation: only the opaque ref leaves the server.
        var continuationId = Guid.NewGuid();
        db.CompanionCheckoutContinuations.Add(new CompanionCheckoutContinuation
        {
            Id = continuationId,
            UserId = ctx.UserId!,
            ThreadId = string.IsNullOrEmpty(ctx.ThreadId) ? "no-thread" : ctx.ThreadId!,
            BlockedNeed = need.Length > 200 ? need[..200] : need,
            State = "pending",
            CreatedAt = clock.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);

        return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
        {
            blocked_need = need,
            plan_level = context.Tier,
            where_to_buy = packages.Allowed ? packages.Url : null,
            eligible_packages = choices,
            choices_basis = "resolved live from the billing catalogue via CompanionPackagePolicy — no separate Sami subscription exists",
            continuation_ref = continuationId,
            resume = new
            {
                thread_id = ctx.ThreadId,
                instruction = "After checkout, the app resolves this reference: if the purchase grants access, this exact conversation continues where it stopped; if approval is still pending, say that plainly. Never promise the outcome before the return check.",
            },
            instruction = "List ONLY the packages above (never invent or re-price one), say each includes Sami, hand over the return reference, and explain that this conversation continues after checkout if the purchase grants access.",
        }));
    }
}

public sealed class CompanionNextBestActionTool(
    ICompanionContextResolver contexts,
    INextBestActionService nextBest) : IAiToolExecutor
{
    public string Code => "companion_next_best_action";
    public string Description => "Choose the single highest-value task for the learner right now given their available minutes, weaknesses and exam proximity. Returns the task, why, and a link that opens it.";
    public AiToolCategory Category => AiToolCategory.Read;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "minutes_available":{"type":"integer","minimum":5,"maximum":240}
      },
      "additionalProperties":false
    }
    """;

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();
        var context = await contexts.ResolveAsync(ctx.UserId!, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled) return CompanionToolGuards.ActionsOff();

        var minutesStated = args.TryGetProperty("minutes_available", out var mEl) && mEl.ValueKind == JsonValueKind.Number;
        var minutes = minutesStated ? mEl.GetInt32() : 30;
        var decision = await nextBest.DecideAsync(ctx.UserId!, context, minutes, ct);
        return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
        {
            today = decision.Today.ToString("yyyy-MM-dd"),
            action = new
            {
                title = decision.Title,
                subtest = decision.Subtest,
                minutes = decision.Minutes,
                kind = decision.Kind,
                target_url = decision.TargetUrl,
            },
            why = decision.Why,
            // The 30 minutes used when none was given is a search default, not something the learner said: without
            // this the answer read "fits your 30 minutes" for a learner who never mentioned time.
            minutes_available_stated = minutesStated,
            instruction = minutesStated
                ? "State the ONE chosen action and why, then offer to open/start it. Do not present a long menu."
                : "State the ONE chosen action and why, then offer to open/start it. Do not present a long menu. The learner did not say how much time they have, so do not say the action fits their time or quote the minutes it was searched with.",
        }));
    }
}

public sealed class CompanionTrainMistakesTool(
    ICompanionContextResolver contexts,
    IErrorDnaService errorDna,
    LearnerDbContext db,
    TimeProvider clock) : IAiToolExecutor
{
    public string Code => "companion_train_mistakes";
    public string Description => "Build a short mixed drill from the learner's OWN evidenced recurring errors (Error DNA). Never invents weaknesses; returns fewer items when evidence is thin. When no recurring error is saved it also returns a short summary of the learner's graded wrong answers (Reading and Listening).";
    public AiToolCategory Category => AiToolCategory.Read;
    public string JsonSchemaArgs => "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();
        var context = await contexts.ResolveAsync(ctx.UserId!, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled) return CompanionToolGuards.ActionsOff();

        var now = clock.GetUtcNow();
        var weaknesses = await errorDna.TopWeaknessesAsync(ctx.UserId!, 5, ct);
        var items = weaknesses
            .Select(w =>
            {
                var (state, effectiveScore, decayBands) = ErrorDnaMasteryStates.Effective(w.MasteryScore, w.NextReviewAt, now);
                return new
                {
                    error_id = w.Id,
                    category = w.Category,
                    subtest = w.Subtest,
                    pattern = w.Pattern,
                    evidence_count = w.EvidenceCount,
                    mastery = w.MasteryScore,
                    state,
                    effective_mastery = effectiveScore,
                    decay_bands = decayBands,
                    drill_prompt = DrillPromptFor(w),
                };
            })
            .ToList();

        // No saved recurring error is not the same as no evidence: the learner's graded answers still show where
        // marks were lost. Only read them when there is nothing saved, so a learner with Error DNA is unchanged.
        var gradedWrong = items.Count == 0 ? await GradedWrongAnswersAsync(args, ctx, ct) : null;

        return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
        {
            weakness_count = items.Count,
            items,
            graded_wrong_answers = gradedWrong,
            instruction = items.Count > 0
                ? "Deliver ONE item at a time from this drill and wait for the learner's answer; re-test missed items again later (spaced reinforcement)."
                : gradedWrong is not null
                    ? "No repeated error pattern is saved yet, but the learner's graded answers show where marks were lost (graded_wrong_answers). Say that no repeated pattern is saved yet, then use those counts and reasons as the evidence in plain words. Never say there is no evidence, and never name a word or rule that is not in this data."
                    : "There is no recorded error evidence yet — say so honestly and offer a short diagnostic instead of inventing weaknesses.",
        }));
    }

    /// <summary>
    /// A small plain-English summary of the learner's graded wrong answers (Reading and Listening), taken from
    /// <see cref="CompanionLearningFingerprintTool"/> itself so it keeps that tool's bounds, its exam-mode refusal
    /// and its reads — there is no second copy of those queries to drift. Null when nothing graded was wrong or
    /// the read fails: this is an extra, and it must never take the drill down.
    /// </summary>
    private async Task<object?> GradedWrongAnswersAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        try
        {
            var fingerprint = await new CompanionLearningFingerprintTool(contexts, db).ExecuteAsync(args, ctx, ct);
            if (fingerprint.Outcome != AiToolOutcome.Success || fingerprint.ResultJson is not { } root
                || root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            // Listening parts are A1, A2, B1..B6, C1, C2: group them by part letter so the counts stay readable.
            var byPart = new List<(string Subtest, string Part, int Wrong, int Graded)>();
            void AddParts(string subtest, string block, bool groupByLetter)
            {
                if (!root.TryGetProperty(block, out var section) || section.ValueKind != JsonValueKind.Object
                    || !section.TryGetProperty("parts", out var parts) || parts.ValueKind != JsonValueKind.Array)
                {
                    return;
                }

                var totals = new SortedDictionary<string, (int Wrong, int Graded)>(StringComparer.Ordinal);
                foreach (var part in parts.EnumerateArray())
                {
                    if (!part.TryGetProperty("part", out var nameEl) || nameEl.GetString() is not { Length: > 0 } name
                        || !part.TryGetProperty("answers", out var answersEl) || !answersEl.TryGetInt32(out var answers)
                        || !part.TryGetProperty("correct", out var correctEl) || !correctEl.TryGetInt32(out var correct))
                    {
                        continue;
                    }

                    var key = groupByLetter ? name[..1] : name;
                    totals.TryGetValue(key, out var soFar);
                    totals[key] = (soFar.Wrong + Math.Max(0, answers - correct), soFar.Graded + answers);
                }

                foreach (var (key, total) in totals)
                {
                    if (total.Wrong > 0) byPart.Add((subtest, $"Part {key}", total.Wrong, total.Graded));
                }
            }

            AddParts("Reading", "per_part", groupByLetter: false);
            AddParts("Listening", "listening", groupByLetter: true);
            if (byPart.Count == 0) return null;

            // The fingerprint already words the Reading miss reasons in plain English; keep the three most common.
            var reasons = new List<object>();
            if (root.TryGetProperty("distractor_pattern", out var pattern) && pattern.ValueKind == JsonValueKind.Object
                && pattern.TryGetProperty("by_miss_reason", out var reasonList) && reasonList.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in reasonList.EnumerateArray().Take(3))
                {
                    if (entry.TryGetProperty("reason", out var reasonEl) && reasonEl.GetString() is { Length: > 0 } reason
                        && entry.TryGetProperty("misses", out var missesEl) && missesEl.TryGetInt32(out var misses))
                    {
                        reasons.Add(new { reason, answers = misses });
                    }
                }
            }

            return new
            {
                wrong_answers_total = byPart.Sum(p => p.Wrong),
                by_part = byPart
                    .Select(p => new { subtest = p.Subtest, part = p.Part, wrong = p.Wrong, graded = p.Graded })
                    .ToList(),
                most_common_reasons = reasons,
                basis = "Answers the graders marked wrong: the most recent graded Reading attempts and graded Listening answers. This is graded evidence, not a saved repeated-error pattern.",
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private static string DrillPromptFor(ErrorDnaEntry w) => w.Category switch
    {
        "grammar" or "writing_language" => $"Write one OET-style sentence using \u201C{w.Pattern}\u201D correctly.",
        "vocabulary" => $"Use the term behind \u201C{w.Pattern}\u201D in a patient-friendly sentence, then give a clinical synonym.",
        "timing" => $"Complete a 3-question {w.Subtest} micro-set in 2 minutes, focusing on \u201C{w.Pattern}\u201D.",
        _ => $"Answer one short {w.Subtest} item that targets \u201C{w.Pattern}\u201D.",
    };
}

public sealed class CompanionWhyScoreChangeTool(
    ICompanionContextResolver contexts,
    ICompanionMemoryService memory,
    IErrorDnaService errorDna) : IAiToolExecutor
{
    public string Code => "companion_why_score_change";
    public string Description => "Explain why a sub-test score changed, using the learner's recorded results and error evidence. Refuses to guess a cause that the history does not support.";
    public AiToolCategory Category => AiToolCategory.Read;
    public string JsonSchemaArgs => "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();
        var context = await contexts.ResolveAsync(ctx.UserId!, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled) return CompanionToolGuards.ActionsOff();

        var scoreEntries = await memory.GetCurrentAsync(ctx.UserId!, CompanionMemoryLayers.Learning, ct);
        // Both kinds count. `official_result` was introduced for F-077 and this filter
        // originally matched only `score`, which made an official result invisible here:
        // a learner who had just recorded a real result and asked why their score moved
        // would have been told they had no confirmed scores on record. The current-first
        // ordering — official outranks a mock at the same sub-test, recency within a
        // kind — is the shared score projection, the same one the learner panel
        // (`GET /v1/companion/scores`) reads, so the two can never rank history
        // differently.
        var bySubtest = CompanionScoreProjection.GroupCurrentBySubtest(scoreEntries);
        if (bySubtest.Count == 0)
        {
            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
            {
                can_explain = false,
                reason = "no_confirmed_scores",
                instruction = "The learner has no confirmed recorded scores yet — say so and offer to record their results first.",
            }));
        }

        var trend = bySubtest.ToDictionary(
            g => g.Key,
            g => g.Value.Take(3).Select(m => new { date = m.RecordedAt.ToString("yyyy-MM-dd"), content = m.Content }).ToArray());
        var weaknesses = await errorDna.TopWeaknessesAsync(ctx.UserId!, 6, ct);

        // F-083. Personal bests, derived from the same confirmed records so the two answers
        // can never disagree with each other. Deliberately no historical baseline is
        // invented: with one recorded result there is no "best" to speak of, and the flag
        // below says so instead of presenting a single score as an achievement.
        var bests = bySubtest.ToDictionary(
            g => g.Key,
            g =>
            {
                var official = g.Value.FirstOrDefault(m => m.Kind == "official_result");
                var numeric = g.Value
                    .Select(m => new { m, score = CompanionScoreProjection.ReadScore(m.DataJson) })
                    .Where(x => x.score is not null)
                    .ToList();
                var best = numeric.OrderByDescending(x => x.score!.Value).FirstOrDefault();
                return new
                {
                    best_score = best?.score,
                    best_on = best?.m.RecordedAt.ToString("yyyy-MM-dd"),
                    was_official = best?.m.Kind == "official_result",
                    attempts_recorded = numeric.Count,
                    official_result_on_file = official is not null,
                    basis = numeric.Count >= 2 ? "multiple_results" : "single_result",
                };
            });

        return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
        {
            can_explain = true,
            score_trend = trend,
            personal_bests = bests,
            current_weaknesses = weaknesses.Select(w => new
            {
                category = w.Category,
                subtest = w.Subtest,
                pattern = w.Pattern,
                evidence_count = w.EvidenceCount,
                mastery = w.MasteryScore,
            }),
            instruction = "Explain the change ONLY from the recorded trend and error evidence. If the history does not support a cause, say exactly that and propose how to measure it (e.g. track answer-changing for a week). You may also state the learner's personal best per sub-test, but when `basis` is `single_result` say plainly that one result is not yet a best to beat — never present a lone score as an achievement.",
        }));
    }
}

/// <summary>
/// F-030 — companion-led diagnostic intake. Reports the learner's RECORDED
/// diagnostic progress (the platform's own DiagnosticSession rows) and the next
/// diagnostic sub-test to take, with links resolved through the approved
/// destination registry. It invents nothing: a sub-test with no recorded state is
/// "not started", and a learner with no diagnostic session at all is told so and
/// routed to the real practice surfaces rather than being assessed by vibes.
/// </summary>
public sealed class CompanionDiagnosticStatusTool(
    ICompanionContextResolver contexts,
    LearnerDbContext db,
    ICompanionDestinationRegistry destinations) : IAiToolExecutor
{
    public string Code => "companion_diagnostic_status";
    public string Description => "Report the learner's diagnostic progress per sub-test from the platform's own records, name the next diagnostic task to take, and link to it. Uses recorded evidence only.";
    public AiToolCategory Category => AiToolCategory.Read;
    public string JsonSchemaArgs => "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";

    private static readonly Dictionary<string, string> SubtestDestinationIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["listening"] = "listening.practice",
        ["reading"] = "reading.practice",
        ["writing"] = "study.plan",
        ["speaking"] = "conversation.practice",
    };

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();
        var context = await contexts.ResolveAsync(ctx.UserId!, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled) return CompanionToolGuards.ActionsOff();

        var session = await db.DiagnosticSessions.AsNoTracking()
            .Where(s => s.UserId == ctx.UserId)
            .OrderByDescending(s => s.StartedAt)
            .FirstOrDefaultAsync(ct);

        if (session is null)
        {
            var entryLinks = await ResolveLinksAsync(new[] { "reading", "listening" }, context, ct);
            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
            {
                has_diagnostic = false,
                instruction = "The learner has no diagnostic session on record. Say plainly that you have nothing measured about them yet, point them to the practice surfaces below to get a first baseline, and do NOT guess their level or weaknesses from the conversation.",
                entry_links = entryLinks,
            }));
        }

        var subtests = await db.DiagnosticSubtests.AsNoTracking()
            .Where(x => x.DiagnosticSessionId == session.Id)
            .OrderBy(x => x.SubtestCode)
            .ToListAsync(ct);

        var rows = new List<object>();
        string? next = null;
        foreach (var subtest in subtests)
        {
            var state = subtest.State switch
            {
                AttemptState.Completed => "completed",
                AttemptState.NotStarted => "not_started",
                _ => "in_progress",
            };
            if (next is null && state != "completed") next = subtest.SubtestCode;
            rows.Add(new
            {
                subtest = subtest.SubtestCode,
                state,
                completedAt = subtest.CompletedAt,
                destination = await ResolveOneAsync(subtest.SubtestCode, context, ct),
            });
        }

        return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
        {
            has_diagnostic = true,
            session_state = session.State switch
            {
                AttemptState.Completed => "completed",
                AttemptState.NotStarted => "not_started",
                _ => "in_progress",
            },
            startedAt = session.StartedAt,
            completedAt = session.CompletedAt,
            subtests = rows,
            next_subtest = next,
            instruction = "Walk the learner through their diagnostic one step at a time: name what is already completed, then point ONLY at the next unfinished sub-test with its link. Use their recorded results as evidence for planning; never describe a weakness the diagnostics did not measure.",
        }));
    }

    private async Task<object?> ResolveOneAsync(string subtest, CompanionTurnContext context, CancellationToken ct)
    {
        if (!SubtestDestinationIds.TryGetValue(subtest, out var id)) return null;
        var destination = await destinations.ResolveAsync(id, context, ct);
        return destination.Allowed ? new { id, url = destination.Url } : null;
    }

    private async Task<object> ResolveLinksAsync(IEnumerable<string> subtests, CompanionTurnContext context, CancellationToken ct)
    {
        var links = new List<object>();
        foreach (var subtest in subtests)
        {
            var link = await ResolveOneAsync(subtest, context, ct);
            if (link is not null) links.Add(new { subtest, destination = link });
        }
        return links;
    }
}

/// <summary>
/// F-105 — set a reminder at the learner's request. Creates a REAL durable
/// in-app notification through the platform's own NotificationService (the
/// LearnerCompanionReminder event), so it lands in the learner's notifications
/// with the tracking surface every notification has.
///
/// <para>
/// Idempotency is the platform's own dedup: the action reference is
/// thread:turn, so a retried tool call inside the same turn resolves to the
/// SAME DedupeKey and returns the existing notification instead of creating a
/// second one — a different turn is a new reminder.
/// </para>
///
/// <para>
/// Delivery is immediate with the due moment in the copy; future-scheduled
/// firing is not built and the tool says so rather than promising a later push.
/// </para>
/// </summary>
public sealed class CompanionSetReminderTool(
    ICompanionContextResolver contexts,
    NotificationService notifications) : IAiToolExecutor
{
    public string Code => "companion_set_reminder";
    public string Description => "Set a reminder for the learner in their notifications. Creates a real notification with the reminder text and when it is for; duplicates within the same conversation turn are deduplicated by the platform.";
    public AiToolCategory Category => AiToolCategory.Write;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "text":{"type":"string","minLength":3,"maxLength":200},
        "when":{"type":"string","maxLength":40,"description":"When the reminder is for, in the learner's words — e.g. 'tomorrow 9am', 'Friday', 'the night before my exam'."}
      },
      "required":["text"],
      "additionalProperties":false
    }
    """;

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();
        if (string.IsNullOrEmpty(ctx.ThreadId) || string.IsNullOrEmpty(ctx.TurnId))
            return new AiToolExecutionResult(AiToolOutcome.RbacDenied, null, "no_thread", "thread and turn ids required");
        var context = await contexts.ResolveAsync(ctx.UserId!, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled) return CompanionToolGuards.ActionsOff();

        var text = args.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String
            ? textEl.GetString()!.Trim()
            : string.Empty;
        if (text.Length < 3)
            return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "text_required", "state what the reminder is for");
        var when = args.TryGetProperty("when", out var whenEl) && whenEl.ValueKind == JsonValueKind.String
            ? whenEl.GetString()!.Trim()
            : string.Empty;

        var notificationId = await notifications.CreateForLearnerAsync(
            NotificationEventKey.LearnerCompanionReminder,
            ctx.UserId!,
            entityType: "companion_reminder",
            // The action reference: thread+turn makes a same-turn retry dedupe to
            // the existing notification (the service returns the existing id).
            entityId: $"{ctx.ThreadId}:{ctx.TurnId}",
            versionOrDateBucket: DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            payload: new Dictionary<string, object?>
            {
                ["itemTitle"] = text,
                ["dueLabel"] = string.IsNullOrWhiteSpace(when) ? "as you asked" : when,
            },
            ct);

        if (string.IsNullOrWhiteSpace(notificationId))
        {
            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
            {
                status = "failed",
                instruction = "The reminder could not be created for this account. Say so plainly; do not claim it was set.",
            }));
        }

        return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
        {
            status = "set",
            notification_id = notificationId,
            reminder = new { text, when = string.IsNullOrWhiteSpace(when) ? "as asked" : when },
            instruction = "Confirm the reminder is in their notifications, and repeat exactly what it says and when it is for. Delivery is immediate — do not promise a push or an email at the reminder moment.",
        }));
    }
}

/// <summary>
/// F-109 — report a wrong answer, from the question the learner is looking at.
/// Creates a durable SUPPORT handoff (the existing workflow, with its queue,
/// claim and resolution lifecycle) and returns its tracking link. Idempotent
/// per (learner, question, concern): an open report with the same reference is
/// returned instead of duplicated.
/// </summary>
public sealed class CompanionReportAnswerTool(
    ICompanionContextResolver contexts,
    LearnerDbContext db,
    ICompanionHandoffService handoffs,
    TimeProvider clock) : IAiToolExecutor
{
    public string Code => "companion_report_answer";
    public string Description => "Report a possibly wrong question/answer to the platform team. Creates a support record with the question reference and returns the learner's tracking link. Reporting the same question twice returns the existing report.";
    public AiToolCategory Category => AiToolCategory.Write;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "question_reference":{"type":"string","minLength":1,"maxLength":120,"description":"The question id or the exact reference the learner can see on their screen."},
        "concern":{"type":"string","minLength":3,"maxLength":500,"description":"What the learner believes is wrong, in their words."}
      },
      "required":["question_reference","concern"],
      "additionalProperties":false
    }
    """;

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();
        var context = await contexts.ResolveAsync(ctx.UserId!, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled) return CompanionToolGuards.ActionsOff();

        var reference = args.TryGetProperty("question_reference", out var refEl) && refEl.ValueKind == JsonValueKind.String
            ? refEl.GetString()!.Trim()
            : string.Empty;
        var concern = args.TryGetProperty("concern", out var concernEl) && concernEl.ValueKind == JsonValueKind.String
            ? concernEl.GetString()!.Trim()
            : string.Empty;
        if (reference.Length == 0)
            return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "reference_required", "name the question the learner is reporting");
        if (concern.Length < 3)
            return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "concern_required", "state what the learner believes is wrong");

        // Idempotency: an OPEN report by this learner naming the same question
        // reference is returned, not duplicated. Resolved reports stay resolved —
        // a fresh report after a fix is legitimate.
        var anchor = $"[question:{reference}]";
        var existing = await db.CompanionHandoffs.AsNoTracking()
            .FirstOrDefaultAsync(h => h.UserId == ctx.UserId
                                      && h.Route == "support"
                                      && h.Status != "resolved"
                                      && h.Issue.Contains(anchor), ct);
        if (existing is not null)
        {
            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
            {
                status = "already_reported",
                report_id = existing.Id,
                existing_status = existing.Status,
                instruction = "This question is already reported and open — tell the learner, give the status, and do not create another report.",
            }));
        }

        var handoff = await handoffs.CreateAsync(
            ctx.UserId!,
            string.IsNullOrEmpty(ctx.ThreadId) ? "no-thread" : ctx.ThreadId!,
            "support",
            $"{anchor} {concern}",
            ct);

        return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
        {
            status = "reported",
            report_id = handoff.Id,
            track_url = "/handoffs",
            instruction = "Confirm the report with its reference, say the platform team will review it, and point the learner to their handoffs page to track it. Do not promise a fix or a timeline.",
        }));
    }
}

/// <summary>
/// F-085 — the weekly progress report.
///
/// <para>
/// Reports what the learner actually did in the last seven days against what their plan
/// asked for, from <c>StudyPlanItem</c> rows. Every number here is a count or a sum of
/// stored columns; nothing is estimated, and a learner with no plan or no items gets an
/// explicit "nothing to report yet" rather than a fabricated week of zeroes, which would
/// read as a week of failure.
/// </para>
///
/// <para>
/// Two comparisons are deliberately reported separately. <b>Completion</b> is against the
/// plan's own ask. <b>Time</b> is against the learner's declared availability — and only
/// when that availability exists, because comparing actual minutes to an availability
/// nobody ever recorded would invent the denominator.
/// </para>
/// </summary>
public sealed class CompanionWeeklyReportTool(
    ICompanionContextResolver contexts,
    LearnerDbContext db,
    TimeProvider clock) : IAiToolExecutor
{
    public string Code => "companion_weekly_report";
    public string Description => "Report the learner's last seven days: plan items completed, missed and still due, minutes studied against the plan and against their declared availability, and which sub-tests the week actually went to. Reports only what the plan data supports.";
    public AiToolCategory Category => AiToolCategory.Read;
    public string JsonSchemaArgs => "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();
        var context = await contexts.ResolveAsync(ctx.UserId!, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled) return CompanionToolGuards.ActionsOff();
        return await BuildAsync(ctx.UserId!, context, ct);
    }

    private async Task<AiToolExecutionResult> BuildAsync(string userId, CompanionTurnContext context, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var weekStart = today.AddDays(-6);

        // The learner's active plan. A learner may have none, or only an inactive one.
        var plan = await db.StudyPlans.AsNoTracking()
            .Where(p => p.UserId == userId && p.IsActive)
            .OrderByDescending(p => p.GeneratedAt)
            .Select(p => new { p.Id })
            .FirstOrDefaultAsync(ct);

        if (plan is null)
        {
            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
            {
                can_report = false,
                reason = "no_active_plan",
                instruction = "There is no active study plan on this account, so there is no week to report against. Say that plainly and offer to build a plan — do not describe a week of study that was never planned.",
            }));
        }

        var items = await db.StudyPlanItems.AsNoTracking()
            .Where(i => i.StudyPlanId == plan.Id && i.DueDate >= weekStart && i.DueDate <= today)
            .Select(i => new
            {
                i.Title,
                i.SubtestCode,
                i.DurationMinutes,
                i.Status,
                i.DueDate,
                i.CompletedAt,
                i.ActualMinutesSpent,
            })
            .ToListAsync(ct);

        if (items.Count == 0)
        {
            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
            {
                can_report = false,
                reason = "no_items_this_week",
                week_start = weekStart.ToString("yyyy-MM-dd"),
                week_end = today.ToString("yyyy-MM-dd"),
                instruction = "The plan holds no items for the last seven days, so there is nothing to report. Say exactly that rather than presenting an empty week as a failure.",
            }));
        }

        var completed = items.Where(i => i.Status == StudyPlanItemStatus.Completed).ToList();
        var missed = items.Where(i => i.Status == StudyPlanItemStatus.NotStarted && i.DueDate < today).ToList();
        var stillDue = items.Where(i => i.Status != StudyPlanItemStatus.Completed
                                        && i.Status != StudyPlanItemStatus.Skipped
                                        && i.DueDate >= today).ToList();
        var skipped = items.Where(i => i.Status == StudyPlanItemStatus.Skipped).ToList();

        var plannedMinutes = items.Sum(i => i.DurationMinutes);
        // Prefer the learner's own reported time when present; fall back to the item's
        // planned duration only for items they actually completed, so an unstarted item
        // cannot inflate "time studied".
        var studiedMinutes = completed.Sum(i => i.ActualMinutesSpent ?? i.DurationMinutes);

        var bySubtest = items
            .GroupBy(i => i.SubtestCode)
            .Select(g => new
            {
                subtest = g.Key,
                items = g.Count(),
                completed = g.Count(i => i.Status == StudyPlanItemStatus.Completed),
                planned_minutes = g.Sum(i => i.DurationMinutes),
            })
            .OrderByDescending(x => x.items)
            .ToList();

        // Time-against-availability is only meaningful when availability was declared.
        var declaredPerDay = await db.CompanionAvailabilities.AsNoTracking()
            .Where(a => a.UserId == userId)
            .Select(a => a.DailyMinutesJson)
            .FirstOrDefaultAsync(ct);

        int? declaredMinutesForWeek = null;
        var availabilityDeclared = false;
        if (!string.IsNullOrWhiteSpace(declaredPerDay))
        {
            try
            {
                var perDay = JsonSerializer.Deserialize<List<int>>(declaredPerDay);
                if (perDay is { Count: 7 })
                {
                    // Align the stored week to the same seven days being reported, so the
                    // denominator describes this week rather than a generic one.
                    declaredMinutesForWeek = 0;
                    for (var offset = 0; offset < 7; offset++)
                    {
                        var day = weekStart.AddDays(offset);
                        declaredMinutesForWeek += perDay[(int)day.DayOfWeek];
                    }
                    availabilityDeclared = declaredMinutesForWeek > 0;
                }
            }
            catch (JsonException)
            {
                // Unreadable availability is treated as not declared rather than as zero.
            }
        }

        return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
        {
            can_report = true,
            week_start = weekStart.ToString("yyyy-MM-dd"),
            week_end = today.ToString("yyyy-MM-dd"),
            completion = new
            {
                items_in_week = items.Count,
                completed = completed.Count,
                missed = missed.Count,
                still_due = stillDue.Count,
                skipped = skipped.Count,
                completion_rate = items.Count > 0
                    ? Math.Round(100.0 * completed.Count / items.Count, 1)
                    : (double?)null,
            },
            time = new
            {
                planned_minutes = plannedMinutes,
                studied_minutes = studiedMinutes,
                studied_minutes_basis = "learner-reported minutes where present, else the item's planned minutes for completed items only",
                declared_minutes_this_week = declaredMinutesForWeek,
                availability_declared = availabilityDeclared,
            },
            by_subtest = bySubtest,
            completed_items = completed.Select(i => new { i.Title, i.SubtestCode, due = i.DueDate.ToString("yyyy-MM-dd") }).Take(12),
            missed_items = missed.Select(i => new { i.Title, i.SubtestCode, due = i.DueDate.ToString("yyyy-MM-dd") }).Take(12),
            instruction = availabilityDeclared
                ? "Report the week plainly: what was completed, what was missed, where the time went. Compare minutes to the learner's declared availability, and if they missed items, ask what got in the way rather than assuming low motivation. Do not invent a reason the plan data does not show."
                : "Report the week plainly: what was completed, what was missed, where the time went. Availability has NOT been declared, so do not compare their minutes to any target and do not imply they fell short of one — offer to record their real availability instead.",
        }));
    }
}
