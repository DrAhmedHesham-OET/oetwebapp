using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Configuration;

/// <summary>
/// Server-only configuration for the native realtime Speaking providers.
/// Models, voices, timings, caps and retention are admin-panel tunables (owner directive 2026-10-23,
/// Admin &gt; Settings &gt; All backend tunables): those properties read the tunable and ignore any bound
/// configuration value. Only keys, URLs and the provider order seed stay configuration.
/// One provider session serves one attempt. The candidates for a NEW attempt are
/// <see cref="PrimaryProvider"/> first, then the other configured provider, each only
/// while it is configured, catalog-verified and its circuit is closed or probing,
/// and a failed creation may be retried by the browser on the next candidate. Provider errors are returned
/// to the caller and are never converted into a text, mock, or
/// batch-transcription fallback.
/// </summary>
public sealed class LiveVoiceOptions
{
    public const string SectionName = "LiveVoice";

    public string PrimaryProvider { get; set; } = "openai";

    public string OpenAiApiKey { get; set; } = string.Empty;
    public string OpenAiBaseUrl { get; set; } = "https://api.openai.com/v1/live/sessions";
    public string OpenAiModelsBaseUrl { get; set; } = "https://api.openai.com/v1/models";

    /// <summary>
    /// The GPT-Live model this project targets on <c>POST /v1/live/sessions</c>. OpenAI's models and deprecations
    /// pages (checked 5 Dec 2026) list <c>gpt-live-1.1</c> as an API model id at the same price as
    /// <c>gpt-live-1</c> ($0.05 per active minute), and retire <c>gpt-live-1</c> on 1 Jun 2027 (notice 1 Dec 2026).
    /// An earlier version of this file said 1.1 was only a ChatGPT product name; that is no longer true.
    /// </summary>
    public const string OpenAiLiveModel = "gpt-live-1.1";

    /// <summary>
    /// The previous model id, kept on the allowlist as the rollback route: switching the admin tunable back to it
    /// needs no deploy. OpenAI shuts it down on 1 Jun 2027, so remove it from <see cref="SupportedOpenAiLiveModels"/>
    /// and from the docs on that date.
    /// </summary>
    public const string OpenAiLiveModelRollback = "gpt-live-1";

    /// <summary>The GPT-Live model ids the Live endpoint accepts. Add one only when the API reference lists it.</summary>
    public static readonly IReadOnlyList<string> SupportedOpenAiLiveModels = new[] { OpenAiLiveModel, OpenAiLiveModelRollback };

    /// <summary>What an operator is told when the configured live model is not an API model id.</summary>
    public const string OpenAiModelSupportNote =
        "The OpenAI Live API accepts 'gpt-live-1.1' (current) and 'gpt-live-1' (rollback, shut down by OpenAI on 1 Jun 2027). "
        + "Any other id, including a ChatGPT product name, is refused, so OpenAI is not offered and the other provider carries the run. "
        + "Set the 'OpenAI live voice model' setting (LIVEVOICE__OPENAIMODEL) to gpt-live-1.1.";

    public string OpenAiModel { get => Tunables.SpeakingLiveOpenAiModel.Value; set { } }

    public string GeminiApiKey { get; set; } = string.Empty;
    public string GeminiBaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta/auth_tokens";
    public string GeminiModelsBaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta/models";
    public string GeminiWebSocketBaseUrl { get; set; } =
        "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContentConstrained";
    public string GeminiModel { get => Tunables.SpeakingLiveGeminiModel.Value; set { } }

    // The voice the patient speaks with: a two-by-two table per provider, gender by age band (under 45 / 45 and over),
    // chosen from the card (LiveVoicePatientIdentityResolver) so every card is the same person on every provider and after
    // a failover. A blank cell means the provider's own default voice. The defaults are English voices (OpenAI GPT-Live
    // documents quartz and ripple as Australian, willow as Irish, vesper as British); the owner confirms the picks by ear
    // and can override any cell with LIVEVOICE__OPENAIVOICEMALEOLDER and the like. GPT-Live fixes the voice at session
    // start, so it is sent when the session is created. Any voice in OpenAI's published catalogue may be used, not only
    // these four: see LiveVoiceOpenAiVoices for the full list OpenAI documents (20 Oct 2026).
    public string OpenAiVoiceFemaleYounger { get => Tunables.SpeakingLiveOpenAiVoiceFemaleYounger.Value; set { } }
    public string OpenAiVoiceFemaleOlder { get => Tunables.SpeakingLiveOpenAiVoiceFemaleOlder.Value; set { } }
    public string OpenAiVoiceMaleYounger { get => Tunables.SpeakingLiveOpenAiVoiceMaleYounger.Value; set { } }
    public string OpenAiVoiceMaleOlder { get => Tunables.SpeakingLiveOpenAiVoiceMaleOlder.Value; set { } }
    public string GeminiVoiceFemaleYounger { get => Tunables.SpeakingLiveGeminiVoiceFemaleYounger.Value; set { } }
    public string GeminiVoiceFemaleOlder { get => Tunables.SpeakingLiveGeminiVoiceFemaleOlder.Value; set { } }
    public string GeminiVoiceMaleYounger { get => Tunables.SpeakingLiveGeminiVoiceMaleYounger.Value; set { } }
    public string GeminiVoiceMaleOlder { get => Tunables.SpeakingLiveGeminiVoiceMaleOlder.Value; set { } }

    /// <summary>Kept so existing configuration still binds; it no longer has any effect. A Gemini
    /// token always lives until the role-play's hard stop plus 15 s (at most 1800 s from minting), so
    /// no value here can cut a conversation short (a 90 s lifetime did on 25 Sep 2026), and a larger
    /// one can never outlive the hard stop.</summary>
    public int GeminiTokenLifetimeSeconds { get; set; } = 900;
    public int GeminiNewSessionLifetimeSeconds { get => Tunables.SpeakingLiveGeminiNewSessionSeconds.Value; set { } }

    /// <summary>Timeout for one provider session-creation call (clamped 2..20). The learner is
    /// already inside the timed role-play, so a slow provider must give way to the next candidate
    /// quickly, and the ceiling stays below the browser's own 22 s create-call timeout so a slow
    /// provider always ends in the server's 503 (fail over) and never in a client-side timeout.</summary>
    public int ProviderRequestTimeoutSeconds { get => Tunables.SpeakingLiveProviderTimeoutSeconds.Value; set { } }

    /// <summary>The provider session-creation timeout actually applied: <see cref="ProviderRequestTimeoutSeconds"/>
    /// clamped to 2..20 s.</summary>
    public TimeSpan ProviderRequestTimeout() => TimeSpan.FromSeconds(Math.Clamp(ProviderRequestTimeoutSeconds, 2, 20));

    /// <summary>Server-side ceiling on one role-play (clamped 180..1800 s). A card's own
    /// <c>RolePlayTimeSeconds</c> above this is capped to it.</summary>
    public int MaxRoleplaySeconds { get => Tunables.SpeakingLiveMaxRoleplaySeconds.Value; set { } }

    /// <summary>Slack after the role-play deadline before the server force-ends the session and
    /// closes provider sessions (clamped 0..120 s). Covers the client's own stop and flush.</summary>
    public int HardStopGraceSeconds { get => Tunables.SpeakingLiveHardStopGraceSeconds.Value; set { } }

    /// <summary>How long after a role-play ended (or passed its hard stop) a late turn, transcript
    /// or recording is still accepted (clamped 60..3600 s), until grading freezes the transcript.</summary>
    public int TranscriptFlushGraceSeconds { get => Tunables.SpeakingLiveTranscriptFlushSeconds.Value; set { } }

    /// <summary>Provider sessions one role-play may open: retries, reloads and failover all count
    /// (clamped 1..10). A creation the provider refused is never recorded, so it does not count.</summary>
    public int MaxProviderSessionsPerRolePlay { get => Tunables.SpeakingLiveMaxProviderSessions.Value; set { } }

    /// <summary>Days that provider transcript and connection audit metadata are retained.</summary>
    public int RetentionDays { get => Tunables.SpeakingLiveRetentionDays.Value; set { } }

    public bool IsOpenAiConfigured => !string.IsNullOrWhiteSpace(OpenAiApiKey)
        && Uri.TryCreate(OpenAiBaseUrl, UriKind.Absolute, out _)
        && Uri.TryCreate(OpenAiModelsBaseUrl, UriKind.Absolute, out _)
        && !string.IsNullOrWhiteSpace(OpenAiModel);

    /// <summary>
    /// True when the configured OpenAI live model is one the Live endpoint accepts. A false value means every
    /// session creation is refused by the provider, so the provider must not be offered to a candidate (the
    /// catalog probe reports it) and the failover provider carries the run instead.
    /// </summary>
    public bool IsOpenAiModelSupported
        => !string.IsNullOrWhiteSpace(OpenAiModel)
            && SupportedOpenAiLiveModels.Contains(OpenAiModel.Trim(), StringComparer.OrdinalIgnoreCase);

    public bool IsGeminiConfigured => !string.IsNullOrWhiteSpace(GeminiApiKey)
        && Uri.TryCreate(GeminiBaseUrl, UriKind.Absolute, out _)
        && Uri.TryCreate(GeminiModelsBaseUrl, UriKind.Absolute, out _)
        && Uri.TryCreate(GeminiWebSocketBaseUrl, UriKind.Absolute, out _)
        && !string.IsNullOrWhiteSpace(GeminiModel);

    public bool IsConfigured(string provider) => NormalizeProvider(provider) switch
    {
        LiveVoiceProviders.OpenAi => IsOpenAiConfigured,
        LiveVoiceProviders.Gemini => IsGeminiConfigured,
        _ => false,
    };

    /// <summary>Both providers, <see cref="PrimaryProvider"/> first. A blank or unknown primary
    /// orders OpenAI first.</summary>
    public IReadOnlyList<string> ProviderOrder()
        => OetLearner.Api.Services.AiPipeline.LiveVoiceRouting.EnabledOrder() is { } saved
            ? saved
            : LegacyProviderOrder();

    /// <summary>The environment order, used until an owner-saved order has been loaded (and to create it at first setup).</summary>
    public IReadOnlyList<string> LegacyProviderOrder()
        => NormalizeProvider(PrimaryProvider) == LiveVoiceProviders.Gemini
            ? new[] { LiveVoiceProviders.Gemini, LiveVoiceProviders.OpenAi }
            : new[] { LiveVoiceProviders.OpenAi, LiveVoiceProviders.Gemini };

    public static string NormalizeProvider(string? provider)
        => provider?.Trim().ToLowerInvariant() switch
        {
            LiveVoiceProviders.OpenAi => LiveVoiceProviders.OpenAi,
            "openai-realtime" => LiveVoiceProviders.OpenAi,
            "realtime" => LiveVoiceProviders.OpenAi,
            LiveVoiceProviders.Gemini => LiveVoiceProviders.Gemini,
            "gemini-live" => LiveVoiceProviders.Gemini,
            _ => string.Empty,
        };
}

public static class LiveVoiceProviders
{
    public const string OpenAi = "openai";
    public const string Gemini = "gemini";

    public static IReadOnlyList<string> All { get; } = new[] { OpenAi, Gemini };
}

/// <summary>
/// The GPT-Live voices OpenAI publishes (API model reference, 20 Oct 2026) and the regional influence each one
/// carries, so an admin can judge a configured voice without guessing. The nine voices added on 16 Oct 2026
/// (nuri, juni, flitz, brise, sillage, nira, harema, shida, noeul) are in the catalogue too: they are real API
/// voices, but they are German, French, Hindi, Japanese and Korean, so they do not suit the English patient.
/// Only the API name matters when a voice is sent (<c>audio.output.voice</c>); the accent note is for humans.
/// </summary>
public static class LiveVoiceOpenAiVoices
{
    /// <summary>API voice name -> the accent (regional influence) OpenAI documents for it.</summary>
    public static readonly IReadOnlyDictionary<string, string> Accents =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // English
            ["quartz"] = "Australian",
            ["ripple"] = "Australian",
            ["vesper"] = "British",
            ["willow"] = "Irish",
            ["stone"] = "Irish",
            ["gleam"] = "North American",
            ["meridian"] = "North American",
            ["delta"] = "Southern U.S.",
            ["cinder"] = "Southern U.S.",
            ["beacon"] = "Filipino",
            // Portuguese
            ["bossa"] = "Brazilian Portuguese",
            ["tempo"] = "Brazilian Portuguese",
            // Added 16 Oct 2026
            ["nuri"] = "German",
            ["juni"] = "German",
            ["flitz"] = "German",
            ["brise"] = "French",
            ["sillage"] = "French",
            ["nira"] = "Hindi",
            ["harema"] = "Japanese",
            ["shida"] = "Japanese",
            ["noeul"] = "Korean",
        };

    /// <summary>The accent OpenAI documents for a voice; empty when the voice is not in the published catalogue.</summary>
    public static string AccentFor(string? voice)
        => voice is not null && Accents.TryGetValue(voice.Trim(), out var accent) ? accent : string.Empty;
}
