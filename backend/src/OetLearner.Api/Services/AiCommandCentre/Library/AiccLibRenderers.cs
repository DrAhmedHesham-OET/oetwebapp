using System.Buffers;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using OetLearner.Api.Services.Content;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace OetLearner.Api.Services.AiCommandCentre.Library;

// The four export renderers and the four readers that prove them (F04). Every renderer works from the same AiccLibRenderDoc, and every reader
// extracts the visible text of what the renderer produced, so the fidelity check compares real file contents and not the renderer's own input.

internal static class AiccLibPdfRenderer
{
    /// <summary>Every page footer starts with this text; the reader drops those lines before comparing.</summary>
    public const string FooterMarker = "OET AI Command Centre export";

    /// <summary>The bullet character (U+2022), written as a code point so the source stays plain ASCII.</summary>
    public static readonly string BulletGlyph = char.ConvertFromUtf32(0x2022);

    static AiccLibPdfRenderer()
    {
        // QuestPDF Community licence (free for organisations under USD 1M annual revenue), accepted the same way WritingPdfService accepts it.
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static byte[] Render(AiccLibRenderDoc doc)
    {
        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(48);
                // Ligatures off, exactly as ListeningScriptPdfService does: with them on, the font draws "ti" and "tt" as single glyphs the PDF
                // text layer cannot map back ("Prac ce"), which would also fail the fidelity check on ordinary words.
                page.DefaultTextStyle(style => style.FontSize(10.5f).DisableFontFeature("clig").DisableFontFeature("liga"));

                page.Content().Column(column =>
                {
                    column.Spacing(6);
                    foreach (var block in doc.Blocks) AddBlock(column, block);
                });

                page.Footer().AlignRight().Text(text =>
                {
                    text.DefaultTextStyle(style => style.FontSize(8).FontColor(Colors.Grey.Darken1));
                    text.Span(FooterMarker + " | page ");
                    text.CurrentPageNumber();
                    text.Span(" of ");
                    text.TotalPages();
                });
            });
        });

        // The same call WritingPdfService makes; the provenance is also printed as visible text, so the file never depends on its metadata.
        document.WithMetadata(new DocumentMetadata
        {
            Title = doc.Title,
            Author = "OET AI Command Centre",
            Subject = doc.Subject,
            Keywords = doc.Keywords,
            Creator = "OET AI Command Centre",
            Producer = "OET AI Command Centre",
            CreationDate = DateTimeOffset.UtcNow,
            ModifiedDate = DateTimeOffset.UtcNow,
        });
        return document.GeneratePdf();
    }

    private static void AddBlock(ColumnDescriptor column, AiccLibBlock block)
    {
        switch (block.Kind)
        {
            case AiccLibBlockKinds.Title:
                column.Item().Text(block.Text).FontSize(22).Bold();
                break;
            case AiccLibBlockKinds.Subtitle:
                column.Item().Text(block.Text).FontSize(12).FontColor(Colors.Grey.Darken2);
                break;
            case AiccLibBlockKinds.Heading1:
                column.Item().PaddingTop(10).Text(block.Text).FontSize(14).Bold();
                break;
            case AiccLibBlockKinds.Heading2:
                column.Item().PaddingTop(6).Text(block.Text).FontSize(12).Bold();
                break;
            case AiccLibBlockKinds.Bullet:
                column.Item().Row(row =>
                {
                    row.ConstantItem(14).Text(BulletGlyph);
                    row.RelativeItem().Text(block.Text).LineHeight(1.3f);
                });
                break;
            case AiccLibBlockKinds.KeyValue:
                column.Item().Text(text =>
                {
                    var cut = Math.Clamp(block.LabelLength, 0, block.Text.Length);
                    if (cut > 0) text.Span(block.Text[..cut]).Bold();
                    text.Span(block.Text[cut..]);
                });
                break;
            case AiccLibBlockKinds.PageBreak:
                column.Item().PageBreak();
                break;
            default:
                column.Item().Text(block.Text).LineHeight(1.3f);
                break;
        }
    }
}

internal static class AiccLibPdfReader
{
    /// <summary>The visible text of a PDF with the page footers removed, or null when the file has no readable text layer.</summary>
    public static async Task<string?> TextAsync(byte[] pdf, CancellationToken ct)
    {
        var extractor = new PdfPigPdfTextExtractor(NullLogger<PdfPigPdfTextExtractor>.Instance);
        using var stream = new MemoryStream(pdf, writable: false);
        var pages = await extractor.ExtractPagesAsync(stream, ct);
        if (pages.Count == 0) return null;
        var kept = new List<string>();
        foreach (var page in pages)
        {
            foreach (var line in page.Split('\n'))
            {
                if (line.TrimStart().StartsWith(AiccLibPdfRenderer.FooterMarker, StringComparison.Ordinal)) continue;
                kept.Add(line);
            }
        }

        return string.Join("\n", kept);
    }
}

internal static class AiccLibDocxRenderer
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private const string ContentTypes = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/><Override PartName="/word/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml"/><Override PartName="/word/numbering.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.numbering+xml"/><Override PartName="/docProps/core.xml" ContentType="application/vnd.openxmlformats-package.core-properties+xml"/></Types>
        """;

    private const string RootRels = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties" Target="docProps/core.xml"/></Relationships>
        """;

    private const string DocumentRels = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/numbering" Target="numbering.xml"/></Relationships>
        """;

    private const string Styles = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <w:styles xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii="Calibri" w:hAnsi="Calibri" w:cs="Calibri"/><w:sz w:val="22"/><w:szCs w:val="22"/><w:lang w:val="en-GB"/></w:rPr></w:rPrDefault><w:pPrDefault><w:pPr><w:spacing w:after="120" w:line="276" w:lineRule="auto"/></w:pPr></w:pPrDefault></w:docDefaults><w:style w:type="paragraph" w:default="1" w:styleId="Normal"><w:name w:val="Normal"/><w:qFormat/></w:style><w:style w:type="paragraph" w:styleId="Title"><w:name w:val="Title"/><w:basedOn w:val="Normal"/><w:next w:val="Normal"/><w:qFormat/><w:pPr><w:spacing w:after="200"/></w:pPr><w:rPr><w:b/><w:sz w:val="44"/><w:szCs w:val="44"/></w:rPr></w:style><w:style w:type="paragraph" w:styleId="Subtitle"><w:name w:val="Subtitle"/><w:basedOn w:val="Normal"/><w:next w:val="Normal"/><w:qFormat/><w:pPr><w:spacing w:after="200"/></w:pPr><w:rPr><w:color w:val="595959"/><w:sz w:val="26"/><w:szCs w:val="26"/></w:rPr></w:style><w:style w:type="paragraph" w:styleId="Heading1"><w:name w:val="heading 1"/><w:basedOn w:val="Normal"/><w:next w:val="Normal"/><w:qFormat/><w:pPr><w:keepNext/><w:spacing w:before="280" w:after="100"/><w:outlineLvl w:val="0"/></w:pPr><w:rPr><w:b/><w:sz w:val="30"/><w:szCs w:val="30"/></w:rPr></w:style><w:style w:type="paragraph" w:styleId="Heading2"><w:name w:val="heading 2"/><w:basedOn w:val="Normal"/><w:next w:val="Normal"/><w:qFormat/><w:pPr><w:keepNext/><w:spacing w:before="200" w:after="80"/><w:outlineLvl w:val="1"/></w:pPr><w:rPr><w:b/><w:sz w:val="26"/><w:szCs w:val="26"/></w:rPr></w:style></w:styles>
        """;

    private static readonly string Numbering =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
        + "<w:numbering xmlns:w=\"" + W + "\"><w:abstractNum w:abstractNumId=\"0\"><w:multiLevelType w:val=\"hybridMultilevel\"/>"
        + "<w:lvl w:ilvl=\"0\"><w:start w:val=\"1\"/><w:numFmt w:val=\"bullet\"/><w:lvlText w:val=\"" + AiccLibPdfRenderer.BulletGlyph + "\"/><w:lvlJc w:val=\"left\"/>"
        + "<w:pPr><w:ind w:left=\"720\" w:hanging=\"360\"/></w:pPr></w:lvl></w:abstractNum><w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num></w:numbering>";

    public static byte[] Render(AiccLibRenderDoc doc)
    {
        var body = new StringBuilder();
        foreach (var block in doc.Blocks) body.Append(Paragraph(block));

        var document =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
            + "<w:document xmlns:w=\"" + W + "\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><w:body>"
            + body
            + "<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1134\" w:right=\"1134\" w:bottom=\"1134\" w:left=\"1134\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/></w:sectPr>"
            + "</w:body></w:document>";

        var created = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        var core =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
            + "<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">"
            + "<dc:title>" + Esc(doc.Title) + "</dc:title><dc:subject>" + Esc(doc.Subject) + "</dc:subject><dc:creator>OET AI Command Centre</dc:creator>"
            + "<cp:keywords>" + Esc(doc.Keywords) + "</cp:keywords><dcterms:created xsi:type=\"dcterms:W3CDTF\">" + created + "</dcterms:created></cp:coreProperties>";

        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            AddEntry(zip, "[Content_Types].xml", ContentTypes);
            AddEntry(zip, "_rels/.rels", RootRels);
            AddEntry(zip, "word/document.xml", document);
            AddEntry(zip, "word/_rels/document.xml.rels", DocumentRels);
            AddEntry(zip, "word/styles.xml", Styles);
            AddEntry(zip, "word/numbering.xml", Numbering);
            AddEntry(zip, "docProps/core.xml", core);
        }

        return stream.ToArray();
    }

    private static void AddEntry(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var entryStream = entry.Open();
        var bytes = new UTF8Encoding(false).GetBytes(content);
        entryStream.Write(bytes, 0, bytes.Length);
    }

    private static string Paragraph(AiccLibBlock block)
    {
        switch (block.Kind)
        {
            case AiccLibBlockKinds.Title:
                return "<w:p><w:pPr><w:pStyle w:val=\"Title\"/></w:pPr>" + Run(block.Text, false) + "</w:p>";
            case AiccLibBlockKinds.Subtitle:
                return "<w:p><w:pPr><w:pStyle w:val=\"Subtitle\"/></w:pPr>" + Run(block.Text, false) + "</w:p>";
            case AiccLibBlockKinds.Heading1:
                return "<w:p><w:pPr><w:pStyle w:val=\"Heading1\"/></w:pPr>" + Run(block.Text, false) + "</w:p>";
            case AiccLibBlockKinds.Heading2:
                return "<w:p><w:pPr><w:pStyle w:val=\"Heading2\"/></w:pPr>" + Run(block.Text, false) + "</w:p>";
            case AiccLibBlockKinds.Bullet:
                return "<w:p><w:pPr><w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr></w:pPr>" + Run(block.Text, false) + "</w:p>";
            case AiccLibBlockKinds.KeyValue:
                {
                    var cut = Math.Clamp(block.LabelLength, 0, block.Text.Length);
                    return "<w:p>" + (cut > 0 ? Run(block.Text[..cut], true) : "") + Run(block.Text[cut..], false) + "</w:p>";
                }
            case AiccLibBlockKinds.PageBreak:
                return "<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>";
            default:
                return "<w:p>" + Run(block.Text, false) + "</w:p>";
        }
    }

    private static string Run(string text, bool bold)
    {
        if (text.Length == 0) return "";
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var sb = new StringBuilder();
        sb.Append(bold ? "<w:r><w:rPr><w:b/></w:rPr>" : "<w:r>");
        for (var index = 0; index < lines.Length; index++)
        {
            if (index > 0) sb.Append("<w:br/>");
            sb.Append("<w:t xml:space=\"preserve\">").Append(Esc(lines[index].Replace("\t", "    "))).Append("</w:t>");
        }

        sb.Append("</w:r>");
        return sb.ToString();
    }

    /// <summary>XML-escapes text and drops the characters XML 1.0 cannot carry (control characters, lone surrogates).</summary>
    private static string Esc(string text)
    {
        var sb = new StringBuilder(text.Length + 16);
        for (var index = 0; index < text.Length; index++)
        {
            var ch = text[index];
            if (char.IsHighSurrogate(ch) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                sb.Append(ch).Append(text[index + 1]);
                index++;
                continue;
            }

            if (!XmlConvert.IsXmlChar(ch)) continue;
            switch (ch)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                default: sb.Append(ch); break;
            }
        }

        return sb.ToString();
    }
}

internal static class AiccLibDocxReader
{
    /// <summary>The visible text of a .docx: every paragraph of word/document.xml, with line breaks kept.</summary>
    public static string Text(byte[] docx)
    {
        using var stream = new MemoryStream(docx, writable: false);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var entry = zip.GetEntry("word/document.xml") ?? throw new InvalidDataException("The package has no word/document.xml part.");
        using var entryStream = entry.Open();
        var xml = XDocument.Load(entryStream);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var paragraphs = new List<string>();
        foreach (var paragraph in xml.Descendants(w + "p"))
        {
            var sb = new StringBuilder();
            foreach (var element in paragraph.Descendants())
            {
                if (element.Name == w + "t") sb.Append(element.Value);
                else if (element.Name == w + "br" && (string?)element.Attribute(w + "type") != "page") sb.Append('\n');
                else if (element.Name == w + "tab") sb.Append(' ');
            }

            paragraphs.Add(sb.ToString());
        }

        return string.Join("\n", paragraphs);
    }
}

internal static class AiccLibMarkdownRenderer
{
    private const string Escapable = "\\*_`[]<>#|~-+";

    private static readonly Regex Unescaper = new(@"\\([\\*_`\[\]<>#|~\-+.)])", RegexOptions.Compiled);

    /// <summary>Backslash-escapes the characters Markdown reads as markup, and a "1." or "1)" at the start of a line, so the file reads back as
    /// the same text. <see cref="Unescape"/> is its exact inverse.</summary>
    public static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length + 8);
        var atLineStart = true;
        for (var index = 0; index < text.Length; index++)
        {
            var ch = text[index];
            if (ch == '\r') continue;
            if (ch == '\n')
            {
                sb.Append('\n');
                atLineStart = true;
                continue;
            }

            if (Escapable.IndexOf(ch) >= 0)
            {
                sb.Append('\\').Append(ch);
                atLineStart = false;
                continue;
            }

            if (atLineStart && char.IsAsciiDigit(ch))
            {
                var end = index;
                while (end < text.Length && char.IsAsciiDigit(text[end])) end++;
                if (end < text.Length && (text[end] == '.' || text[end] == ')'))
                {
                    sb.Append(text, index, end - index).Append('\\').Append(text[end]);
                    index = end;
                    atLineStart = false;
                    continue;
                }
            }

            sb.Append(ch);
            if (!char.IsWhiteSpace(ch)) atLineStart = false;
        }

        return sb.ToString();
    }

    public static string Unescape(string text) => Unescaper.Replace(text, "$1");

    public static string Render(AiccLibRenderDoc doc)
    {
        var sb = new StringBuilder();
        var previousWasList = false;
        foreach (var block in doc.Blocks)
        {
            var isList = block.Kind is AiccLibBlockKinds.Bullet or AiccLibBlockKinds.KeyValue;
            if (previousWasList && !isList) sb.Append('\n');
            previousWasList = isList;
            switch (block.Kind)
            {
                case AiccLibBlockKinds.Title:
                    sb.Append("# ").Append(Escape(AiccLibText.Collapse(block.Text))).Append("\n\n");
                    break;
                case AiccLibBlockKinds.Subtitle:
                    sb.Append("> ").Append(Escape(block.Text).Replace("\n", "\n> ")).Append("\n\n");
                    break;
                case AiccLibBlockKinds.Heading1:
                    sb.Append("## ").Append(Escape(AiccLibText.Collapse(block.Text))).Append("\n\n");
                    break;
                case AiccLibBlockKinds.Heading2:
                    sb.Append("### ").Append(Escape(AiccLibText.Collapse(block.Text))).Append("\n\n");
                    break;
                case AiccLibBlockKinds.Bullet:
                case AiccLibBlockKinds.KeyValue:
                    sb.Append("- ").Append(Escape(block.Text).Replace("\n", "\n  ")).Append('\n');
                    break;
                case AiccLibBlockKinds.PageBreak:
                    sb.Append("\n---\n\n");
                    break;
                default:
                    sb.Append(Escape(block.Text)).Append("\n\n");
                    break;
            }
        }

        return sb.ToString();
    }

    /// <summary>The visible text of a Markdown file this renderer produced: markers removed, escapes undone.</summary>
    public static string Text(string markdown)
    {
        var lines = new List<string>();
        foreach (var raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw;
            if (line == "---") continue;
            if (line.StartsWith("### ", StringComparison.Ordinal)) line = line[4..];
            else if (line.StartsWith("## ", StringComparison.Ordinal)) line = line[3..];
            else if (line.StartsWith("# ", StringComparison.Ordinal)) line = line[2..];
            else if (line.StartsWith("> ", StringComparison.Ordinal)) line = line[2..];
            else if (line.StartsWith("- ", StringComparison.Ordinal)) line = line[2..];
            lines.Add(Unescape(line));
        }

        return string.Join("\n", lines);
    }
}

internal static class AiccLibJsonRenderer
{
    public const string Schema = "oet-aicc-export/1";

    public static string Render(AiccLibVersionContext ctx, AiccLibRenderDoc doc, string fingerprint, DateTimeOffset exportedAt)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            var asset = ctx.Asset;
            var version = ctx.Version;
            writer.WriteStartObject();
            writer.WriteString("schema", Schema);
            writer.WriteString("exportedAt", exportedAt);

            writer.WriteStartObject("asset");
            writer.WriteString("id", asset.Id);
            writer.WriteString("skill", asset.Skill);
            writer.WriteString("profession", asset.Profession);
            writer.WriteString("assetType", asset.AssetType);
            writer.WriteString("topic", asset.Topic);
            writer.WriteString("difficulty", asset.Difficulty);
            writer.WriteString("title", asset.Title);
            writer.WriteBoolean("requiresSecondApproval", asset.RequiresSecondApproval);
            writer.WriteEndObject();

            writer.WriteStartObject("version");
            writer.WriteString("id", version.Id);
            writer.WriteNumber("number", version.VersionNumber);
            writer.WriteString("status", version.Status);
            writer.WriteString("contentHash", version.ContentHash);
            writer.WriteString("sourceBundleId", version.SourceBundleId);
            writer.WriteString("rulebookVersion", version.RulebookVersion);
            writer.WriteString("parentVersionId", version.ParentVersionId);
            writer.WriteString("createdAt", version.CreatedAt);
            writer.WriteEndObject();

            writer.WriteStartArray("approvals");
            foreach (var approval in ctx.Approvals.Where(p => p.Decision != "rejected").OrderBy(p => p.Ordinal).ThenBy(p => p.CreatedAt))
            {
                writer.WriteStartObject();
                writer.WriteNumber("ordinal", approval.Ordinal);
                writer.WriteString("approverName", approval.ApproverName);
                writer.WriteString("decision", approval.Decision);
                writer.WriteString("overrideReason", approval.OverrideReason);
                writer.WriteString("approvedAt", approval.CreatedAt);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            if (ctx.Bundle is { } bundle)
            {
                writer.WriteStartObject("sourceBundle");
                writer.WriteString("id", bundle.Id);
                writer.WriteString("agentId", bundle.AgentId);
                writer.WriteNumber("number", bundle.Number);
                writer.WriteString("label", bundle.Label);
                writer.WriteString("promptVersion", bundle.PromptVersion);
                writer.WriteString("rulebookVersion", bundle.RulebookVersion);
                writer.WriteString("contentHash", bundle.ContentHash);
                writer.WriteEndObject();
            }
            else
            {
                writer.WriteNull("sourceBundle");
            }

            writer.WriteStartObject("fingerprint");
            writer.WriteString("algorithm", "sha256");
            writer.WriteString("canonicalTextSha256", fingerprint);
            writer.WriteEndObject();

            // The approved content is written byte for byte, so a reader can hash it again and compare.
            writer.WritePropertyName("content");
            writer.WriteRawValue(version.ContentJson);

            writer.WriteStartObject("printDocument");
            writer.WriteString("title", doc.Title);
            writer.WriteStartArray("blocks");
            foreach (var block in doc.Blocks)
            {
                writer.WriteStartObject();
                writer.WriteString("kind", block.Kind);
                writer.WriteString("text", block.Text);
                writer.WriteNumber("labelLength", block.LabelLength);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>Re-reads an exported JSON file: the schema, the stable ids and the content hash, the approved content (compared value by value),
    /// and that its print blocks reproduce the approved canonical text and fingerprint.</summary>
    public static AiccFidelityCheck Check(string json, AiccLibVersionContext ctx, AiccLibRenderDoc doc, string fingerprint)
    {
        try
        {
            using var parsed = JsonDocument.Parse(json);
            var root = parsed.RootElement;
            var problems = new List<string>();

            if (!StringAt(root, Schema, "schema")) problems.Add("the schema marker is wrong");
            if (!StringAt(root, ctx.Asset.Id, "asset", "id")) problems.Add("the asset id differs");
            if (!StringAt(root, ctx.Version.Id, "version", "id")) problems.Add("the version id differs");
            if (!StringAt(root, ctx.Version.ContentHash, "version", "contentHash")) problems.Add("the content hash differs");
            if (!TryPath(root, out var number, "version", "number") || !number.TryGetInt32(out var versionNumber) || versionNumber != ctx.Version.VersionNumber)
                problems.Add("the version number differs");
            if (!StringAt(root, fingerprint, "fingerprint", "canonicalTextSha256")) problems.Add("the recorded fingerprint differs");

            if (!TryPath(root, out var content, "content")) problems.Add("the approved content is missing");
            else
            {
                using var approved = JsonDocument.Parse(ctx.Version.ContentJson);
                if (!DeepEquals(approved.RootElement, content)) problems.Add("the content differs from the approved content");
            }

            var rebuilt = new List<AiccLibBlock>();
            if (TryPath(root, out var blocks, "printDocument", "blocks") && blocks.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in blocks.EnumerateArray())
                {
                    var kind = item.TryGetProperty("kind", out var kindElement) ? kindElement.GetString() ?? "" : "";
                    var text = item.TryGetProperty("text", out var textElement) ? textElement.GetString() ?? "" : "";
                    rebuilt.Add(new AiccLibBlock(kind, text));
                }
            }
            else
            {
                problems.Add("the print blocks are missing");
            }

            var rebuiltText = AiccLibCanon.Text(rebuilt);
            var expectedText = AiccLibCanon.Text(doc.Blocks);
            if (!string.Equals(AiccLibText.Squash(rebuiltText), AiccLibText.Squash(expectedText), StringComparison.Ordinal))
                problems.Add("the print blocks do not reproduce the approved text");
            if (!string.Equals(AiccLibCanon.Fingerprint(expectedText), fingerprint, StringComparison.Ordinal))
                problems.Add("the fingerprint does not match the approved text");

            return problems.Count == 0
                ? new AiccFidelityCheck("json", true,
                    $"Asset id, version id, content hash and the full approved content match exactly, and the {rebuilt.Count} print blocks reproduce the approved text (same comparison rules as the other formats).")
                : new AiccFidelityCheck("json", false, "The JSON export does not match the approved version: " + string.Join("; ", problems) + ".");
        }
        catch (JsonException ex)
        {
            return new AiccFidelityCheck("json", false, "The JSON export could not be read back: " + ex.Message);
        }
    }

    private static bool TryPath(JsonElement root, out JsonElement found, params string[] path)
    {
        found = root;
        foreach (var name in path)
        {
            if (found.ValueKind != JsonValueKind.Object || !found.TryGetProperty(name, out var next)) return false;
            found = next;
        }

        return true;
    }

    private static bool StringAt(JsonElement root, string expected, params string[] path)
        => TryPath(root, out var found, path)
           && found.ValueKind == JsonValueKind.String
           && string.Equals(found.GetString(), expected, StringComparison.Ordinal);

    /// <summary>Value-by-value equality of two JSON elements (object property order is ignored; numbers compare by their written form).</summary>
    public static bool DeepEquals(JsonElement left, JsonElement right)
    {
        if (left.ValueKind != right.ValueKind) return false;
        switch (left.ValueKind)
        {
            case JsonValueKind.Object:
                {
                    var leftCount = 0;
                    foreach (var property in left.EnumerateObject())
                    {
                        leftCount++;
                        if (!right.TryGetProperty(property.Name, out var other) || !DeepEquals(property.Value, other)) return false;
                    }

                    var rightCount = 0;
                    foreach (var unused in right.EnumerateObject()) rightCount++;
                    return leftCount == rightCount;
                }
            case JsonValueKind.Array:
                {
                    var leftItems = left.EnumerateArray().ToList();
                    var rightItems = right.EnumerateArray().ToList();
                    if (leftItems.Count != rightItems.Count) return false;
                    for (var index = 0; index < leftItems.Count; index++)
                    {
                        if (!DeepEquals(leftItems[index], rightItems[index])) return false;
                    }

                    return true;
                }
            case JsonValueKind.String:
                return string.Equals(left.GetString(), right.GetString(), StringComparison.Ordinal);
            case JsonValueKind.Number:
                return left.GetRawText() == right.GetRawText();
            default:
                return true;
        }
    }
}

/// <summary>Compares the text read back from a produced file with the approved canonical text.</summary>
internal static class AiccLibFidelity
{
    public static AiccFidelityCheck Compare(string format, string canonicalText, string? extracted)
    {
        if (extracted is null)
            return new AiccFidelityCheck(format, false, $"No readable text could be extracted from the {format} file, so it cannot be proven equal to the approved text.");

        var expected = AiccLibText.Squash(canonicalText);
        var actual = AiccLibText.Squash(extracted);
        if (string.Equals(expected, actual, StringComparison.Ordinal))
            return new AiccFidelityCheck(format, true,
                $"Text, asset id, version id and content hash match the print document built from the approved version ({expected.Length.ToString(CultureInfo.InvariantCulture)} characters compared). "
                + "Ignored: whitespace, line breaks and page layout, soft hyphens, zero-width characters and the bullet glyph. Treated as the same: curly and straight quotes, "
                + "every dash and the minus sign (as a plain hyphen), and ligature characters (as their letters). Everything else, digits and units included, is compared exactly.");

        var at = AiccLibText.FirstDifference(expected, actual);
        return new AiccFidelityCheck(format, false,
            $"The {format} text differs from the approved text at character {at.ToString(CultureInfo.InvariantCulture)}: approved reads \"{AiccLibText.Around(expected, at)}\" but the file reads \"{AiccLibText.Around(actual, at)}\" "
            + $"({expected.Length.ToString(CultureInfo.InvariantCulture)} approved characters, {actual.Length.ToString(CultureInfo.InvariantCulture)} read from the file).");
    }
}
