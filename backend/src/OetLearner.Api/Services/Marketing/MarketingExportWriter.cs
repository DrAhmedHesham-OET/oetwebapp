using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OetLearner.Api.Services.AiReporting;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace OetLearner.Api.Services.Marketing;

/// <summary>What every export says about itself (the data contract of owner brief section 11C).</summary>
public sealed record MarketingExportContext(MarketingFilter Filter, string Level, DateTimeOffset GeneratedAt, int MaxRows)
{
    public const string AttributionModel = "First touch: the campaign tags saved when the account was created, no lookback expiry. Meta and Google Analytics use their own click and view windows and modelled data, so their totals will differ.";
    public const string Exclusions = "Internal tester accounts, provider sandbox payments, and free or zero-amount orders (grants, free access, extensions, credits, 100% coupons) which are never sales.";
    public const string Freshness = "Sign-ups, orders and refunds: read live from the application database when the file was generated. Google Analytics and Meta: not connected, shown as N/A.";
    public const string Currency = "Amounts are in each order's own ISO currency. GBP and EGP are never added together.";

    public string Level_Description => Level == "internal"
        ? "Internal finance and owner level: order-level records, no names, emails or phone numbers."
        : "Agency pack: aggregated figures only. No candidate names, emails, phone numbers, order ids or learning content.";
}

/// <summary>An extra table of an export: a titled block after the data in a CSV file, a further sheet in an Excel file.</summary>
public sealed record ExportSection(string Title, IReadOnlyList<string> Headers, IReadOnlyList<object?[]> Rows);

/// <summary>Builds the CSV, Excel, PDF and ZIP files of the Marketing Analytics reports. No third-party library: Excel is written as plain OOXML.</summary>
public static class MarketingExportWriter
{
    private static readonly UTF8Encoding Utf8 = new(false);

    // ── Shared metadata ─────────────────────────────────────────────────────────

    public static IReadOnlyList<(string Key, string Value)> MetaLines(MarketingTable table, MarketingExportContext c, bool truncated)
    {
        var cairo = TimeZoneInfo.ConvertTimeFromUtc(c.GeneratedAt.UtcDateTime, CairoTime.Zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        var lines = new List<(string, string)>
        {
            ("report_name", $"{table.Info.Number} {table.Info.Title}"),
            ("report_version", MarketingAnalyticsService.ReportVersion),
            ("definition", table.Info.Description),
            ("date_range", $"{c.Filter.From:yyyy-MM-dd} to {c.Filter.To:yyyy-MM-dd} (both days included)"),
            ("date_basis", table.Info.DateBasis),
            ("timezone", CairoTime.Name),
            ("filters", c.Filter.Describe()),
            ("generated_at", $"{cairo} Africa/Cairo ({c.GeneratedAt.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ})"),
            ("freshness", MarketingExportContext.Freshness),
            ("attribution_model", MarketingExportContext.AttributionModel),
            ("exclusions", MarketingExportContext.Exclusions),
            ("currency", MarketingExportContext.Currency),
            ("access_level", c.Level_Description),
            ("row_count", table.Rows.Count.ToString(CultureInfo.InvariantCulture)),
            ("rows_truncated", truncated ? $"yes, cut at {c.MaxRows} rows" : "no"),
            ("status", table.Status.Length == 0 ? "ok" : table.Status),
        };
        foreach (var note in table.Notes) lines.Add(("note", note));
        return lines;
    }

    private static (List<object?[]> Rows, bool Truncated) Capped(MarketingTable table, int max)
        => table.Rows.Count > max ? (table.Rows.Take(max).ToList(), true) : (table.Rows, false);

    // ── CSV ─────────────────────────────────────────────────────────────────────

    /// <summary>A cell that starts with = + - @ tab or CR would run as a formula in Excel; a leading quote makes it text.</summary>
    internal static string CsvText(string value)
    {
        var text = value.Length > 0 && "=+-@\t\r".Contains(value[0]) ? "'" + value : value;
        return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }

    private static string CsvCell(object? value) => value switch
    {
        null => string.Empty,
        string s => CsvText(s),
        decimal m => m.ToString(CultureInfo.InvariantCulture),
        double d => d.ToString(CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => CsvText(value.ToString() ?? string.Empty),
    };

    public static byte[] Csv(MarketingTable table, MarketingExportContext c)
    {
        var (rows, truncated) = Capped(table, c.MaxRows);
        var sb = new StringBuilder();
        foreach (var (key, value) in MetaLines(table, c, truncated)) sb.Append(CsvText(key)).Append(',').Append(CsvText(value)).Append("\r\n");
        sb.Append("\r\n").Append(string.Join(',', table.Headers.Select(CsvText))).Append("\r\n");
        foreach (var row in rows) sb.Append(string.Join(',', row.Select(CsvCell))).Append("\r\n");
        // The BOM keeps Excel from mangling non-ASCII text.
        return Encoding.UTF8.GetPreamble().Concat(Utf8.GetBytes(sb.ToString())).ToArray();
    }

    /// <summary>Any table as CSV (information lines first, then the headers and rows). Used by the Discount Codes reports as well.</summary>
    public static byte[] CsvRows(
        IReadOnlyList<string> headers,
        IEnumerable<object?[]> rows,
        IEnumerable<(string Key, string Value)> info,
        IReadOnlyList<ExportSection>? sections = null)
    {
        var sb = new StringBuilder();
        foreach (var (key, value) in info) sb.Append(CsvText(key)).Append(',').Append(CsvText(value)).Append("\r\n");
        sb.Append("\r\n").Append(string.Join(',', headers.Select(CsvText))).Append("\r\n");
        foreach (var row in rows) sb.Append(string.Join(',', row.Select(CsvCell))).Append("\r\n");
        // Each extra section: a blank line, its title, then its own header row and rows.
        foreach (var section in sections ?? Array.Empty<ExportSection>())
        {
            sb.Append("\r\n").Append(CsvText(section.Title)).Append("\r\n");
            sb.Append(string.Join(',', section.Headers.Select(CsvText))).Append("\r\n");
            foreach (var row in section.Rows) sb.Append(string.Join(',', row.Select(CsvCell))).Append("\r\n");
        }

        return Encoding.UTF8.GetPreamble().Concat(Utf8.GetBytes(sb.ToString())).ToArray();
    }

    // ── Excel (.xlsx) ───────────────────────────────────────────────────────────

    private static string ColumnName(int index)
    {
        var name = string.Empty;
        for (var n = index + 1; n > 0; n = (n - 1) / 26) name = (char)('A' + (n - 1) % 26) + name;
        return name;
    }

    private static string Xml(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (ch < 0x20 && ch != '\t' && ch != '\n' && ch != '\r') continue;
            sb.Append(ch switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", '"' => "&quot;", _ => ch.ToString() });
        }

        return sb.ToString();
    }

    private static string Cell(int col, int row, object? value, bool header)
    {
        var r = ColumnName(col) + row.ToString(CultureInfo.InvariantCulture);
        switch (value)
        {
            case null:
                return string.Empty;
            case int or long:
                return $"<c r=\"{r}\"><v>{Convert.ToString(value, CultureInfo.InvariantCulture)}</v></c>";
            case decimal m:
                return $"<c r=\"{r}\" s=\"2\"><v>{m.ToString(CultureInfo.InvariantCulture)}</v></c>";
            case double d:
                return $"<c r=\"{r}\" s=\"2\"><v>{d.ToString(CultureInfo.InvariantCulture)}</v></c>";
            default:
                var style = header ? " s=\"1\"" : string.Empty;
                var text = Xml(value.ToString() ?? string.Empty);
                return $"<c r=\"{r}\" t=\"inlineStr\"{style}><is><t xml:space=\"preserve\">{text}</t></is></c>";
        }
    }

    private static string Sheet(IReadOnlyList<string> headers, IEnumerable<object?[]> rows, bool freezeHeader)
    {
        var data = rows.ToList();
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
        if (freezeHeader) sb.Append("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
        sb.Append("<cols>");
        for (var i = 0; i < headers.Count; i++)
        {
            var longest = Math.Max(headers[i].Length, data.Take(200).Select(r => i < r.Length ? (r[i]?.ToString()?.Length ?? 0) : 0).DefaultIfEmpty(0).Max());
            var width = Math.Clamp(longest + 2, 10, 60);
            sb.Append($"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{width}\" customWidth=\"1\"/>");
        }

        sb.Append("</cols><sheetData>");
        sb.Append("<row r=\"1\">");
        for (var i = 0; i < headers.Count; i++) sb.Append(Cell(i, 1, headers[i], true));
        sb.Append("</row>");
        for (var r = 0; r < data.Count; r++)
        {
            sb.Append($"<row r=\"{r + 2}\">");
            for (var i = 0; i < data[r].Length; i++) sb.Append(Cell(i, r + 2, data[r][i], false));
            sb.Append("</row>");
        }

        sb.Append("</sheetData></worksheet>");
        return sb.ToString();
    }

    private const string StylesXml =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
        + "<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>"
        + "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>"
        + "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>"
        + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
        + "<cellXfs count=\"3\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>"
        + "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>"
        + "<xf numFmtId=\"4\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/></cellXfs>"
        + "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>";

    public static byte[] Xlsx(MarketingTable table, MarketingExportContext c)
    {
        var (rows, truncated) = Capped(table, c.MaxRows);
        var info = MetaLines(table, c, truncated).Select(l => (object?[])[l.Key, l.Value]);
        return XlsxRows(table.Headers, rows, info);
    }

    /// <summary>Any table as an Excel file with a second "Export info" sheet. Used by the Discount Codes reports as well.</summary>
    public static byte[] XlsxRows(
        IReadOnlyList<string> headers,
        IEnumerable<object?[]> rows,
        IEnumerable<object?[]> info,
        IReadOnlyList<ExportSection>? sections = null)
    {
        var sheet1 = Sheet(headers, rows, true);
        var sheet2 = Sheet(["item", "value"], info, false);
        var extra = sections ?? Array.Empty<ExportSection>();

        const string ns = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var parts = new List<(string Name, string Content)>
        {
            ("[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/><Override PartName=\"/xl/worksheets/sheet2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/></Types>"),
            ("_rels/.rels", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{ns}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>"),
            ("xl/workbook.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"{ns}\"><sheets><sheet name=\"Data\" sheetId=\"1\" r:id=\"rId1\"/><sheet name=\"Export info\" sheetId=\"2\" r:id=\"rId2\"/></sheets></workbook>"),
            ("xl/_rels/workbook.xml.rels", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{ns}/worksheet\" Target=\"worksheets/sheet1.xml\"/><Relationship Id=\"rId2\" Type=\"{ns}/worksheet\" Target=\"worksheets/sheet2.xml\"/><Relationship Id=\"rId3\" Type=\"{ns}/styles\" Target=\"styles.xml\"/></Relationships>"),
            ("xl/styles.xml", StylesXml),
            ("xl/worksheets/sheet1.xml", sheet1),
            ("xl/worksheets/sheet2.xml", sheet2),
        };

        // Each extra section is a further sheet (sheet3.xml ...) with its own relationship, after the styles relationship (rId3).
        for (var i = 0; i < extra.Count; i++)
        {
            var sheetNumber = i + 3;
            var relationshipId = $"rId{i + 4}";
            var sheetName = new string(extra[i].Title.Where(ch => "[]:*?/\\".IndexOf(ch) < 0).ToArray());
            if (sheetName.Length > 31) sheetName = sheetName[..31];

            parts[0] = (parts[0].Name, parts[0].Content.Replace("</Types>", $"<Override PartName=\"/xl/worksheets/sheet{sheetNumber}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>"));
            parts[2] = (parts[2].Name, parts[2].Content.Replace("</sheets>", $"<sheet name=\"{Xml(sheetName)}\" sheetId=\"{sheetNumber}\" r:id=\"{relationshipId}\"/></sheets>"));
            parts[3] = (parts[3].Name, parts[3].Content.Replace("</Relationships>", $"<Relationship Id=\"{relationshipId}\" Type=\"{ns}/worksheet\" Target=\"worksheets/sheet{sheetNumber}.xml\"/></Relationships>"));
            parts.Add(($"xl/worksheets/sheet{sheetNumber}.xml", Sheet(extra[i].Headers, extra[i].Rows, false)));
        }

        return Zip(parts.Select(p => (p.Name, Utf8.GetBytes(p.Content))));
    }

    // ── PDF ─────────────────────────────────────────────────────────────────────

    private static string Display(object? value) => value switch
    {
        null => string.Empty,
        decimal m => m.ToString("0.##", CultureInfo.InvariantCulture),
        double d => d.ToString("0.##", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };

    /// <summary>One readable PDF: each table starts on its own page with its export information above it.</summary>
    public static byte[] Pdf(string title, IReadOnlyList<MarketingTable> tables, MarketingExportContext c)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        const int pdfRowCap = 250;
        return Document.Create(doc =>
        {
            foreach (var table in tables)
            {
                var truncated = table.Rows.Count > pdfRowCap || table.Rows.Count > c.MaxRows;
                var rows = table.Rows.Take(Math.Min(pdfRowCap, c.MaxRows)).ToList();
                var meta = MetaLines(table, c, table.Rows.Count > c.MaxRows).Where(l => l.Key is "date_range" or "date_basis" or "timezone" or "filters" or "generated_at" or "freshness" or "access_level").ToList();
                doc.Page(page =>
                {
                    page.Size(table.Headers.Count > 6 ? PageSizes.A4.Landscape() : PageSizes.A4);
                    page.Margin(24);
                    page.DefaultTextStyle(t => t.FontSize(8));
                    page.Header().Column(col =>
                    {
                        col.Item().Text($"{title} - {table.Info.Number} {table.Info.Title}").FontSize(14).SemiBold().FontColor("#1E3A8A");
                        foreach (var (key, value) in meta) col.Item().Text($"{key}: {value}").FontSize(7).FontColor("#6B7280");
                    });
                    page.Content().PaddingVertical(8).Column(col =>
                    {
                        col.Spacing(4);
                        col.Item().Text(table.Info.Description).FontColor("#374151");
                        if (table.Status.Length > 0) col.Item().Text(table.Status).SemiBold().FontColor("#B45309");
                        foreach (var note in table.Notes) col.Item().Text(note).FontSize(7).FontColor("#6B7280");
                        if (truncated) col.Item().Text($"Showing the first {rows.Count} of {table.Rows.Count} rows. The CSV and Excel files hold every row up to the export limit.").FontSize(7).FontColor("#B45309");
                        col.Item().Table(grid =>
                        {
                            grid.ColumnsDefinition(cols => { for (var i = 0; i < table.Headers.Count; i++) cols.RelativeColumn(); });
                            grid.Header(h => { foreach (var header in table.Headers) h.Cell().Background("#F3F4F6").Padding(3).Text(header).SemiBold(); });
                            foreach (var row in rows)
                                foreach (var cell in row)
                                    grid.Cell().BorderBottom(0.5f).BorderColor("#E5E7EB").Padding(3).Text(Display(cell));
                        });
                    });
                    page.Footer().AlignCenter().Text(x =>
                    {
                        x.Span("Page ").FontSize(7);
                        x.CurrentPageNumber().FontSize(7);
                        x.Span(" of ").FontSize(7);
                        x.TotalPages().FontSize(7);
                    });
                });
            }
        }).GeneratePdf();
    }

    // ── ZIP ─────────────────────────────────────────────────────────────────────

    public static byte[] Zip(IEnumerable<(string Name, byte[] Bytes)> files)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, bytes) in files)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
                using var entryStream = entry.Open();
                entryStream.Write(bytes, 0, bytes.Length);
            }
        }

        return stream.ToArray();
    }

    public static string Slug(string text)
    {
        var sb = new StringBuilder();
        foreach (var ch in text) sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
        return string.Join('_', sb.ToString().Split('_', StringSplitOptions.RemoveEmptyEntries));
    }

    public static string BaseName(MarketingTable table) => $"{table.Info.Number}_{Slug(table.Info.Title)}";

    /// <summary>Every report as CSV and Excel, one readable PDF, the executive summary, the data dictionary and a manifest, in one ZIP.</summary>
    public static byte[] ExportAll(IReadOnlyList<MarketingTable> tables, MarketingExportContext c)
    {
        var files = new List<(string Name, byte[] Bytes)>();
        var entries = new List<object>();
        void Add(string name, byte[] bytes, string report, int? rows)
        {
            files.Add((name, bytes));
            entries.Add(new { name, bytes = bytes.Length, sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), report, rows });
        }

        var overview = tables.Where(t => t.Info.Key == "overview").ToList();
        if (overview.Count > 0) Add("Executive_Summary.pdf", Pdf("Executive summary", overview, c), "overview", overview[0].Rows.Count);
        foreach (var t in tables)
        {
            Add(BaseName(t) + ".csv", Csv(t, c), t.Info.Key, t.Rows.Count);
            Add(BaseName(t) + ".xlsx", Xlsx(t, c), t.Info.Key, t.Rows.Count);
        }

        Add("All_Reports.pdf", Pdf("Marketing Analytics", tables, c), "all", tables.Sum(t => t.Rows.Count));
        Add("Data_Dictionary.pdf", Pdf("Data dictionary", [DictionaryTable(tables)], c), "dictionary", tables.Count);

        var manifest = new
        {
            package = c.Level == "internal" ? "OET Marketing Analytics - internal export" : "OET Marketing Analytics - agency performance pack",
            report_version = MarketingAnalyticsService.ReportVersion,
            access_level = c.Level,
            access_description = c.Level_Description,
            generated_at_utc = c.GeneratedAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            timezone = CairoTime.Name,
            date_range = new { from = c.Filter.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), to = c.Filter.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
            filters = c.Filter.Describe(),
            freshness = MarketingExportContext.Freshness,
            attribution_model = MarketingExportContext.AttributionModel,
            exclusions = MarketingExportContext.Exclusions,
            currency_rule = MarketingExportContext.Currency,
            unavailable = tables.Where(t => t.Status.Length > 0).Select(t => new { report = t.Info.Key, reason = t.Status }),
            files = entries,
        };
        files.Add(("Export_Manifest.json", Utf8.GetBytes(JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }))));
        return Zip(files);
    }

    private static MarketingTable DictionaryTable(IReadOnlyList<MarketingTable> tables)
    {
        var info = new MarketingReportInfo("dictionary", "DD", "Data dictionary", "What each report holds, how it is dated and which columns it has.", "n/a", false);
        var rows = tables.Select(t => (object?[])[$"{t.Info.Number} {t.Info.Title}", t.Info.Description, t.Info.DateBasis, string.Join(", ", t.Headers)]).ToList();
        return new MarketingTable { Info = info, Headers = ["report", "definition", "date_basis", "columns"], Rows = rows };
    }
}
