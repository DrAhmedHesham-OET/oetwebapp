namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Content and PDF tunables (backlog CP-01..CP-07). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaContent = "Content";

    // ---- CP-01 text-extraction worker (live) ----
    public static readonly Tunable<int> ContentExtractCycleMinutes = Int(
        "content.extract_cycle_minutes", AreaContent, "Text extraction cycle",
        "How often the worker looks for PDFs whose text has not been extracted.",
        10, 1, 1440, "minutes");

    public static readonly Tunable<int> ContentExtractBatchSize = Int(
        "content.extract_batch_size", AreaContent, "Papers per extraction cycle",
        "Papers examined in one extraction cycle.",
        20, 1, 500, "papers");

    public static readonly Tunable<int> ContentExtractMaxAttempts = Int(
        "content.extract_max_attempts", AreaContent, "Automatic extraction attempts per PDF",
        "After this many failed automatic attempts a PDF is left alone until an admin forces an extraction.",
        5, 1, 20, "attempts");

    public static readonly Tunable<int> ContentExtractRetryFirstMinutes = Int(
        "content.extract_retry_first_minutes", AreaContent, "Extraction back-off after the first failure",
        "Wait before the second attempt.",
        15, 1, 10080, "minutes");

    public static readonly Tunable<int> ContentExtractRetrySecondMinutes = Int(
        "content.extract_retry_second_minutes", AreaContent, "Extraction back-off after the second failure",
        "Wait before the third attempt.",
        60, 1, 10080, "minutes");

    public static readonly Tunable<int> ContentExtractRetryThirdMinutes = Int(
        "content.extract_retry_third_minutes", AreaContent, "Extraction back-off after the third failure",
        "Wait before the fourth attempt.",
        360, 1, 10080, "minutes");

    public static readonly Tunable<int> ContentExtractRetryLaterMinutes = Int(
        "content.extract_retry_later_minutes", AreaContent, "Extraction back-off after later failures",
        "Wait before the fifth and every later attempt.",
        1440, 1, 10080, "minutes");

    // ---- CP-02 PDF / OCR thresholds ----
    public static readonly Tunable<int> ContentPdfMinPageChars = Int(
        "content.pdf_min_page_chars", AreaContent, "Letters a page needs to count as text",
        "A PDF page with fewer letters than this has no usable text layer and is read by OCR instead.",
        20, 1, 500, "characters");

    public static readonly Tunable<int> ContentAzurePollMaxAttempts = Int(
        "content.azure_poll_max_attempts", AreaContent, "Azure OCR: result polls",
        "How many times the Azure Document Intelligence result is polled before giving up (with the interval, about a minute by default).",
        30, 1, 300, "polls");

    public static readonly Tunable<int> ContentAzurePollIntervalSeconds = Int(
        "content.azure_poll_interval_seconds", AreaContent, "Azure OCR: poll interval",
        "Pause between Azure Document Intelligence result polls.",
        2, 1, 30, "seconds");

    public static readonly Tunable<int> ContentLocalOcrMaxPages = Int(
        "content.local_ocr_max_pages", AreaContent, "Local OCR: pages per PDF",
        "Most pages the local last-resort OCR reads from one scanned PDF.",
        20, 1, 200, "pages");

    // ---- CP-04 upload caps outside the ContentUpload options ----
    public static readonly Tunable<int> ContentBulkTextEntryMaxMb = Int(
        "content.bulk_text_entry_max_mb", AreaContent, "Bulk import: largest text file",
        "Largest .txt entry accepted in a bulk-import ZIP.",
        2, 1, 100, "MB");

    public static readonly Tunable<int> ContentImportMaxEntryMb = Int(
        "content.import_max_entry_mb", AreaContent, "Folder import: largest file",
        "Largest single file accepted in a real-content folder ZIP.",
        200, 1, 2048, "MB");

    public static readonly Tunable<int> ContentImportMaxTextEntryMb = Int(
        "content.import_max_text_entry_mb", AreaContent, "Folder import: largest text file",
        "Largest .txt file accepted in a real-content folder ZIP.",
        2, 1, 100, "MB");

    public static readonly Tunable<int> ContentImportMaxUncompressedMb = Int(
        "content.import_max_uncompressed_mb", AreaContent, "Folder import: largest total after unzipping",
        "Largest total uncompressed size of a real-content folder ZIP (guards against zip bombs).",
        2048, 64, 20480, "MB");

    public static readonly Tunable<int> ContentVideoCaptionMaxMb = Int(
        "content.video_caption_max_mb", AreaContent, "Video caption file size limit",
        "Largest caption (VTT) file accepted for a Video Library item.",
        2, 1, 50, "MB");

    public static readonly Tunable<int> ContentVideoThumbnailMaxMb = Int(
        "content.video_thumbnail_max_mb", AreaContent, "Video thumbnail file size limit",
        "Largest thumbnail image accepted for a Video Library item.",
        5, 1, 50, "MB");

    // ---- CP-06 content staleness ----
    public static readonly Tunable<int> ContentStalenessDays = Int(
        "content.staleness_days", AreaContent, "Content is stale after",
        "Published content not edited or used for this long is flagged stale.",
        180, 1, 3650, "days");

    public static readonly Tunable<int> ContentMajorRevisionDays = Int(
        "content.major_revision_days", AreaContent, "Content needs archive review after",
        "Content not edited for this long is recommended for archiving.",
        365, 1, 7300, "days");

    public static readonly Tunable<int> ContentLowUsageCount = Int(
        "content.low_usage_count", AreaContent, "Low usage threshold",
        "Content used fewer than this many times in the last 90 days is flagged as low usage.",
        5, 0, 10000, "uses");

    // ---- CP-07 bulk / search caps ----
    public static readonly Tunable<int> ContentBulkIdLimit = Int(
        "content.bulk_id_limit", AreaContent, "Bulk action: papers per call",
        "Most papers accepted by one bulk action (publish, archive, delete ...). Keeps one transaction bounded.",
        2000, 1, 20000, "papers");

    public static readonly Tunable<int> ContentBulkErrorCap = Int(
        "content.bulk_error_cap", AreaContent, "Bulk action: errors listed",
        "Errors listed in a bulk-action response and audit entry before the rest are summarised.",
        20, 1, 500, "errors");

    public static readonly Tunable<int> ContentPaperListMaxPageSize = Int(
        "content.paper_list_max_page_size", AreaContent, "Admin paper list: largest page",
        "Largest page size the admin paper list returns.",
        200, 10, 2000, "papers");

    public static readonly Tunable<int> ContentSearchMaxPageSize = Int(
        "content.search_max_page_size", AreaContent, "Content search: largest page",
        "Largest page size the learner content search returns.",
        100, 10, 1000, "items");

    public static readonly Tunable<int> ContentSearchMaxRecommendations = Int(
        "content.search_max_recommendations", AreaContent, "Content recommendations: most items",
        "Most items one recommendation request returns.",
        100, 1, 1000, "items");

    public static readonly Tunable<int> ContentSearchFacetsCacheSeconds = Int(
        "content.search_facets_cache_seconds", AreaContent, "Content search facet cache",
        "How long the content search facet counts are cached.",
        60, 1, 3600, "seconds");

    public static readonly Tunable<string> VideoNursingG9FolderMarker = Text(
        "content.video_nursing_g9_folder_marker", AreaContent, "Nursing G9 video folder name",
        "A video folder (category) whose title contains this text belongs to the Nursing G9 batch: G9 learners see it even while it is empty, and a video filed in it can only be published with the Nursing G9 access scope. Default: Nursing G9.",
        "Nursing G9");
}
