namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Course Materials downloads (owner brief 23 Nov 2026): download links, folder ZIP archives and their clean-up. One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaMaterialsDownloads = "Materials";

    public static readonly Tunable<int> MaterialsDownloadTicketMinutes = Int(
        "materials.download_ticket_minutes", AreaMaterialsDownloads, "Download link lifetime",
        "How long a freshly issued Course Materials download link can be used to START a download or a resume. A transfer already running is not cut off when the link expires; the learner's app simply asks for a new link when it needs to resume.",
        15, 1, 240, "minutes");

    public static readonly Tunable<int> MaterialsInPageMaxMb = Int(
        "materials.in_page_max_mb", AreaMaterialsDownloads, "In-page download limit (web)",
        "Largest single file a web browser downloads inside the page, where the app can show exact bytes, speed and time left. Anything bigger (and every folder ZIP) is handed to the browser's own download manager, which saves straight to disk and can resume. Keep it modest: the in-page route holds the file in the browser's memory.",
        200, 10, 1024, "MB");

    public static readonly Tunable<bool> MaterialsArchiveEnabled = Bool(
        "materials.archive_enabled", AreaMaterialsDownloads, "Folder ZIP downloads",
        "Lets learners download a whole Course Materials folder as one ZIP. The ZIP is built on the server in the background and kept for a short time. Turn off to stop offering folder ZIPs; learners then download the files one by one.",
        true);

    public static readonly Tunable<int> MaterialsArchiveMaxGb = Int(
        "materials.archive_max_gb", AreaMaterialsDownloads, "Largest folder ZIP",
        "A folder whose files add up to more than this is not zipped; the learner is told to open the folder and download its files one by one. Archives above 4 GB are written as ZIP64.",
        8, 1, 100, "GB");

    public static readonly Tunable<int> MaterialsArchiveRetentionHours = Int(
        "materials.archive_retention_hours", AreaMaterialsDownloads, "Folder ZIP retention",
        "How long a finished folder ZIP is kept on the server before it is deleted. After that the learner just asks again and a new one is prepared.",
        6, 1, 168, "hours");

    public static readonly Tunable<int> MaterialsArchiveMaxParallel = Int(
        "materials.archive_max_parallel", AreaMaterialsDownloads, "Folder ZIPs prepared at once",
        "How many folder ZIPs the server builds at the same time. Others wait in the queue and the learner sees 'Waiting in line'. Raise only if the server has spare disk speed.",
        2, 1, 8, "ZIPs");

    public static readonly Tunable<int> MaterialsArchiveMaxPerUser = Int(
        "materials.archive_max_per_user", AreaMaterialsDownloads, "Folder ZIPs per learner at once",
        "How many folder ZIPs one learner can have waiting or being prepared at the same time. Stops one account from filling the storage disk with ZIPs of every folder.",
        2, 1, 10, "ZIPs");

    public static readonly Tunable<int> MaterialsArchiveMinFreeGb = Int(
        "materials.archive_min_free_gb", AreaMaterialsDownloads, "Disk space kept free",
        "A folder ZIP is refused when building it would leave less than this much free space on the storage disk, so a large ZIP can never fill the server. Not enforced on S3-compatible storage.",
        5, 0, 500, "GB");

    public static readonly Tunable<IReadOnlyList<string>> MaterialsExpectedFileCounts = Csv(
        "materials.expected_file_counts", AreaMaterialsDownloads, "Expected file count per folder",
        "How many published files each Course Materials folder should hold, so a folder that was never fully uploaded shows up in Materials > Download audit instead of staying unnoticed. One entry per folder, separated by commas, written as the folder's path and the number: Listening / Benchmark Exams / Audio=20. The path is the one the audit shows (folder names from the top, separated by ' / '); a folder name with a comma in it cannot be listed. Only the files directly inside that folder are counted, and only Published ones. The audit reports a folder that holds fewer files than listed (short), more (over), cannot be found (renamed or deleted: fix the entry), or an entry it cannot read. Nothing is blocked or changed; the check runs when an admin runs the audit, and Admin Home shows a warning (to admins who can read content) while any listed folder is short, over, not found or unreadable. Default: the 20 Benchmark Listening audios and the 20 Benchmark transcripts.",
        "Listening / Benchmark Exams / Audio=20,Listening / Benchmark Exams / Benchmark Transcript=20");
}
