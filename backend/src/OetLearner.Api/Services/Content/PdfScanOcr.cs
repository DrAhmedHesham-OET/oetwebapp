using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Content;

/// <summary>
/// Local last-resort OCR for scanned PDF pages: the page's embedded image goes through Tesseract.
/// Used only when the OCR provider (Mistral) has failed, so a rate-limited or unreachable provider no
/// longer turns every scan into "unavailable". English trained data only (the image installs
/// <c>tesseract-ocr-eng</c>), so an Arabic scan still reads poorly; the provider stays the first choice.
/// Fail-soft: any problem returns null and the caller keeps its honest "unavailable" status.
/// </summary>
internal static class PdfScanOcr
{
    private static int MaxPages => Tunables.ContentLocalOcrMaxPages.Value;

    private static readonly string[] TessdataCandidates =
    [
        "/usr/share/tesseract-ocr/5/tessdata",
        "/usr/share/tesseract-ocr/4.00/tessdata",
        "/usr/share/tessdata",
    ];

    /// <summary>One text per document page (empty when not read), or null when nothing could be read.</summary>
    /// <param name="pageIndexes">0-based pages to read; empty means every page.</param>
    internal static IReadOnlyList<string>? Read(
        byte[] pdf, IReadOnlyCollection<int> pageIndexes, ILogger logger, CancellationToken ct)
    {
        var tessdata = Environment.GetEnvironmentVariable("TESSDATA_PREFIX");
        if (string.IsNullOrWhiteSpace(tessdata) || !Directory.Exists(tessdata))
        {
            tessdata = TessdataCandidates.FirstOrDefault(Directory.Exists);
        }

        if (tessdata is null)
        {
            logger.LogWarning("Tesseract tessdata directory not found; local scan OCR skipped.");
            return null;
        }

        try
        {
            using var doc = UglyToad.PdfPig.PdfDocument.Open(pdf);
            var count = doc.NumberOfPages;
            var wanted = (pageIndexes.Count == 0 ? Enumerable.Range(0, count) : pageIndexes)
                .Where(i => i >= 0 && i < count)
                .Distinct()
                .Order()
                .Take(MaxPages)
                .ToList();
            var result = new string[count];
            Array.Fill(result, string.Empty);

            using var engine = new Tesseract.TesseractEngine(tessdata, "eng", Tesseract.EngineMode.Default);
            var read = 0;
            foreach (var index in wanted)
            {
                ct.ThrowIfCancellationRequested();
                var page = doc.GetPage(index + 1);

                // A scanned page is one large image; take the largest.
                byte[]? best = null;
                double bestArea = 0;
                foreach (var image in page.GetImages())
                {
                    var area = image.Bounds.Width * image.Bounds.Height;
                    if (area <= bestArea) continue;
                    var bytes = image.TryGetPng(out var png) ? png : image.RawBytes.ToArray();
                    if (bytes is null || bytes.Length == 0) continue;
                    best = bytes;
                    bestArea = area;
                }

                if (best is null) continue;
                try
                {
                    using var pix = Tesseract.Pix.LoadFromMemory(best);
                    using var recognised = engine.Process(pix);
                    var text = (recognised.GetText() ?? string.Empty).Trim();
                    if (text.Length > 0)
                    {
                        result[index] = text;
                        read++;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Tesseract could not read page {Page} of a scanned PDF.", index + 1);
                }
            }

            return read == 0 ? null : result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Includes DllNotFoundException / TypeInitializationException when the native library is absent.
            logger.LogWarning(ex, "Local scan OCR failed; the provider status stands.");
            return null;
        }
    }
}
