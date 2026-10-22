using System.Text.Json;

namespace OetLearner.Api.Services.Reading;

/// <summary>Shared rules for how the post-submit Reading review classifies an answer.</summary>
public static class ReadingReviewProjection
{
    public const string Correct = "correct";
    public const string Incorrect = "incorrect";
    public const string Unanswered = "unanswered";
    public const string Invalid = "invalid";

    /// <summary>
    /// A stored answer counts as given only if it holds something: a missing row, a blank string, an empty array or a JSON
    /// null is "unanswered", never "incorrect" (the owner's brief: do not double-count unanswered as wrong).
    /// </summary>
    public static bool IsAnswered(string? userAnswerJson)
    {
        if (string.IsNullOrWhiteSpace(userAnswerJson)) return false;
        try
        {
            using var doc = JsonDocument.Parse(userAnswerJson);
            return doc.RootElement.ValueKind switch
            {
                JsonValueKind.Null or JsonValueKind.Undefined => false,
                JsonValueKind.String => !string.IsNullOrWhiteSpace(doc.RootElement.GetString()),
                JsonValueKind.Array => doc.RootElement.EnumerateArray()
                    .Any(e => e.ValueKind != JsonValueKind.String || !string.IsNullOrWhiteSpace(e.GetString())),
                // Labelled-box answers are an object of box -> text: all boxes empty is unanswered.
                JsonValueKind.Object => doc.RootElement.EnumerateObject()
                    .Any(p => p.Value.ValueKind != JsonValueKind.String || !string.IsNullOrWhiteSpace(p.Value.GetString())),
                _ => true,
            };
        }
        catch (JsonException)
        {
            return true;
        }
    }

    public static string StatusOf(bool isCorrect, bool isInvalid, bool answered)
        => isInvalid ? Invalid : isCorrect ? Correct : answered ? Incorrect : Unanswered;
}
