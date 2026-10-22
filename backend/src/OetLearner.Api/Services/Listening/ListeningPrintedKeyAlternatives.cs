using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Listening;

/// <summary>
/// Completes the structured accepted answers of a short-answer question from its own printed key. An official key lists
/// acceptable alternatives with a spaced slash ("Yellow / Jaundiced"); five Nova questions were imported with that whole
/// string as the one answer and only the run-together form ("Yellow Jaundiced") as an alternative, so a candidate who typed
/// "Jaundiced" lost the mark although the key accepts it (owner spec LIS-05: every authorised variant earns full credit).
/// A pair of numbers ("146 / 102", a blood pressure) is one answer, not two, so it only gains the unspaced form "146/102".
/// Only a slash with a space on both sides counts; "mg/kg" or "and/or" are left alone.
///
/// <para>
/// Idempotent and audited (one event per changed question with what was added). The question's <c>Version</c> is
/// deliberately NOT bumped: grading refuses an attempt whose pinned question version changed
/// (<c>listening_question_revision_changed</c>), and widening what is accepted must not do that to attempts in flight.
/// Attempts already submitted that typed a newly accepted form are credited by the authored-variant re-mark that follows.
/// </para>
/// </summary>
public static class ListeningPrintedKeyAlternatives
{
    internal const string Action = "listening.key.alternatives_completed";

    private static readonly Regex SpacedSlash = new(@"\s+/\s+", RegexOptions.Compiled);
    private static readonly Regex Number = new(@"^\d+(?:\.\d+)?$", RegexOptions.Compiled);

    public static async Task<int> CompleteAsync(LearnerDbContext db, string actorId, CancellationToken ct)
    {
        var candidates = await db.ListeningQuestions
            .Where(q => (q.QuestionType == ListeningQuestionType.ShortAnswer || q.QuestionType == ListeningQuestionType.FillInBlank)
                && q.CorrectAnswerJson.Contains("/"))
            .ToListAsync(ct);

        var changed = 0;
        var now = DateTimeOffset.UtcNow;
        foreach (var question in candidates)
        {
            var added = MissingAlternatives(question.CorrectAnswerJson, question.AcceptedSynonymsJson, out var merged);
            if (added.Count == 0) continue;

            question.AcceptedSynonymsJson = JsonSerializer.Serialize(merged);
            question.UpdatedAt = now;
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = now,
                ActorId = actorId,
                ActorName = "ListeningPrintedKeyAlternatives",
                Action = Action,
                ResourceType = "ListeningQuestion",
                ResourceId = question.Id,
                Details = JsonSerializer.Serialize(new
                {
                    paperId = question.PaperId,
                    question.QuestionNumber,
                    printedKey = ReadString(question.CorrectAnswerJson),
                    added,
                }),
            });
            changed++;
        }

        if (changed > 0) await db.SaveChangesAsync(ct);
        return changed;
    }

    /// <summary>The forms the printed key lists that the accepted set lacks; <paramref name="merged"/> is the completed set.</summary>
    internal static List<string> MissingAlternatives(string? correctAnswerJson, string? acceptedJson, out List<string> merged)
    {
        merged = ReadStrings(acceptedJson);
        var added = new List<string>();
        var key = ReadString(correctAnswerJson);
        if (string.IsNullOrWhiteSpace(key)) return added;

        var parts = SpacedSlash.Split(key.Trim())
            .Select(p => p.Trim())
            .Where(p => p.Length > 0)
            .ToArray();
        if (parts.Length < 2) return added;

        // Digits next to words ("4 / 5 days") are one answer whose unit is shared, not two alternatives: leave it alone.
        var numeric = parts.Count(p => Number.IsMatch(p));
        if (numeric > 0 && numeric < parts.Length) return added;

        var wanted = numeric == parts.Length ? new[] { string.Join("/", parts) } : parts;
        foreach (var form in wanted)
        {
            if (string.Equals(form, key.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            if (merged.Any(m => string.Equals(m.Trim(), form, StringComparison.OrdinalIgnoreCase))) continue;
            merged.Add(form);
            added.Add(form);
        }

        return added;
    }

    private static string? ReadString(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.String
                ? document.RootElement.GetString()
                : document.RootElement.ToString();
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static List<string> ReadStrings(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json)?
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList() ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
