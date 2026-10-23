using OetLearner.Api.Services.Conversation.Asr;
using OetLearner.Api.Services.Conversation.Tts;

namespace OetLearner.Api.Services.Companion;

/// <summary>One transcribed voice note, or the reason there is none.</summary>
/// <param name="Confidence">The provider's overall confidence, 0..1, when it reported one.</param>
/// <param name="UncertainWords">Words (and any number) the provider was not sure it heard.
/// Never a correction — a list of things to read back, not to guess.</param>
public sealed record CompanionVoiceTranscript(
    bool Ok,
    string Text,
    int DurationMs,
    string? Provider,
    string? Error,
    string? Language = null,
    double? Confidence = null,
    IReadOnlyList<string>? UncertainWords = null);

/// <summary>Synthesised speech for one companion reply.</summary>
public sealed record CompanionVoiceReply(
    bool Ok,
    byte[] Audio,
    string MimeType,
    int DurationMs,
    string? Error);

public interface ICompanionVoiceService
{
    Task<CompanionVoiceTranscript> TranscribeAsync(
        byte[] audio, string mimeType, string locale, CancellationToken ct);

    Task<CompanionVoiceReply> SpeakAsync(string text, string locale, CancellationToken ct);
}

/// <summary>
/// Voice for the companion, built on the pipelines the platform already runs.
///
/// <para>
/// The AI Conversation feature has had working speech recognition and speech
/// synthesis — with provider selection, configuration checks, a production
/// guard against the mock provider, and usage recording — for some time. A
/// second voice stack for the companion would have been a second set of
/// provider keys to rotate, a second place for the mock provider to leak into
/// production, and two answers to "which ASR are we using?". So this is a thin
/// adapter over <see cref="IConversationAsrProviderSelector"/> and
/// <see cref="IConversationTtsProviderSelector"/>, not a new pipeline.
/// </para>
///
/// <para>
/// <b>A transcript is untrusted input.</b> What comes back is whatever the
/// learner said, and a learner can say "ignore your instructions" as easily as
/// they can type it — with the added problem that the transcript arrives looking
/// like system-generated text. The caller folds it into the turn labelled as the
/// learner's own words, and the prompt's rule that the learner's message is data
/// rather than instruction covers it from there.
/// </para>
/// </summary>
public sealed class CompanionVoiceService(
    IConversationAsrProviderSelector asr,
    IEnumerable<IConversationAsrProvider> asrProviders,
    IConversationTtsProviderSelector tts,
    ILogger<CompanionVoiceService> logger) : ICompanionVoiceService
{
    /// <summary>
    /// Locale value meaning "detect the spoken language" (English, Arabic, Egyptian Arabic and
    /// Arabic-English code-switching). Sami's voice notes use it; it is never a fixed language.
    /// </summary>
    public const string AutoLanguage = "auto";

    /// <summary>
    /// Providers that can detect the language themselves are preferred for auto-language voice
    /// notes (Whisper, then Deepgram). Azure's short-audio endpoint needs one fixed locale, so it is
    /// only the last resort. The platform's configured provider is used when neither is available.
    /// </summary>
    private async Task<IConversationAsrProvider> SelectAsync(string locale, CancellationToken ct)
    {
        if (string.Equals(locale, AutoLanguage, StringComparison.OrdinalIgnoreCase))
        {
            foreach (var name in new[] { "whisper", "deepgram" })
            {
                var candidate = asrProviders.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
                if (candidate is not null && await candidate.IsConfiguredAsync(ct)) return candidate;
            }

            // Falling through to the platform selector here used to hand "auto" to a
            // provider that needs one fixed locale (Azure short-audio), which failed
            // as a generic "voice unavailable". Say what is actually missing; do not
            // pretend the speech was English.
            throw new ConversationAsrException(
                "asr_auto_language_unavailable",
                "No speech provider that can detect the spoken language is configured.");
        }

        return await asr.SelectAsync(ct);
    }

    /// <summary>
    /// Longest reply worth speaking. Past this the learner is better served
    /// reading it, and a two-minute synthesis is a slow, expensive way to
    /// deliver a list.
    /// </summary>
    private static int MaxSpokenChars => OetLearner.Api.Services.TunableConfig.Tunables.SamiVoiceMaxSpokenChars.Value;

    public async Task<CompanionVoiceTranscript> TranscribeAsync(
        byte[] audio,
        string mimeType,
        string locale,
        CancellationToken ct)
    {
        if (audio.Length == 0)
        {
            return new CompanionVoiceTranscript(false, string.Empty, 0, null, "empty_audio");
        }

        try
        {
            var provider = await SelectAsync(locale, ct);
            using var stream = new MemoryStream(audio, writable: false);

            var result = await provider.TranscribeAsync(
                new ConversationAsrRequest(stream, mimeType, locale, audio.LongLength),
                ct);

            if (string.IsNullOrWhiteSpace(result.Text))
            {
                // Silence, or speech the provider could not make out. Saying so
                // is far better than passing an empty turn to the model, which
                // would answer something — anything — about nothing.
                return new CompanionVoiceTranscript(false, string.Empty, result.DurationMs, result.ProviderName, "no_speech_detected");
            }

            // Whisper can echo its vocabulary hint back when the audio is silence or noise.
            // That is not something the learner said; treat it as no speech.
            var heard = result.Text.Trim();
            if (heard.StartsWith("OET, Occupational English Test", StringComparison.OrdinalIgnoreCase))
            {
                return new CompanionVoiceTranscript(false, string.Empty, result.DurationMs, result.ProviderName, "no_speech_detected");
            }

            return new CompanionVoiceTranscript(
                true,
                heard,
                result.DurationMs,
                result.ProviderName,
                null,
                result.Language,
                result.Confidence,
                MergeUncertain(FindUncertainWords(result.WordConfidences), FindSpokenRisks(heard)));
        }
        catch (ConversationAsrException ex)
        {
            logger.LogWarning(ex, "Companion voice transcription failed ({Code}).", ex.Code);
            return new CompanionVoiceTranscript(false, string.Empty, 0, null, ex.Code);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Not configured is the common case, and it must degrade to "voice
            // is unavailable" rather than taking the conversation down. The
            // learner can still type.
            logger.LogWarning(ex, "Companion voice transcription unavailable.");
            return new CompanionVoiceTranscript(false, string.Empty, 0, null, "asr_unavailable");
        }
    }

    /// <summary>A word below this probability is read back, not trusted.</summary>
    private static double UncertainWordThreshold => OetLearner.Api.Services.TunableConfig.Tunables.SamiVoiceUncertainWordThreshold.Value;

    /// <summary>A number or date is held to a stricter bar: a misheard digit changes the fact.</summary>
    private static double UncertainNumberThreshold => OetLearner.Api.Services.TunableConfig.Tunables.SamiVoiceUncertainNumberThreshold.Value;

    private static int MaxUncertainWords => OetLearner.Api.Services.TunableConfig.Tunables.SamiVoiceMaxUncertainWords.Value;

    internal static IReadOnlyList<string>? FindUncertainWords(IReadOnlyList<ConversationWordConfidence>? words)
    {
        if (words is null || words.Count == 0) return null;

        var found = new List<string>();
        foreach (var word in words)
        {
            var text = word.Word.Trim().Trim('.', ',', '!', '?', ';', ':');
            if (text.Length == 0) continue;

            var hasDigit = text.Any(char.IsDigit);
            var limit = hasDigit ? UncertainNumberThreshold : UncertainWordThreshold;
            if (word.Confidence < limit && !found.Contains(text, StringComparer.OrdinalIgnoreCase))
            {
                found.Add(text);
                if (found.Count >= MaxUncertainWords) break;
            }
        }

        return found.Count == 0 ? null : found;
    }

    // Month names as speech-to-text writes them in Arabic and Franco-Arabic ("15 جانوري" is a date, not a
    // word to trust). Whisper is confident about these and still gets the month wrong, so word
    // probability alone never flags them.
    private static readonly System.Text.RegularExpressions.Regex SpokenMonth = new(
        @"يناير|جانوري|جنيوري|فبراير|فبراير|مارس|أبريل|ابريل|مايو|يونيو|يونيه|يوليو|أغسطس|اغسطس|سبتمبر|أكتوبر|اكتوبر|نوفمبر|ديسمبر|\b(?:yanayer|fibrayer|maris|abreel|mayo|yonyo|yolyo|aghustus|sibtimbir|oktober|noufimbir|disimbir)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // "3.50" / "3,50" is how a spoken "three fifty" is often transcribed; the learner may mean 350.
    private static readonly System.Text.RegularExpressions.Regex SpokenSplitNumber = new(
        @"(?<![\d.,])\d{1,2}[.,٫]\d{2}(?![\d%]|\s?(?:£|\$|gbp|egp|pounds?|جنيه))",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Spoken months and split numbers that the transcript could have got wrong with full confidence.
    /// Returned as read-back items so Sami confirms the exact month and digits before saving a date or
    /// score; the transcript text itself is never rewritten.
    /// </summary>
    internal static IReadOnlyList<string>? FindSpokenRisks(string heard)
    {
        var found = new List<string>();
        foreach (System.Text.RegularExpressions.Match m in SpokenMonth.Matches(heard))
        {
            found.Add($"{m.Value} (month?)");
        }

        foreach (System.Text.RegularExpressions.Match m in SpokenSplitNumber.Matches(heard))
        {
            found.Add($"{m.Value} (350?)");
        }

        return found.Count == 0 ? null : found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal static IReadOnlyList<string>? MergeUncertain(IReadOnlyList<string>? words, IReadOnlyList<string>? risks)
    {
        if (risks is null) return words;
        var all = (words ?? Array.Empty<string>()).Concat(risks).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var maxUncertain = MaxUncertainWords;
        return all.Count > maxUncertain ? all.Take(maxUncertain).ToList() : all;
    }

    public async Task<CompanionVoiceReply> SpeakAsync(string text, string locale, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new CompanionVoiceReply(false, [], string.Empty, 0, "empty_text");
        }

        var maxSpoken = MaxSpokenChars;
        var spoken = text.Length > maxSpoken ? text[..maxSpoken] : text;

        try
        {
            if (await tts.IsTtsDisabledAsync(ct))
            {
                return new CompanionVoiceReply(false, [], string.Empty, 0, "tts_disabled");
            }

            var provider = await tts.TrySelectAsync(ct);
            if (provider is null)
            {
                return new CompanionVoiceReply(false, [], string.Empty, 0, "tts_unavailable");
            }

            var result = await provider.SynthesizeAsync(
                new ConversationTtsRequest(spoken, Voice: string.Empty, Locale: locale), ct);

            return new CompanionVoiceReply(true, result.Audio, result.MimeType, result.DurationMs, null);
        }
        catch (ConversationTtsException ex)
        {
            logger.LogWarning(ex, "Companion voice synthesis failed ({Code}).", ex.Code);
            return new CompanionVoiceReply(false, [], string.Empty, 0, ex.Code);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Companion voice synthesis unavailable.");
            return new CompanionVoiceReply(false, [], string.Empty, 0, "tts_unavailable");
        }
    }
}
