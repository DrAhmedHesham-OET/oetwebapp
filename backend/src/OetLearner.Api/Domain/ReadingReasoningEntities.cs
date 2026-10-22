using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

/// <summary>Lifecycle of one stored "Source Evidence &amp; Reasoning" version (owner brief 21 Oct 2026, Reading review).</summary>
public static class ReadingReasoningStatus
{
    /// <summary>Quoted words found in the exam text and the reasoning supports the approved answer: shown to candidates.</summary>
    public const string Validated = "Validated";

    /// <summary>Generated or attempted but not publishable: held for an administrator, never shown to a candidate.</summary>
    public const string NeedsReview = "NeedsReview";

    /// <summary>Replaced by a newer version, or invalidated because the question, key or source text changed.</summary>
    public const string Superseded = "Superseded";
}

/// <summary>
/// One versioned, validated "Source Evidence &amp; Reasoning" panel for one Reading question: the exact supporting
/// wording from the exam paper, what it means in context and why the approved option follows. Authoring-time content
/// (generated once, checked against the paper's own text, reused for every candidate) so a candidate view never calls
/// a model. The approved answer key stays the scoring truth; nothing here can change a mark.
///
/// <para>
/// The row is bound to the question as it was generated for (<see cref="QuestionFingerprint"/>), the approved key
/// (<see cref="AnswerKeyVersion"/>) and the paper text it quotes (<see cref="SourceAssetId"/> + <see cref="SourceVersion"/>).
/// A changed question or key stops the row being served at once (the fingerprint no longer matches); a changed paper text
/// supersedes it on the next sweep. Older versions are kept, never overwritten.
/// </para>
/// </summary>
[Index(nameof(ReadingQuestionId), nameof(QuestionFingerprint), nameof(ContentVersion), IsUnique = true,
    Name = "UX_ReadingQuestionReasoning_Question_Fingerprint_Version")]
[Index(nameof(PaperId), nameof(Status), Name = "IX_ReadingQuestionReasoning_Paper_Status")]
public sealed class ReadingQuestionReasoning
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string ReadingQuestionId { get; set; } = default!;

    [MaxLength(64)]
    public string PaperId { get; set; } = default!;

    /// <summary>"A", "B" or "C".</summary>
    [MaxLength(1)]
    public string PartCode { get; set; } = default!;

    /// <summary>The number the candidate sees (Part C is internal order + 6).</summary>
    public int QuestionNumber { get; set; }

    [MaxLength(16)]
    public string Status { get; set; } = ReadingReasoningStatus.NeedsReview;

    /// <summary>Why the row is held (e.g. quote_not_in_source, reasoning_not_supporting_key, source_text_unavailable).</summary>
    [MaxLength(64)]
    public string? StatusReason { get; set; }

    [Column(TypeName = "text")]
    public string? StatusDetail { get; set; }

    /// <summary>SHA-256 of the question as generated for (type, stem, options, approved key, accepted forms).</summary>
    [MaxLength(64)]
    public string QuestionFingerprint { get; set; } = default!;

    /// <summary>Short hash of the approved key + accepted forms at generation time.</summary>
    [MaxLength(16)]
    public string AnswerKeyVersion { get; set; } = default!;

    /// <summary>The primary QuestionPaper PDF the evidence was quoted from.</summary>
    [MaxLength(64)]
    public string? SourceAssetId { get; set; }

    /// <summary>Short hash of that PDF's extracted text at generation time.</summary>
    [MaxLength(16)]
    public string? SourceVersion { get; set; }

    /// <summary>1 for the first version of this question's reasoning, then 2, 3 ...</summary>
    public int ContentVersion { get; set; } = 1;

    [MaxLength(200)]
    public string SourceReference { get; set; } = string.Empty;

    [Column(TypeName = "text")]
    public string SourceEvidence { get; set; } = string.Empty;

    [Column(TypeName = "text")]
    public string Meaning { get; set; } = string.Empty;

    [Column(TypeName = "text")]
    public string WhyCorrect { get; set; } = string.Empty;

    [Column(TypeName = "text")]
    public string? WhyNotOthers { get; set; }

    /// <summary>"exact" (the quotation is a substring of the paper text) or "windowed" (every word found in order inside a short window; the PDF text layer interleaves columns).</summary>
    [MaxLength(16)]
    public string? QuoteMatch { get; set; }

    [MaxLength(120)]
    public string? Model { get; set; }

    [MaxLength(40)]
    public string PromptVersion { get; set; } = default!;

    /// <summary>Generation attempts spent on this fingerprint (bounded so a stubborn question cannot burn spend).</summary>
    public int Attempts { get; set; }

    public DateTimeOffset GeneratedAt { get; set; }
    public DateTimeOffset? ValidatedAt { get; set; }

    /// <summary>Set when an administrator wrote or approved the text.</summary>
    [MaxLength(64)]
    public string? ReviewedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
