namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// AI Command Centre knowledge layer tunables (owner specification v2.1, section 10; owner directive 2026-10-23: every backend knob is
/// editable from the admin panel). Behaviour-changing switches ship in their safe position: paid OCR is OFF.
/// </summary>
public static partial class Tunables
{
    private const string AreaAiccKnowledge = "AI Command Centre: Knowledge";

    public static readonly Tunable<int> AiccKbMaxUploadMegabytes = Int(
        "aicc.knowledge.max_upload_mb", AreaAiccKnowledge, "Largest knowledge upload (megabytes)",
        "The biggest PDF, Word or text file the Knowledge centre accepts in one import. A larger file is refused before anything is read.",
        10, 1, 50, "MB");

    public static readonly Tunable<IReadOnlyList<string>> AiccKbAllowedExtensions = Csv(
        "aicc.knowledge.allowed_extensions", AreaAiccKnowledge, "File types the Knowledge centre accepts",
        "File extensions (comma separated, without the dot) that an import may use. Supported: pdf, docx, txt, md. A file whose first bytes do not match its extension is refused whatever it is called.",
        "pdf,docx,txt,md");

    public static readonly Tunable<int> AiccKbMaxTextChars = Int(
        "aicc.knowledge.max_text_chars", AreaAiccKnowledge, "Longest knowledge text (characters)",
        "The most characters one knowledge version may hold, whether imported or typed. A longer text is refused so one document cannot slow every search.",
        400_000, 10_000, 2_000_000, "characters");

    public static readonly Tunable<bool> AiccKbAllowPaidOcr = Bool(
        "aicc.knowledge.allow_paid_ocr", AreaAiccKnowledge, "Allow paid OCR for scanned knowledge PDFs",
        "Off (the shipped default) = a PDF with no text layer is reported as unread and no paid OCR call is made. On = the existing OCR route reads the pages of a scanned PDF (it can cost money, and OCR can misread words, so the text is still imported as a draft for a person to check).",
        false);

    public static readonly Tunable<double> AiccKbOcrEstimatedUsdPerPage = Decimal(
        "aicc.knowledge.ocr_estimated_usd_per_page", AreaAiccKnowledge, "Estimated OCR cost per page (US dollars)",
        "Each paid OCR read of a scanned knowledge PDF is written to the AI Command Centre ledger so the daily spend limit can see it. The ledger cost is this figure times the pages read. It is only an estimate: set it from your OCR provider's price list, and check the provider's own statement for the real charge. 0 = record the call with no cost.",
        0.002, 0, 1, "USD per page");

    public static readonly Tunable<int> AiccKbDocxMaxXmlMegabytes = Int(
        "aicc.knowledge.docx_max_xml_mb", AreaAiccKnowledge, "Largest Word document body (megabytes, uncompressed)",
        "A Word file is a zip archive. If its main text part would expand to more than this, the import is refused (a guard against compressed bombs).",
        20, 1, 200, "MB");

    public static readonly Tunable<int> AiccKbInjectionBase64MinChars = Int(
        "aicc.knowledge.injection_base64_min_chars", AreaAiccKnowledge, "Encoded blob length that is flagged",
        "An unbroken run of letters, digits, plus and slash at least this long (with upper case, lower case and digits mixed) is reported as a possible hidden encoded instruction when text is imported. It is only a signal: the text is never changed or obeyed.",
        120, 40, 2000, "characters");

    public static readonly Tunable<int> AiccKbSearchMaxResults = Int(
        "aicc.knowledge.search_max_results", AreaAiccKnowledge, "Most knowledge rows shown at once",
        "The most sources or rule classifications one search or list returns. Narrow the filters to see the rest.",
        200, 10, 1000, "rows");

    public static readonly Tunable<int> AiccKbRuleImportMaxRows = Int(
        "aicc.knowledge.rule_import_max_rows", AreaAiccKnowledge, "Most rule suggestions created in one import",
        "When suggested classifications are imported from an existing rulebook, at most this many new draft rows are created per click (run it again for the rest). Suggestions are always drafts and never govern anything until a Super Admin activates them.",
        1000, 10, 10000, "rows");
}
