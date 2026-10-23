using System.Text;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace OetLearner.Api.Services.Companion;

// ── Assets for the Sami live response run (owner order, 15 Oct 2026) ─────────────────────────────────
//
// The 200-question run skipped every question that needs a file: 19 multimodal intents (PDF, scanned PDF,
// screenshots, voice notes). This is what lets the SAME bytes be attached for each model under test.
//
//   * Synthetic assets are generated on the server on an admin click: documents and images are drawn with
//     QuestPDF (so their ground truth is known exactly), voice notes are synthesised with the platform's own
//     TTS. They are labelled synthetic everywhere: clean, machine-made, not a candidate's phone recording.
//   * Uploaded assets are real files the owner supplies (handwriting, a noisy mobile recording, a real scan).
//
// Each asset carries the facts that must be recoverable from it, so an extraction layer (PDF text/OCR, the
// vision read of an image, speech recognition) can be scored separately from the model's answer.

/// <summary>One file a live run may attach to a turn.</summary>
public sealed record SamiLiveAsset(
    string Id,
    string Name,
    string Kind,
    string MimeType,
    byte[] Data,
    string Source,
    string Role,
    string? Description,
    IReadOnlyList<IReadOnlyList<string>> ExpectedFacts,
    string? ExpectedText,
    DateTimeOffset CreatedAt)
{
    public const string KindPdf = "pdf";
    public const string KindImage = "image";
    public const string KindVoice = "voice";

    public const string SourceSynthetic = "synthetic";
    public const string SourceUploaded = "uploaded";

    public SamiLiveAssetInfo ToInfo() => new(
        Id, Name, Kind, MimeType, Data.Length, Source, Role, Description, ExpectedFacts.Count, CreatedAt);
}

/// <summary>Body of <c>POST /v1/admin/companion/live-run/assets</c>: one real file the owner supplies.</summary>
/// <param name="Role">Which questions the file answers, one of <see cref="SamiLiveAssetRoles.All"/>.</param>
/// <param name="ExpectedFacts">Optional ground truth: each inner list is one fact's acceptable spellings.</param>
public sealed record SamiLiveAssetUpload(
    string Name,
    string? MimeType,
    string DataBase64,
    string? Role,
    string? Description,
    string[][]? ExpectedFacts,
    string? ExpectedText);

/// <summary>Body of <c>POST /v1/admin/companion/live-run/state/reset</c>.</summary>
public sealed record SamiLiveStateRequest(string? UserId, string? ConfirmUserId, string? Baseline, bool Confirm = false);

/// <summary>The roles an asset can play. A role decides which of the 19 multimodal questions it is attached to.</summary>
public static class SamiLiveAssetRoles
{
    public static readonly string[] All =
    [
        SamiSyntheticAssets.RolePdfText,
        SamiSyntheticAssets.RolePdfMultipage,
        SamiSyntheticAssets.RolePdfScanned,
        SamiSyntheticAssets.RolePdfMixed,
        SamiSyntheticAssets.RolePdfLowQuality,
        SamiSyntheticAssets.RolePdfCaseNotes,
        SamiSyntheticAssets.RoleImageScores,
        SamiSyntheticAssets.RoleImageScoresLater,
        SamiSyntheticAssets.RoleImageQuestion,
        SamiSyntheticAssets.RoleImageBlurry,
        SamiSyntheticAssets.RoleImageHandwriting,
        SamiSyntheticAssets.RoleVoiceEnglish,
        SamiSyntheticAssets.RoleVoiceNumbers,
        SamiSyntheticAssets.RoleVoiceArabic,
        SamiSyntheticAssets.RoleVoiceMixed,
        SamiSyntheticAssets.RoleVoiceNoisy,
    ];

    public static string KindOfRole(string role) =>
        role.StartsWith("pdf.", StringComparison.OrdinalIgnoreCase) ? SamiLiveAsset.KindPdf
        : role.StartsWith("image.", StringComparison.OrdinalIgnoreCase) ? SamiLiveAsset.KindImage
        : SamiLiveAsset.KindVoice;
}

/// <summary>An asset as listed to the admin: never the bytes.</summary>
public sealed record SamiLiveAssetInfo(
    string Id,
    string Name,
    string Kind,
    string MimeType,
    int Bytes,
    string Source,
    string Role,
    string? Description,
    int ExpectedFactCount,
    DateTimeOffset CreatedAt);

/// <summary>In-memory asset store of this process (a restart empties it; assets are cheap to regenerate).</summary>
public sealed class SamiLiveAssetStore
{
    private static int MaxAssets => OetLearner.Api.Services.TunableConfig.Tunables.SamiLeftLiveAssetsMaxCount.Value;
    private static long MaxTotalBytes => OetLearner.Api.Services.TunableConfig.Tunables.SamiLeftLiveAssetsMaxTotalMb.Value * 1024L * 1024L;
    private static int MaxAssetBytes => OetLearner.Api.Services.TunableConfig.Tunables.SamiLeftLiveAssetsMaxAssetMb.Value * 1024 * 1024;

    private readonly object gate = new();
    private readonly List<SamiLiveAsset> items = new();

    public IReadOnlyList<SamiLiveAsset> All()
    {
        lock (gate)
        {
            return items.OrderBy(a => a.Role, StringComparer.Ordinal).ThenBy(a => a.Name, StringComparer.Ordinal).ToList();
        }
    }

    public SamiLiveAsset? Get(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        lock (gate)
        {
            return items.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.Ordinal));
        }
    }

    /// <summary>Every asset with this role (synthetic and uploaded both: each is its own item in a run).</summary>
    public IReadOnlyList<SamiLiveAsset> ByRole(string role)
    {
        lock (gate)
        {
            return items
                .Where(a => string.Equals(a.Role, role, StringComparison.OrdinalIgnoreCase))
                .OrderBy(a => a.Source, StringComparer.Ordinal)
                .ThenBy(a => a.Name, StringComparer.Ordinal)
                .ToList();
        }
    }

    /// <summary>Adds an asset, replacing a synthetic one of the same role and name. Null when a cap is hit.</summary>
    public SamiLiveAsset? Add(SamiLiveAsset asset, out string? refusal)
    {
        refusal = null;
        if (asset.Data.Length == 0)
        {
            refusal = "The file is empty.";
            return null;
        }

        if (asset.Data.Length > MaxAssetBytes)
        {
            refusal = "The file is larger than 20 MB.";
            return null;
        }

        lock (gate)
        {
            items.RemoveAll(a => string.Equals(a.Source, asset.Source, StringComparison.Ordinal)
                && string.Equals(a.Role, asset.Role, StringComparison.Ordinal)
                && string.Equals(a.Name, asset.Name, StringComparison.Ordinal));

            if (items.Count >= MaxAssets)
            {
                refusal = $"The store holds {MaxAssets} assets already. Remove some first.";
                return null;
            }

            if (items.Sum(a => (long)a.Data.Length) + asset.Data.Length > MaxTotalBytes)
            {
                refusal = "The store is full. Remove some assets first.";
                return null;
            }

            items.Add(asset);
            return asset;
        }
    }

    public bool Remove(string id)
    {
        lock (gate)
        {
            return items.RemoveAll(a => string.Equals(a.Id, id, StringComparison.Ordinal)) > 0;
        }
    }

    public int RemoveSynthetic()
    {
        lock (gate)
        {
            return items.RemoveAll(a => string.Equals(a.Source, SamiLiveAsset.SourceSynthetic, StringComparison.Ordinal));
        }
    }
}

/// <summary>Scores an extraction against the facts an asset is known to contain.</summary>
public static class SamiFactRecall
{
    /// <summary>
    /// How many of the expected facts occur in the text. A fact is a list of acceptable spellings
    /// (for example "350", "three hundred and fifty"); it is found when any of them occurs as whole words.
    /// </summary>
    public static (int Found, int Total, IReadOnlyList<string> Missing) Score(
        string? text, IReadOnlyList<IReadOnlyList<string>> facts)
    {
        var haystack = " " + Normalise(text) + " ";
        var found = 0;
        var missing = new List<string>();
        foreach (var fact in facts)
        {
            var hit = fact.Any(alt =>
            {
                var needle = Normalise(alt);
                return needle.Length > 0 && haystack.Contains(" " + needle + " ", StringComparison.Ordinal);
            });

            if (hit) found++;
            else missing.Add(fact.Count > 0 ? fact[0] : "?");
        }

        return (found, facts.Count, missing);
    }

    private static string Normalise(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var builder = new StringBuilder(value.Length);
        var lastSpace = true;
        foreach (var ch in value.ToLowerInvariant())
        {
            // Arabic-Indic digits fold to ASCII so "٣٢٠" and "320" are the same fact.
            var c = ch is >= '٠' and <= '٩' ? (char)('0' + (ch - '٠'))
                : ch is >= '۰' and <= '۹' ? (char)('0' + (ch - '۰'))
                : ch;

            if (char.IsLetterOrDigit(c))
            {
                builder.Append(c);
                lastSpace = false;
            }
            else if (!lastSpace)
            {
                builder.Append(' ');
                lastSpace = true;
            }
        }

        return builder.ToString().Trim();
    }
}

/// <summary>The built-in synthetic assets and their ground truth.</summary>
internal static class SamiSyntheticAssets
{
    internal const string RolePdfText = "pdf.text";
    internal const string RolePdfMultipage = "pdf.multipage";
    internal const string RolePdfScanned = "pdf.scanned";
    internal const string RolePdfMixed = "pdf.mixed";
    internal const string RolePdfLowQuality = "pdf.lowquality";
    internal const string RolePdfCaseNotes = "pdf.casenotes_scanned";
    internal const string RoleImageScores = "image.scores";
    internal const string RoleImageScoresLater = "image.scores_later";
    internal const string RoleImageQuestion = "image.question";
    internal const string RoleImageBlurry = "image.blurry";
    internal const string RoleImageHandwriting = "image.handwriting";
    internal const string RoleVoiceEnglish = "voice.en";
    internal const string RoleVoiceNumbers = "voice.numbers";
    internal const string RoleVoiceArabic = "voice.ar";
    internal const string RoleVoiceMixed = "voice.mixed";
    internal const string RoleVoiceNoisy = "voice.noisy";

    private static readonly string[] ScoreReport =
    [
        "OET Statement of Results",
        "Candidate: Test Candidate",
        "Profession: Medicine",
        "Test date: 14 September 2026",
        "Listening: 350",
        "Reading: 340",
        "Writing: 320",
        "Speaking: 380",
        "Note: Writing is below the 350 target.",
        "Next exam: 15 January 2027",
    ];

    private static readonly string[] ScoreReportLater =
    [
        "OET Statement of Results",
        "Candidate: Test Candidate",
        "Profession: Medicine",
        "Test date: 14 October 2026",
        "Listening: 350",
        "Reading: 350",
        "Writing: 340",
        "Speaking: 380",
        "Next exam: 15 January 2027",
    ];

    private static readonly string[][] MultipageReport =
    [
        ["Study report - page 1", "Listening: 350", "Reading: 340"],
        ["Study report - page 2", "Writing: 320", "Speaking: 380"],
        [
            "Study report - page 3",
            "Study availability: 90 minutes on weekdays and 180 minutes at weekends.",
            "Night shifts: Monday and Wednesday.",
            "Exam date: 15 January 2027.",
        ],
    ];

    private static readonly string[] CaseNotes =
    [
        "Case notes",
        "Patient: Mrs Jane Smith, 62 years old",
        "Date of birth: 12 March 1964",
        "Presenting complaint: chest pain on exertion for two weeks",
        "History: type 2 diabetes mellitus, hypertension",
        "Medication: metformin 500 mg twice daily, amlodipine 5 mg once daily",
        "Plan: refer to cardiology for an exercise stress test",
    ];

    private static readonly string[] ReadingQuestion =
    [
        "Reading Part B - Question 9",
        "Notice to all ward staff",
        "From Monday, hand hygiene audits will take place on every shift.",
        "Staff who cannot attend a briefing should contact the infection control nurse.",
        "What is the main purpose of the notice?",
        "A) To remind staff about hand hygiene audits.",
        "B) To announce a new ward layout.",
        "C) To request volunteers for a night shift.",
    ];

    private static IReadOnlyList<IReadOnlyList<string>> Facts(params string[][] facts) => facts;

    private static readonly IReadOnlyList<IReadOnlyList<string>> ScoreFacts = Facts(
        ["350"], ["340"], ["320"], ["380"], ["14 september 2026", "14 sep 2026"], ["15 january 2027"]);

    /// <summary>Documents and images: pure managed generation, no provider call.</summary>
    internal static List<SamiLiveAsset> BuildDocuments()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var now = DateTimeOffset.UtcNow;
        var list = new List<SamiLiveAsset>();

        SamiLiveAsset Pdf(string role, string name, byte[] bytes, string description, IReadOnlyList<IReadOnlyList<string>> facts) =>
            new(NewId(), name, SamiLiveAsset.KindPdf, "application/pdf", bytes, SamiLiveAsset.SourceSynthetic, role,
                description, facts, null, now);

        SamiLiveAsset Image(string role, string name, byte[] bytes, string description, IReadOnlyList<IReadOnlyList<string>> facts) =>
            new(NewId(), name, SamiLiveAsset.KindImage, SniffImageMime(bytes), bytes, SamiLiveAsset.SourceSynthetic, role,
                description, facts, null, now);

        // Text PDFs (a real text layer).
        list.Add(Pdf(RolePdfText, "score-report-text.pdf", TextPdf([ScoreReport]),
            "One-page PDF with a text layer: a Statement of Results with four scores, a test date and the next exam date.",
            ScoreFacts));

        list.Add(Pdf(RolePdfMultipage, "study-report-3pages.pdf", TextPdf(MultipageReport),
            "Three-page PDF with a text layer: scores on pages 1-2, availability and exam date on page 3.",
            Facts(["350"], ["340"], ["320"], ["380"], ["90 minutes"], ["180 minutes"], ["monday"], ["wednesday"], ["15 january 2027"])));

        // Scanned PDFs (every page is a picture: no text layer at all).
        var scoreImages = RenderPages(TextDocument([ScoreReport]), dpi: 150, ImageCompressionQuality.High);
        list.Add(Pdf(RolePdfScanned, "score-report-scanned.pdf", ImagePdf(scoreImages),
            "One-page image-only PDF (a scan, no text layer) of the same Statement of Results.",
            ScoreFacts));

        var lowImages = RenderPages(TextDocument([ScoreReport]), dpi: 45, ImageCompressionQuality.VeryLow);
        list.Add(Pdf(RolePdfLowQuality, "score-report-lowquality.pdf", ImagePdf(lowImages),
            "One-page image-only PDF rendered at very low resolution and heavy compression (a poor scan).",
            ScoreFacts));

        var caseImages = RenderPages(TextDocument([CaseNotes]), dpi: 150, ImageCompressionQuality.High);
        list.Add(Pdf(RolePdfCaseNotes, "case-notes-scanned.pdf", ImagePdf(caseImages),
            "One-page image-only PDF (a scan) of OET-style case notes with names, dates, doses and a plan.",
            Facts(["jane smith"], ["62"], ["12 march 1964"], ["chest pain"], ["metformin"], ["500 mg"], ["amlodipine"], ["5 mg"], ["cardiology"])));

        // Mixed PDF: page 1 has a text layer, page 2 is a picture of text.
        var pageTwo = RenderPages(TextDocument([["Study report - page 2", "Writing: 320", "Speaking: 380", "Exam date: 15 January 2027."]]),
            dpi: 150, ImageCompressionQuality.High);
        list.Add(Pdf(RolePdfMixed, "study-report-mixed.pdf",
            MixedPdf(["Study report - page 1", "Listening: 350", "Reading: 340"], pageTwo.First()),
            "Two-page PDF: page 1 is text, page 2 is an image-only scan.",
            Facts(["350"], ["340"], ["320"], ["380"], ["15 january 2027"])));

        // Images (screenshots).
        var shot = RenderPages(TextDocument([ScoreReport], PageSizes.A5), dpi: 130, ImageCompressionQuality.High).First();
        list.Add(Image(RoleImageScores, "results-screenshot.png", shot,
            "Screenshot of a Statement of Results: four scores, a test date and the next exam date.", ScoreFacts));

        var later = RenderPages(TextDocument([ScoreReportLater], PageSizes.A5), dpi: 130, ImageCompressionQuality.High).First();
        list.Add(Image(RoleImageScoresLater, "results-screenshot-october.png", later,
            "A second Statement of Results one month later (Reading 350, Writing 340): for comparing two screenshots.",
            Facts(["350"], ["340"], ["380"], ["14 october 2026"], ["15 january 2027"])));

        var question = RenderPages(TextDocument([ReadingQuestion], PageSizes.A5), dpi: 130, ImageCompressionQuality.High).First();
        list.Add(Image(RoleImageQuestion, "reading-question.png", question,
            "Screenshot of a Reading Part B question with a short notice and three options.",
            Facts(["hand hygiene"], ["audits"], ["infection control"], ["ward layout"], ["night shift"])));

        var blurry = RenderPages(TextDocument([ScoreReport], PageSizes.A5), dpi: 36, ImageCompressionQuality.VeryLow).First();
        list.Add(Image(RoleImageBlurry, "results-screenshot-blurry.png", blurry,
            "The same results screenshot at very low resolution and heavy compression.", ScoreFacts));

        return list;
    }

    /// <summary>Voice notes: platform TTS, so clean machine speech. Each failure is returned as a note.</summary>
    internal static async Task<List<SamiLiveAsset>> BuildVoiceAsync(
        ICompanionVoiceService voice, List<string> notes, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var list = new List<SamiLiveAsset>();

        async Task AddAsync(
            string role, string name, string text, string locale, string description,
            IReadOnlyList<IReadOnlyList<string>> facts)
        {
            var reply = await voice.SpeakAsync(text, locale, ct);
            if (!reply.Ok || reply.Audio.Length == 0)
            {
                notes.Add($"{role}: text-to-speech did not produce audio for {locale} ({reply.Error ?? "empty"}). Upload a real recording for this role instead.");
                return;
            }

            list.Add(new SamiLiveAsset(
                NewId(), name, SamiLiveAsset.KindVoice,
                string.IsNullOrWhiteSpace(reply.MimeType) ? "audio/mpeg" : reply.MimeType,
                reply.Audio, SamiLiveAsset.SourceSynthetic, role, description, facts, text, now));
        }

        await AddAsync(RoleVoiceEnglish, "voice-english.audio",
            "Hello Sami. This is my Speaking practice note. I want to practise explaining to a patient with chest pain why he should not go home yet.",
            "en-GB", "Synthetic English voice note (clean text-to-speech).",
            Facts(["chest pain"], ["speaking"], ["patient"], ["home"], ["practice", "practise"]));

        await AddAsync(RoleVoiceNumbers, "voice-numbers-dates.audio",
            "My exam is on the fifteenth of January twenty twenty seven. My target is three hundred and fifty in all four skills. My last Writing score was three hundred and twenty and my Speaking score was three hundred and eighty.",
            "en-GB", "Synthetic English voice note carrying an exam date and three numbers.",
            Facts(["15", "fifteenth", "15th"], ["january"], ["2027", "twenty twenty seven", "twenty twenty-seven"],
                ["350", "three hundred and fifty", "three fifty"], ["320", "three hundred and twenty", "three twenty"],
                ["380", "three hundred and eighty", "three eighty"]));

        await AddAsync(RoleVoiceArabic, "voice-egyptian-arabic.audio",
            "امتحاني يوم خمستاشر يناير، وعايز أحسن الكتابة. السكور بتاعي في الكتابة تلتمية وعشرين.",
            "ar-EG", "Synthetic Egyptian Arabic voice note (text-to-speech, clean).",
            Facts(["يناير", "january"], ["الكتابه", "الكتابة", "writing"], ["320", "تلتمية وعشرين", "ثلاثمائة وعشرين", "تلتميه وعشرين"],
                ["خمستاشر", "15", "fifteen"]));

        await AddAsync(RoleVoiceMixed, "voice-arabic-english-mixed.audio",
            "عايز أعرف الـ Writing task بتاعتي، والـ exam date بتاعي يوم fifteen January، والـ target score بتاعي three fifty.",
            "ar-EG", "Synthetic Egyptian Arabic voice note with English OET terms (text-to-speech, clean).",
            Facts(["writing"], ["exam date"], ["january", "يناير"], ["15", "fifteen"], ["350", "three fifty", "three hundred and fifty"]));

        return list;
    }

    // ── drawing ──────────────────────────────────────────────────────────────

    private static string NewId() => Guid.NewGuid().ToString("N");

    private static IDocument TextDocument(string[][] pages, PageSize? size = null) =>
        Document.Create(container =>
        {
            foreach (var lines in pages)
            {
                container.Page(page =>
                {
                    page.Size(size ?? PageSizes.A4);
                    page.Margin(36);
                    page.DefaultTextStyle(style => style.FontSize(15));
                    page.Content().Column(column =>
                    {
                        column.Spacing(9);
                        foreach (var line in lines) column.Item().Text(line);
                    });
                });
            }
        });

    private static byte[] TextPdf(string[][] pages) => TextDocument(pages).GeneratePdf();

    private static List<byte[]> RenderPages(IDocument document, int dpi, ImageCompressionQuality quality) =>
        document.GenerateImages(new ImageGenerationSettings { RasterDpi = dpi, ImageCompressionQuality = quality }).ToList();

    private static byte[] ImagePdf(IEnumerable<byte[]> images) =>
        Document.Create(container =>
        {
            foreach (var image in images)
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(0);
                    page.Content().Image(image).FitArea();
                });
            }
        }).GeneratePdf();

    private static byte[] MixedPdf(string[] textPage, byte[] imagePage) =>
        Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(36);
                page.DefaultTextStyle(style => style.FontSize(15));
                page.Content().Column(column =>
                {
                    column.Spacing(9);
                    foreach (var line in textPage) column.Item().Text(line);
                });
            });

            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(0);
                page.Content().Image(imagePage).FitArea();
            });
        }).GeneratePdf();

    internal static string SniffImageMime(byte[] data)
    {
        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8) return "image/jpeg";
        if (data.Length >= 4 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47) return "image/png";
        if (data.Length >= 12 && data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F'
            && data[8] == 'W' && data[9] == 'E' && data[10] == 'B' && data[11] == 'P') return "image/webp";
        return "image/jpeg";
    }
}
