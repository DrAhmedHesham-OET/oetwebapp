using System.ComponentModel.DataAnnotations;

namespace OetLearner.Api.Domain;

/// <summary>
/// Canonical vocabulary term. One row per distinct (Term, ExamTypeCode, ProfessionId).
/// See docs/VOCABULARY-MODULE.md §3 for the full contract.
/// </summary>
public class VocabularyTerm
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(128)]
    public string Term { get; set; } = default!;

    [MaxLength(1024)]
    public string? Definition { get; set; }

    [MaxLength(2048)]
    public string? ExampleSentence { get; set; }

    [MaxLength(1024)]
    public string? ContextNotes { get; set; }

    [MaxLength(16)]
    public string ExamTypeCode { get; set; } = default!;

    [MaxLength(32)]
    public string? ProfessionId { get; set; }              // null = general

    [MaxLength(64)]
    public string Category { get; set; } = default!;

    // ── Phase V1 additions ──────────────────────────────────────────────
    // IPA pronunciation string. Separate from AudioUrl (which is a playable URL).
    [MaxLength(64)]
    public string? IpaPronunciation { get; set; }

    [MaxLength(256)]
    public string? AudioUrl { get; set; }

    // Slow-speed and full-sentence audio variants for the Recalls "Listen & type" UX.
    [MaxLength(256)]
    public string? AudioSlowUrl { get; set; }

    [MaxLength(256)]
    public string? AudioSentenceUrl { get; set; }

    // British is canonical (`Term`). When the term has a notable American variant
    // we store it here so the diff classifier can flag `british_variant` errors
    // (e.g. typed "anemia" against canonical "anaemia").
    [MaxLength(128)]
    public string? AmericanSpelling { get; set; }

    // Link to a MediaAsset row when the audio was uploaded via the content pipeline.
    [MaxLength(64)]
    public string? AudioMediaAssetId { get; set; }

    // Audio provenance — recorded by the VocabularyAudioWorker so admins can
    // filter "regenerate where voice ≠ current" without re-listening to every
    // term. Set whenever the worker successfully writes (or rewrites) audio.
    //   AudioProvider       "elevenlabs" (legacy rows may show older providers).
    //   AudioVoice          the ElevenLabs voice id used for this term.
    //   AudioModelVariant   the ElevenLabs model id; null for legacy rows.
    //   AudioGeneratedAt    UTC timestamp of the last successful synthesis.
    [MaxLength(32)] public string? AudioProvider { get; set; }
    [MaxLength(64)] public string? AudioVoice { get; set; }
    [MaxLength(32)] public string? AudioModelVariant { get; set; }
    public DateTimeOffset? AudioGeneratedAt { get; set; }

    /// <summary>Links this term to a Voice Design bulk regeneration batch for
    /// progress tracking and filtering. Null for ad-hoc synthesis.</summary>
    [MaxLength(64)] public string? AudioBatchId { get; set; }

    [MaxLength(256)]
    public string? ImageUrl { get; set; }

    public string SynonymsJson { get; set; } = "[]";
    public string CollocationsJson { get; set; } = "[]";
    public string RelatedTermsJson { get; set; } = "[]";

    /// <summary>
    /// Recalls Content Pack v1 (2026-05-05): plausible learner mistakes for this
    /// term. Inputs to the spelling-diff classifier and "common error" hints.
    /// JSON array of strings, e.g. ["hemorrhage", "hemmorhage"] for "haemorrhage".
    /// </summary>
    public string CommonMistakesJson { get; set; } = "[]";

    /// <summary>
    /// Recalls Content Pack v1 (2026-05-05): similar-sounding distractors for the
    /// word-recognition quiz mode. JSON array of strings.
    /// </summary>
    public string SimilarSoundingJson { get; set; } = "[]";

    /// <summary>
    /// Recalls Content Pack v1 (2026-05-05): the year/source dimension of the
    /// matrix tag system. Multi-tag — a term may belong to several historical
    /// recall PDFs (e.g. "headaches" appears in old, 2023-2025 and 2026 sets).
    /// JSON array of canonical codes from <see cref="RecallSetCodes"/>, e.g.
    /// ["old", "2026"]. Empty array means the term is not part of any curated
    /// recall set yet.
    /// </summary>
    public string RecallSetCodesJson { get; set; } = "[]";

    /// <summary>
    /// Per-recall-set occurrence map — SOURCE OF TRUTH for the ×N badge. JSON
    /// object: canonical set code → cumulative times the term has been
    /// recalled under that set across every import, e.g.
    /// {"old":2,"2023-2025":3,"2026":12}. Each completed import ADDS to the
    /// relevant set's count rather than replacing it — re-uploading a word
    /// (whether under the same or a different recall set) always increments
    /// ×N; it is never ignored. Invariant: <see cref="ExamFrequencyCount"/>
    /// == sum(values); keys == <see cref="RecallSetCodesJson"/>. Empty "{}"
    /// until a set is first imported.
    /// </summary>
    public string RecallSetOccurrencesJson { get; set; } = "{}";

    /// <summary>
    /// How many times this term has appeared across recall exams — the learner
    /// "×N" badge. DERIVED CACHE of <see cref="RecallSetOccurrencesJson"/>:
    /// equals the sum of that map's per-set counts. Grows by one for every row
    /// occurrence encountered on every import commit, whether the word is
    /// brand-new (starts at 1) or already on file (incremented, never reset).
    /// </summary>
    public int ExamFrequencyCount { get; set; } = 1;

    [MaxLength(512)]
    public string? SourceProvenance { get; set; }           // Required at publish

    /// <summary>
    /// Free-preview flag (2026-05-30): when true this term is part of the
    /// limited free-preview Recall Vocabulary Bank visible to non-subscribed
    /// learners. When false, free learners see the term locked/blurred and must
    /// subscribe to unlock it. Subscribed learners always see every term.
    /// Admin-curated — there is no automatic selection.
    /// </summary>
    public bool IsFreePreview { get; set; }

    /// <summary>
    /// Listed under "Compound Words" (a closed compound written as one word), reviewed by hand and
    /// admin-editable. "Hyphenated Words" needs no flag: it is read from the spelling
    /// (<c>RecallWordTags</c>). Both are views of this same record.
    /// </summary>
    public bool IsCompoundWord { get; set; }

    [MaxLength(16)]
    public string Status { get; set; } = "draft";           // draft|active|archived

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Per-user SM-2 card state. Unique on (UserId, TermId).
/// </summary>
public class LearnerVocabulary
{
    [Key]
    public Guid Id { get; set; }

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    [MaxLength(64)]
    public string TermId { get; set; } = default!;

    [MaxLength(16)]
    public string Mastery { get; set; } = "new";

    public double EaseFactor { get; set; } = 2.5;
    public int IntervalDays { get; set; } = 1;
    public int ReviewCount { get; set; }
    public int CorrectCount { get; set; }
    public DateOnly? NextReviewDate { get; set; }
    public DateTimeOffset? LastReviewedAt { get; set; }
    public DateTimeOffset AddedAt { get; set; }

    /// <summary>
    /// Optional marker describing where the term was saved from.
    /// Format: "<module>:<id>[:<offset>]" e.g. "reading:cp-042:134", "writing:att-777",
    /// "speaking:session-55:12400" (ms offset), "mock:mock-12:words", "browse".
    /// See docs/VOCABULARY-MODULE.md §10.
    /// </summary>
    [MaxLength(128)]
    public string? SourceRef { get; set; }

    /// <summary>
    /// Recalls v1: learner-applied star flag. When true the card is prioritised
    /// in mixed queues and visible in the Starred-only quiz.
    /// </summary>
    public bool Starred { get; set; }

    /// <summary>
    /// Optional reason for starring: spelling | pronunciation | meaning | hearing | confused.
    /// </summary>
    [MaxLength(16)]
    public string? StarReason { get; set; }

    /// <summary>
    /// Last classified spelling-error code from the recalls spelling classifier.
    /// One of: correct, case_only, british_variant, missing_letter, extra_letter,
    /// transposition, double_letter, hyphen, homophone, unknown.
    /// </summary>
    [MaxLength(24)]
    public string? LastErrorTypeCode { get; set; }
}

/// <summary>
/// Aggregate record of one quiz session.
/// </summary>
public class VocabularyQuizResult
{
    [Key]
    public Guid Id { get; set; }

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    public int TermsQuizzed { get; set; }
    public int CorrectCount { get; set; }
    public int DurationSeconds { get; set; }

    /// <summary>Quiz format identifier. One of: definition_match, fill_blank,
    /// synonym_match, context_usage, audio_recognition. Default definition_match
    /// for backward compatibility with pre-V3 sessions.</summary>
    [MaxLength(32)]
    public string Format { get; set; } = "definition_match";

    public string ResultsJson { get; set; } = "[]";
    public DateTimeOffset CompletedAt { get; set; }
}
