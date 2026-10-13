using System.ComponentModel.DataAnnotations;

namespace OetLearner.Api.Domain;

/// <summary>
/// How the companion should teach. Serves F-011 (teaching-style preference),
/// F-050 (Socratic tutor) and F-052 (coach mode) — the source specification
/// lists them separately, but they are one choice from the learner's side:
/// "how do you want to be taught?"
/// </summary>
public enum CompanionTeachingStyle
{
    /// <summary>Answer directly, then explain. The default: most candidates are
    /// short on time and a question answered with a question is a cost.</summary>
    Direct = 0,

    /// <summary>F-050. Lead with a question that makes the learner reason it out,
    /// give the answer only after they try or ask for it.</summary>
    Socratic = 1,

    /// <summary>F-052. Motivational framing, progress-aware, short next steps.</summary>
    Coaching = 2,
}

/// <summary>How much detail the learner wants in a normal answer.</summary>
public enum CompanionExplanationDepth
{
    Brief = 0,
    Standard = 1,
    Deep = 2,
}

/// <summary>
/// F-010 — the learner's explicit reply-language preference. <see cref="Mixed"/>
/// (the default) keeps the historic behaviour: match the language the learner
/// writes in. English and Arabic pin the reply language either way.
/// </summary>
public enum CompanionLanguageMode
{
    /// <summary>Match the learner's language turn by turn (historic default).</summary>
    Mixed = 0,

    /// <summary>Always reply in English (the F-055 immersion mode, kept as a mode).</summary>
    English = 1,

    /// <summary>Always reply in Arabic, keeping English clinical/OET terms in English.</summary>
    Arabic = 2,
}

/// <summary>
/// One row per learner. Absent means every default, so the companion works
/// before a learner has expressed any preference — the row is created on first
/// save, never required.
/// </summary>
public sealed class CompanionPreference
{
    [Key]
    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    public CompanionTeachingStyle TeachingStyle { get; set; } = CompanionTeachingStyle.Direct;

    public CompanionExplanationDepth Depth { get; set; } = CompanionExplanationDepth.Standard;

    /// <summary>
    /// F-055 — English-only mode. When true the companion replies in English even
    /// to an Arabic message. Opt-in immersion, never imposed: defaulting this on
    /// would silently take away the Arabic support many candidates rely on.
    /// </summary>
    public bool EnglishOnly { get; set; }

    /// <summary>
    /// F-010 — the explicit English/Arabic/mixed preference. Kept in sync with
    /// <see cref="EnglishOnly"/> (English ⇔ true) so the older wire field and the
    /// composer's legacy branch keep working; the mode is the authoritative form.
    /// </summary>
    public CompanionLanguageMode LanguageMode { get; set; } = CompanionLanguageMode.Mixed;

    /// <summary>
    /// F-051 — examiner-mode teaching. When true the companion teaches the way the
    /// assessment works: which criteria are scored and what strengthens each one.
    /// It never claims to BE an examiner, never awards a mark or band, and never
    /// substitutes for a live exam role-play (the F-066 boundary stays).
    /// </summary>
    public bool ExaminerMode { get; set; }

    /// <summary>
    /// F-053 — Dr Hesham methodology emphasis. When true the companion prefers the
    /// approved methodology sources in its evidence and says when a rule follows
    /// the approved method. It is an emphasis over retrieved approved sources —
    /// the protected workshops stay excluded by the content boundary regardless
    /// of this flag.
    /// </summary>
    public bool MethodologyEmphasis { get; set; }

    /// <summary>
    /// F-116/F-118/F-122 (completion plan P09) — the learner's CONSENT for
    /// companion progress notifications: the scheduled weekly progress summary,
    /// relevance-matched practice alerts and positive-moment prompts. Opt-in:
    /// default false, and nothing is ever sent without it. Delivery still honours
    /// the platform's per-account quiet hours and channel toggles at send time,
    /// and email stays off for these events.
    /// </summary>
    public bool ProgressNotificationsEnabled { get; set; }

    /// <summary>Prefer a worked example from the learner's profession over prose.</summary>
    public bool PreferWorkedExamples { get; set; } = true;

    public DateTimeOffset UpdatedAt { get; set; }
}
