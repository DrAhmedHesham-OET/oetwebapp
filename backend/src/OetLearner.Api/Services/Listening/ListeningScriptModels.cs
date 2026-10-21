namespace OetLearner.Api.Services.Listening;

// ═════════════════════════════════════════════════════════════════════════════
// Listening post-submission script — shared shapes (owner remediation spec,
// 21 Oct 2026, LIS-01 / LIS-02).
//
// A candidate who submits a Listening exam or a separate Part A / B / C can read
// the complete script of what they submitted, as plain text, with no dependency
// on time-coded segments. The text comes only from the paper's own Audio Script
// PDF (the text cached on the paper by ContentTextExtractionService); nothing is
// inferred, generated or taken from a different paper.
// ═════════════════════════════════════════════════════════════════════════════

/// <summary>One printable line of a Listening script.</summary>
/// <param name="Kind"><c>turn</c> (spoken text), <c>cue</c> (a pause or sound marker) or <c>heading</c>.</param>
/// <param name="Speaker">Speaker label as printed in the source; null when the source has none.</param>
/// <param name="Text">The line text.</param>
public sealed record ListeningScriptLine(string Kind, string? Speaker, string Text);

/// <summary>One section of a script: A1, A2, B, C1, C2 (or A / C when the extracts cannot be told apart).</summary>
/// <param name="Code"><c>A1</c> | <c>A2</c> | <c>A</c> | <c>B</c> | <c>C1</c> | <c>C2</c> | <c>C</c>.</param>
/// <param name="Part">Parent part: <c>A</c>, <c>B</c> or <c>C</c>.</param>
/// <param name="Title">Short heading, for example <c>Part A · Extract 1</c>.</param>
/// <param name="Lines">The section's lines in source order.</param>
public sealed record ListeningScriptSection(
    string Code,
    string Part,
    string Title,
    IReadOnlyList<ListeningScriptLine> Lines);

/// <summary>Result of parsing a paper's script text.</summary>
/// <param name="Status">See <see cref="ListeningScriptStatus"/>.</param>
/// <param name="Family">How the source is laid out: <c>text</c> (printed script) or <c>caption</c> (timed speaker captions); <c>none</c> when nothing was read.</param>
/// <param name="Sections">Verified sections; empty unless <paramref name="Status"/> is <c>verified</c>.</param>
/// <param name="Issues">Machine-readable reasons the script is not verified (empty when it is).</param>
/// <param name="CharacterCount">Length of the source text that was parsed.</param>
public sealed record ListeningScriptDocument(
    string Status,
    string Family,
    IReadOnlyList<ListeningScriptSection> Sections,
    IReadOnlyList<string> Issues,
    int CharacterCount);

/// <summary>What a learner is allowed to read after a submission.</summary>
/// <param name="State"><c>available</c> | <c>partial</c> | <c>unavailable</c>.</param>
/// <param name="Source"><c>text</c> (verified plain-text sections), <c>pdf</c> (original script PDF, full exams only) or <c>none</c>.</param>
/// <param name="Sections">Sections the learner may read; only submitted parts.</param>
/// <param name="PdfUrl">Original script PDF; only ever set for a full-paper attempt whose text is not verified.</param>
/// <param name="MissingParts">Submitted parts (A, B, C) that have no verified script.</param>
/// <param name="Message">Short, candidate-safe explanation when something is missing.</param>
public sealed record ListeningScriptAccess(
    string State,
    string Source,
    IReadOnlyList<ListeningScriptSection> Sections,
    string? PdfUrl,
    IReadOnlyList<string> MissingParts,
    string? Message);

public static class ListeningScriptStatus
{
    /// <summary>Part A, Part B and Part C were each located in the source text.</summary>
    public const string Verified = "verified";

    /// <summary>The text is readable but the three parts could not be told apart reliably.</summary>
    public const string WholeOnly = "whole_only";

    /// <summary>No usable text: missing, a scan with no text layer, or only a cover page.</summary>
    public const string NoText = "no_text";

    /// <summary>Text exists but is squashed, damaged or has lost its line structure.</summary>
    public const string Unreadable = "unreadable";
}

/// <summary>How usable a paper's cached Audio Script text is.</summary>
public enum ListeningScriptTextState
{
    Ok,
    Missing,
    Weak,
    Squashed,
    Damaged,
    Unstructured,
}

public static class ListeningScriptTextQuality
{
    /// <summary>A real OET Listening script runs to well over 17 000 characters; below this is a cover page or a footer.</summary>
    public const int MinimumCharacters = 5_000;

    public static ListeningScriptTextState Assess(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return ListeningScriptTextState.Missing;
        if (text.Length < MinimumCharacters) return ListeningScriptTextState.Weak;

        var spaces = 0;
        var newlines = 0;
        var damaged = 0;
        var tokens = 0;
        var longTokens = 0;
        var tokenLength = 0;
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (ch == ' ') spaces++;
                else if (ch == '\n') newlines++;
                if (tokenLength > 0)
                {
                    tokens++;
                    if (tokenLength > 28) longTokens++;
                    tokenLength = 0;
                }

                continue;
            }

            tokenLength++;
            if (ch == '�' || (ch >= '' && ch <= '')) damaged++;
        }

        if (tokenLength > 0)
        {
            tokens++;
            if (tokenLength > 28) longTokens++;
        }

        var length = (double)text.Length;

        // Words fused together: an older extractor read a whole page as one glyph run.
        if (spaces / length < 0.06 || (tokens > 0 && longTokens / (double)tokens > 0.04))
        {
            return ListeningScriptTextState.Squashed;
        }

        if (damaged / length > 0.005) return ListeningScriptTextState.Damaged;

        // A page read as one long line: paragraphs and speaker turns cannot be recovered.
        if (newlines * 1000.0 / length < 2.5) return ListeningScriptTextState.Unstructured;

        return ListeningScriptTextState.Ok;
    }

    /// <summary>Higher is better. Used to decide whether a re-extraction is an improvement.</summary>
    public static int Rank(ListeningScriptTextState state) => state switch
    {
        ListeningScriptTextState.Ok => 5,
        ListeningScriptTextState.Unstructured => 3,
        ListeningScriptTextState.Damaged => 2,
        ListeningScriptTextState.Squashed => 1,
        ListeningScriptTextState.Weak => 1,
        _ => 0,
    };
}
