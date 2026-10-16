using System.Text;

namespace OetLearner.Api.Services.Content;

/// <summary>
/// PdfPig-backed implementation of <see cref="IPdfTextExtractor"/>.
///
/// Text is reconstructed from PdfPig's WORD boxes rather than <c>page.Text</c>.
/// <c>page.Text</c> concatenates glyphs in content-stream order with no word
/// spacing and no line breaks, which produces a long unusable run: a Listening
/// question paper came out at ~25 000 characters from which not one printed
/// question could be read back. Grouping words into lines by their vertical
/// position and ordering them left-to-right restores the printed layout, which
/// is what every downstream consumer (Part B/C stem recovery, AI grounding)
/// actually needs.
///
/// Returns an empty string on any failure — a corrupted PDF, or a scanned /
/// image-only one with no text layer — so callers can fall back to OCR or skip
/// the asset, matching the no-op implementation's semantics.
/// </summary>
public sealed class PdfPigPdfTextExtractor : IPdfTextExtractor
{
    private readonly ILogger<PdfPigPdfTextExtractor> _logger;

    public PdfPigPdfTextExtractor(ILogger<PdfPigPdfTextExtractor> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Two words belong to the same printed line when their baselines sit within
    /// this fraction of the line's own height. Generous enough for the slight
    /// baseline drift in a scanned-then-OCR'd page, tight enough not to merge
    /// adjacent lines.
    /// </summary>
    private const double SameLineTolerance = 0.6;

    /// <summary>
    /// Watermark filter. The Atlas/Nova question papers carry a diagonal
    /// ~118pt "SAMPLE" (or "BLANK") watermark. PdfPig reports each rotated glyph
    /// as its own one-letter word, and because <see cref="SameLineTolerance"/>
    /// scales with the word's own height a huge glyph joins whatever question
    /// line sits near it — the lone S/A/M/P/L/E letters that leaked into
    /// published Part B/C stems and options. Body and heading text on an exam
    /// paper is never an inch tall nor several times the page's typical height.
    /// </summary>
    private const double MaxWordHeightPoints = 72;
    private const double MaxWordHeightToMedian = 3;

    /// <summary>Kept as two newlines, the separator callers already parse against.</summary>
    private const string PageSeparator = "\n\n";

    public async Task<string> ExtractAsync(Stream pdfStream, CancellationToken ct)
    {
        var pages = await ExtractPagesAsync(pdfStream, ct);
        var text = string.Join(PageSeparator, pages).Trim();
        // Diagnostics only (the "pdf.extract.done" log line); never affects the result.
        PdfExtractionFacts.RecordEmbedded(pages.Count, text.Length);
        return text;
    }

    public Task<IReadOnlyList<string>> ExtractPagesAsync(Stream pdfStream, CancellationToken ct)
        => ExtractPagesAsync(pdfStream, markLostGlyphs: false, ct);

    /// <param name="markLostGlyphs">Leave a U+FFFD per glyph the font could not map, so the caller can
    /// treat the page as damaged. Off for content imports, which must never receive the marks.</param>
    public async Task<IReadOnlyList<string>> ExtractPagesAsync(
        Stream pdfStream, bool markLostGlyphs, CancellationToken ct)
    {
        try
        {
            // PdfPig requires a seekable stream; always copy to MemoryStream for safety.
            using var ms = new MemoryStream();
            await pdfStream.CopyToAsync(ms, ct);
            ms.Position = 0;

            using var doc = UglyToad.PdfPig.PdfDocument.Open(ms);
            var pages = new List<string>();

            foreach (var page in doc.GetPages())
            {
                ct.ThrowIfCancellationRequested();
                // Empty pages are kept, not dropped: the index of a page in this
                // list IS its page number, so skipping a blank cover page would
                // shift every citation in the document by one.
                pages.Add(ExtractPage(page, markLostGlyphs));
            }

            // A PDF with no text layer yields only stray marks; let the caller
            // fall through to OCR rather than caching noise.
            return pages.All(string.IsNullOrWhiteSpace) ? [] : pages;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "PdfPig extraction failed; returning no pages.");
            return [];
        }
    }

    private static string ExtractPage(UglyToad.PdfPig.Content.Page page, bool markLostGlyphs)
    {
        var words = page.GetWords()
            .Where(word => !string.IsNullOrWhiteSpace(word.Text))
            .ToList();

        // Some producers emit no word boxes at all; fall back to the raw run so
        // the asset is not treated as textless.
        if (words.Count == 0) return ExpandLigatures(page.Text ?? string.Empty);

        // Drop watermark glyphs (see MaxWordHeightPoints): anything off the
        // page's dominant text orientation, or far taller than its body text.
        var dominant = words.GroupBy(w => w.TextOrientation).MaxBy(g => g.Count())!.Key;
        var heights = words.Where(w => w.TextOrientation == dominant).Select(w => w.BoundingBox.Height).Order().ToList();
        var medianHeight = heights[heights.Count / 2];
        words = words
            .Where(w => w.TextOrientation == dominant
                && w.BoundingBox.Height <= MaxWordHeightPoints
                && w.BoundingBox.Height <= medianHeight * MaxWordHeightToMedian)
            .ToList();
        if (words.Count == 0) return string.Empty;

        var lines = new List<List<UglyToad.PdfPig.Content.Word>>();
        foreach (var word in words.OrderByDescending(w => w.BoundingBox.Bottom).ThenBy(w => w.BoundingBox.Left))
        {
            var height = Math.Max(word.BoundingBox.Height, 1);
            var current = lines.Count > 0 ? lines[^1] : null;
            if (current is not null
                && Math.Abs(current[0].BoundingBox.Bottom - word.BoundingBox.Bottom) <= height * SameLineTolerance)
            {
                current.Add(word);
                continue;
            }
            lines.Add([word]);
        }

        var builder = new StringBuilder();
        foreach (var line in lines)
        {
            if (builder.Length > 0) builder.Append('\n');
            builder.Append(string.Join(' ', line
                .OrderBy(word => word.BoundingBox.Left)
                .Select(word => word.Text)));
        }
        // Glyphs the font could not map to Unicode come back as empty letters, so the word silently
        // loses them ("Writing" read as "Wring"). Leave one replacement mark per lost glyph so the
        // page is recognised as damaged and sent to OCR instead of being trusted.
        var lost = markLostGlyphs
            ? page.Letters.Count(l => string.IsNullOrEmpty(l.Value) || l.Value == "�") + GapsInsideWords(words)
            : 0;
        if (lost >= 1) builder.Append('\n').Append('�', Math.Min(lost, 20));
        return ExpandLigatures(builder.ToString());
    }

    /// <summary>
    /// A glyph the font could not map leaves a hole inside its word ("Wring" for "Writing"): the next
    /// letter starts well past where the previous one ended. Counts those holes.
    /// </summary>
    private static int GapsInsideWords(IEnumerable<UglyToad.PdfPig.Content.Word> words)
    {
        var holes = 0;
        foreach (var word in words)
        {
            var letters = word.Letters;
            for (var i = 1; i < letters.Count; i++)
            {
                var gap = letters[i].StartBaseLine.X - letters[i - 1].EndBaseLine.X;
                var width = Math.Max(letters[i - 1].Width, 1);
                if (gap > 0.6 * width && gap > 1.5) holes++;
            }
        }

        return holes;
    }

    /// <summary>
    /// Typeset ligature glyphs (U+FB00-FB06) reach the text layer as one presentation character, so
    /// "office" read back as "oﬃce" and never matched a search. Expanded explicitly instead of
    /// NFKC, which would also rewrite units such as the square in "kg/m²". A soft hyphen is
    /// invisible in print and is dropped.
    /// </summary>
    internal static string ExpandLigatures(string text)
    {
        if (text.Length == 0) return text;
        var sb = (StringBuilder?)null;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var replacement = c switch
            {
                'ﬀ' => "ff",
                'ﬁ' => "fi",
                'ﬂ' => "fl",
                'ﬃ' => "ffi",
                'ﬄ' => "ffl",
                'ﬅ' or 'ﬆ' => "st",
                '­' => string.Empty,
                _ => null,
            };
            if (replacement is null)
            {
                sb?.Append(c);
                continue;
            }

            sb ??= new StringBuilder(text.Length + 8).Append(text, 0, i);
            sb.Append(replacement);
        }

        return sb?.ToString() ?? text;
    }

    /// <summary>
    /// True when a page's text layer is corrupt rather than missing: replacement characters or
    /// private-use glyphs (a font whose ligatures have no Unicode mapping) in more than 1% of the
    /// characters. Such a page is read by OCR instead of being trusted.
    /// </summary>
    internal static bool LooksDamaged(string text)
    {
        if (text.Length < 20) return false;
        var bad = 0;
        foreach (var c in text)
        {
            if (c == '�' || (c >= '' && c <= '')) bad++;
        }

        return bad >= 1;
    }
}
