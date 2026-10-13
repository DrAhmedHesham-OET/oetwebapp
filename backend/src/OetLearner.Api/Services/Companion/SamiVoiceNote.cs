using System.Globalization;
using System.Text;

namespace OetLearner.Api.Services.Companion;

/// <summary>
/// What the model is told about a spoken turn (SAMI query bank 185-189).
///
/// <para>
/// A transcribed voice note used to reach the model as ordinary typed text: it
/// could not tell the learner had spoken, in which language, or that the speech
/// recogniser had been unsure of a number. Those are exactly the cases where a
/// misheard exam date becomes a saved fact. The details travel as turn
/// <i>input tags</i> (never stored as the learner's message, never shown in the
/// transcript) and become a short instruction block in the system prompt.
/// </para>
/// </summary>
public static class SamiVoiceNote
{
    private const string Prefix = "voice";

    /// <summary>
    /// <c>voice;lang=arabic;conf=0.62;uncertain=350|twenty</c>. The leading
    /// <c>voice</c> is what <c>BuildInputRoute</c> keys on for telemetry.
    /// </summary>
    public static string BuildTags(CompanionVoiceTranscript transcript)
    {
        var sb = new StringBuilder(Prefix);

        if (!string.IsNullOrWhiteSpace(transcript.Language))
        {
            sb.Append(";lang=").Append(Clean(transcript.Language));
        }

        if (transcript.Confidence is { } confidence)
        {
            sb.Append(";conf=").Append(confidence.ToString("0.00", CultureInfo.InvariantCulture));
        }

        if (transcript.UncertainWords is { Count: > 0 } uncertain)
        {
            sb.Append(";uncertain=").Append(string.Join('|', uncertain.Select(Clean)));
        }

        return sb.ToString();
    }

    /// <summary>
    /// The system-prompt block for a spoken turn, or null when the turn was not
    /// spoken. Parsed from the tags above; an unrecognised tag is ignored.
    /// </summary>
    public static string? BuildPromptBlock(string? inputTags)
    {
        if (string.IsNullOrWhiteSpace(inputTags)
            || !inputTags.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string? language = null;
        double? confidence = null;
        var uncertain = new List<string>();

        foreach (var part in inputTags.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = part.IndexOf('=');
            if (separator <= 0) continue;
            var key = part[..separator].Trim();
            var value = part[(separator + 1)..].Trim();

            if (key.Equals("lang", StringComparison.OrdinalIgnoreCase)) language = value;
            else if (key.Equals("conf", StringComparison.OrdinalIgnoreCase)
                && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            {
                confidence = parsed;
            }
            else if (key.Equals("uncertain", StringComparison.OrdinalIgnoreCase))
            {
                uncertain.AddRange(value.Split('|', StringSplitOptions.RemoveEmptyEntries));
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine("## This message was SPOKEN (voice note, transcribed automatically)");
        sb.Append("- Detected language: ").Append(string.IsNullOrWhiteSpace(language) ? "unknown" : language);
        if (confidence is { } c) sb.Append("; transcription confidence ").Append(c.ToString("0.00", CultureInfo.InvariantCulture));
        sb.AppendLine(".");
        sb.AppendLine("- The text is what the recogniser HEARD, not necessarily what was meant. Names, drug names, numbers and dates are the usual mistakes.");
        sb.AppendLine("- Do not force English: reply in the language the learner spoke in (keep OET and clinical terms in English).");

        if (uncertain.Count > 0)
        {
            sb.Append("- The recogniser was NOT sure of: ")
              .Append(string.Join(", ", uncertain.Select(w => "\"" + w + "\"")))
              .AppendLine(". Read these back exactly and ask the learner to confirm them before relying on them.");
        }

        var lowConfidence = confidence is < 0.55 || uncertain.Count > 0;
        if (lowConfidence)
        {
            sb.AppendLine("- Begin your reply by saying, verbatim, what you heard, and ask whether that is right, before answering.");
        }

        sb.AppendLine("- Never save, or act on, an exam date, a score or a profession taken from this recording until the learner has confirmed the exact value in a later message. Say the number or date back digit by digit.");
        return sb.ToString();
    }

    private static string Clean(string value) =>
        value.Replace(';', ' ').Replace('|', ' ').Replace('=', ' ').Replace('\n', ' ').Replace('\r', ' ').Trim();
}
