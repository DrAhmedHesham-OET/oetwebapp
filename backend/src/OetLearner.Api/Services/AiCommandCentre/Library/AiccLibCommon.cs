using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Library;

// AI Command Centre library module (owner specification v2.1, sections 10 and 13): shared helpers. Everything the module persists beyond the
// existing tables is an AiccDocument row of one of the kinds below (no new entity, no migration).

/// <summary>Document kinds this module keeps in the Command Centre document store (<see cref="AiccDocument"/>).</summary>
public static class AiccLibDocumentKinds
{
    public const string ExportFidelity = "export_fidelity";
    public const string TutorBookBuild = "tutor_book_build";
    public const string DuplicateOverride = "duplicate_override";
    public const string CurrencyTag = "currency_tag";
    public const string CurrencyAlert = "currency_alert";
    public const string CurrencyFlag = "currency_flag";
    public const string ExposureCounter = "exposure_counter";
    public const string MockAssemblyPlan = "mock_assembly_plan";
}

/// <summary>The version statuses a version must have reached before anything is exported or compiled from it.</summary>
public static class AiccLibStatuses
{
    public static readonly string[] Exportable = [AiccAssetStatuses.Approved, AiccAssetStatuses.Staged, AiccAssetStatuses.Published];

    /// <summary>The asset type of a QA Lab test fixture. Fixtures are not library content, so every library view and check leaves them out
    /// (the same rule <c>AiccAssetService.ListAsync</c> and the overview apply).</summary>
    public const string QaCaseAssetType = "qa_case";

    public static bool IsExportable(string status) => Exportable.Contains(status, StringComparer.Ordinal);
}

public static class AiccLibText
{
    /// <summary>Collapses every run of whitespace to one space and trims.</summary>
    public static string Collapse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var sb = new StringBuilder(value.Length);
        var pendingSpace = false;
        foreach (var ch in value)
        {
            if (char.IsWhiteSpace(ch))
            {
                pendingSpace = sb.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                sb.Append(' ');
                pendingSpace = false;
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    /// <summary>A lower-case ascii file-name fragment.</summary>
    public static string Slug(string? value, int max = 48)
    {
        var sb = new StringBuilder();
        var lastDash = true;
        foreach (var ch in value ?? "")
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
                lastDash = false;
            }
            else if (!lastDash)
            {
                sb.Append('-');
                lastDash = true;
            }

            if (sb.Length >= max) break;
        }

        var slug = sb.ToString().Trim('-');
        return slug.Length == 0 ? "export" : slug;
    }

    /// <summary>Lower-case letters and digits only, so "Occupational Therapy" and "occupational-therapy" compare equal.</summary>
    public static string NormKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        }

        return sb.ToString();
    }

    public static string? Clip(string? value, int max) => value is null || value.Length <= max ? value : value[..max];

    public static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string SafeNormalize(string value)
    {
        try
        {
            return value.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            // A string with a lone surrogate cannot be normalised; compare it as it is.
            return value;
        }
    }

    // Code points are written as numbers so the source stays plain ASCII (several of these are invisible).
    private const char LeftSingleQuote = (char)0x2018;
    private const char RightSingleQuote = (char)0x2019;
    private const char LeftDoubleQuote = (char)0x201C;
    private const char RightDoubleQuote = (char)0x201D;
    private const char Hyphen = (char)0x2010;
    private const char NonBreakingHyphen = (char)0x2011;
    private const char FigureDash = (char)0x2012;
    private const char EnDash = (char)0x2013;
    private const char EmDash = (char)0x2014;
    private const char MinusSign = (char)0x2212;
    private const char BulletGlyph = (char)0x2022;
    private const char SoftHyphen = (char)0x00AD;
    private const char ZeroWidthSpace = (char)0x200B;
    private const char ZeroWidthNonJoiner = (char)0x200C;
    private const char ZeroWidthJoiner = (char)0x200D;
    private const char ByteOrderMark = (char)0xFEFF;

    /// <summary>The Latin presentation ligatures (U+FB00 to U+FB06) as the letters they stand for. The PDF reader expands these in the text it
    /// extracts (<c>PdfPigPdfTextExtractor.ExpandLigatures</c>), so the comparison form expands them on both sides.</summary>
    private static string? LigatureLetters(char ch) => ch switch
    {
        (char)0xFB00 => "ff",
        (char)0xFB01 => "fi",
        (char)0xFB02 => "fl",
        (char)0xFB03 => "ffi",
        (char)0xFB04 => "ffl",
        (char)0xFB05 or (char)0xFB06 => "st",
        _ => null,
    };

    /// <summary>The comparison form used by the export fidelity check: Unicode NFC, every whitespace character removed, typographic quotes and
    /// dashes unified, Latin ligature characters expanded to their letters, soft hyphens and zero-width marks dropped, and the bullet glyph the
    /// PDF and Markdown renderers draw ignored. The characters themselves are compared exactly, so a changed, missing or extra letter, digit or
    /// symbol is a mismatch.</summary>
    public static string Squash(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var normalised = SafeNormalize(value);
        var sb = new StringBuilder(normalised.Length);
        foreach (var raw in normalised)
        {
            if (char.IsWhiteSpace(raw)) continue;
            var expanded = LigatureLetters(raw);
            if (expanded is not null)
            {
                sb.Append(expanded);
                continue;
            }

            var ch = raw switch
            {
                LeftSingleQuote or RightSingleQuote => '\'',
                LeftDoubleQuote or RightDoubleQuote => '"',
                Hyphen or NonBreakingHyphen or FigureDash or EnDash or EmDash or MinusSign => '-',
                _ => raw,
            };
            if (ch is BulletGlyph or SoftHyphen or ZeroWidthSpace or ZeroWidthNonJoiner or ZeroWidthJoiner or ByteOrderMark) continue;
            sb.Append(ch);
        }

        return sb.ToString();
    }

    /// <summary>The first index at which two strings differ, or the shorter length when one is a prefix of the other.</summary>
    public static int FirstDifference(string left, string right)
    {
        var limit = Math.Min(left.Length, right.Length);
        for (var index = 0; index < limit; index++)
        {
            if (left[index] != right[index]) return index;
        }

        return limit;
    }

    public static string Around(string value, int index, int radius = 24)
    {
        if (value.Length == 0) return "(nothing)";
        var start = Math.Max(0, index - radius);
        var length = Math.Min(value.Length - start, radius * 2);
        return length <= 0 ? "(end of text)" : value.Substring(start, length);
    }
}

public static class AiccLibDates
{
    public const string Format = "yyyy-MM-dd";

    public static DateOnly Today() => DateOnly.FromDateTime(DateTime.UtcNow);

    public static bool TryParse(string? value, out DateOnly date)
        => DateOnly.TryParseExact(value?.Trim(), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    public static string Text(DateOnly date) => date.ToString(Format, CultureInfo.InvariantCulture);
}

/// <summary>The plain text of an asset's content (every non-private value, in document order), used for similarity checks.</summary>
public static class AiccLibContent
{
    public static string PlainText(string? contentJson)
    {
        if (string.IsNullOrWhiteSpace(contentJson)) return "";
        var sb = new StringBuilder();
        foreach (var line in AiccAssetText.Flatten(contentJson)) sb.Append(line.Value).Append('\n');
        return sb.ToString();
    }
}

/// <summary>Word n-gram shingling and Jaccard similarity: the pure core of the originality guard (F08).</summary>
public static class AiccLibShingles
{
    public static IReadOnlyList<string> Tokens(string? text)
    {
        var tokens = new List<string>();
        if (string.IsNullOrEmpty(text)) return tokens;
        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (sb.Length > 0)
            {
                tokens.Add(sb.ToString());
                sb.Clear();
            }
        }

        if (sb.Length > 0) tokens.Add(sb.ToString());
        return tokens;
    }

    /// <summary>The set of hashed word n-grams of a text. A text shorter than <paramref name="size"/> words yields one shingle of all its words.</summary>
    public static HashSet<ulong> Set(string? text, int size)
    {
        var tokens = Tokens(text);
        var set = new HashSet<ulong>();
        if (tokens.Count == 0) return set;
        var width = Math.Clamp(size, 1, tokens.Count);
        unchecked
        {
            for (var start = 0; start + width <= tokens.Count; start++)
            {
                var hash = 14695981039346656037UL;
                for (var position = start; position < start + width; position++)
                {
                    foreach (var ch in tokens[position])
                    {
                        hash ^= ch;
                        hash *= 1099511628211UL;
                    }

                    hash ^= 0x20UL;
                    hash *= 1099511628211UL;
                }

                set.Add(hash);
            }
        }

        return set;
    }

    public static double Jaccard(HashSet<ulong> left, HashSet<ulong> right, out int shared)
    {
        shared = 0;
        if (left.Count == 0 || right.Count == 0) return 0;
        var small = left.Count <= right.Count ? left : right;
        var large = ReferenceEquals(small, left) ? right : left;
        foreach (var hash in small)
        {
            if (large.Contains(hash)) shared++;
        }

        var union = left.Count + right.Count - shared;
        return union <= 0 ? 0 : (double)shared / union;
    }
}

public sealed record AiccLibDiffSegment(string Op, string Text);

/// <summary>A word-level difference of two texts (longest common subsequence). Very long texts are reported as one replacement.</summary>
public static class AiccLibDiff
{
    public const string Equal = "equal";
    public const string Insert = "insert";
    public const string Delete = "delete";

    private const long MaxCells = 1_000_000;

    private static List<string> Tokens(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(text)) return result;
        foreach (Match match in Regex.Matches(text, @"\S+|\s+")) result.Add(match.Value);
        return result;
    }

    public static IReadOnlyList<AiccLibDiffSegment> Words(string? before, string? after)
    {
        var left = Tokens(before);
        var right = Tokens(after);
        var segments = new List<AiccLibDiffSegment>();

        void Add(string op, string text)
        {
            if (text.Length == 0) return;
            if (segments.Count > 0 && segments[^1].Op == op) segments[^1] = new AiccLibDiffSegment(op, segments[^1].Text + text);
            else segments.Add(new AiccLibDiffSegment(op, text));
        }

        if ((long)left.Count * right.Count > MaxCells)
        {
            Add(Delete, before ?? "");
            Add(Insert, after ?? "");
            return segments;
        }

        var table = new int[left.Count + 1, right.Count + 1];
        for (var row = left.Count - 1; row >= 0; row--)
        {
            for (var col = right.Count - 1; col >= 0; col--)
            {
                table[row, col] = left[row] == right[col]
                    ? table[row + 1, col + 1] + 1
                    : Math.Max(table[row + 1, col], table[row, col + 1]);
            }
        }

        var leftAt = 0;
        var rightAt = 0;
        while (leftAt < left.Count && rightAt < right.Count)
        {
            if (left[leftAt] == right[rightAt])
            {
                Add(Equal, left[leftAt]);
                leftAt++;
                rightAt++;
            }
            else if (table[leftAt + 1, rightAt] >= table[leftAt, rightAt + 1])
            {
                Add(Delete, left[leftAt]);
                leftAt++;
            }
            else
            {
                Add(Insert, right[rightAt]);
                rightAt++;
            }
        }

        while (leftAt < left.Count)
        {
            Add(Delete, left[leftAt]);
            leftAt++;
        }

        while (rightAt < right.Count)
        {
            Add(Insert, right[rightAt]);
            rightAt++;
        }

        return segments;
    }
}

/// <summary>Reads and writes this module's <see cref="AiccDocument"/> rows. The caller owns the transaction and the save.</summary>
internal static class AiccLibDocs
{
    public static AiccDocument Add(LearnerDbContext db, string kind, string? refId, string? status, object body, string createdBy)
    {
        var now = DateTimeOffset.UtcNow;
        var doc = new AiccDocument
        {
            Id = Guid.NewGuid().ToString("N"),
            Kind = kind,
            RefId = AiccLibText.Clip(refId, 64),
            Status = AiccLibText.Clip(status, 24),
            BodyJson = JsonSupport.Serialize(body),
            CreatedBy = AiccLibText.Clip(createdBy, 64) ?? "system",
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.AiccDocuments.Add(doc);
        return doc;
    }

    public static void Update(AiccDocument doc, object body, string? status)
    {
        doc.BodyJson = JsonSupport.Serialize(body);
        if (status is not null) doc.Status = AiccLibText.Clip(status, 24);
        doc.UpdatedAt = DateTimeOffset.UtcNow;
    }

    public static T Read<T>(AiccDocument doc) where T : class, new()
        => JsonSupport.Deserialize<T>(doc.BodyJson, new T());
}

/// <summary>One bulk-action result per requested item (bulk archive, bulk export, bulk checks).</summary>
public sealed record AiccLibBulkItem(string Id, bool Ok, string Message);
