using System.Globalization;
using System.Text.RegularExpressions;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiCommandCentre.Speaking;
using OetLearner.Api.Services.AiCommandCentre.Writing;
using OetLearner.Api.Services.TunableConfig;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace OetLearner.Api.Services.AiCommandCentre.Library;

public sealed record AiccOetPdfFile(byte[] Bytes, string FileName);

/// <summary>
/// Exam-style teaching PDFs of an APPROVED Writing task or Speaking scenario, one file per purpose: the case-notes task sheet, the model answer, the
/// candidate role-play card, the interlocutor card, and a combined pack of each. They are ORIGINAL practice layouts of the platform's own content, never
/// copies of an official test paper, and every page says so. Only an approved, staged or published version whose content still matches its hash can be
/// rendered as the clean file (the same rule as every other export). Owner brief 17 Nov 2026 (tests 04 and 05: "review and export both PDFs"): the owner may
/// also print a REVIEW COPY of an unapproved draft to check it on paper. That file carries a diagonal DRAFT - NOT APPROVED mark and a red banner on every
/// page and says in its footer that it is not approved, so it can never pass for the real thing; it is audited like every other export. Text is copied
/// verbatim from the version.
/// </summary>
public interface IAiccOetPdfService
{
    /// <param name="kind">case-notes, model-answer, pack or review-pack. The first is the candidate's sheet (no line numbers, labels, hash or approver). The
    /// review-pack is INTERNAL - CONFIDENTIAL: the exact saved version with its line numbers, relevance labels, findings, rulebook check, blind relevance
    /// comparison and approvals. It is for reviewers, so it is available for any status (a draft carries the DRAFT mark) without reviewCopy.</param>
    /// <param name="reviewCopy">True to allow an unapproved version, printed as a watermarked review copy. An approved version always gives the clean file.</param>
    Task<AiccOetPdfFile> WritingAsync(string versionId, string kind, bool reviewCopy, AiccActor actor, CancellationToken ct);

    /// <param name="kind">candidate (the candidate card), interlocutor (the role-player card), persona (the confidential internal persona document) or
    /// pack (the candidate card and the role-player card only: no cover page and nothing from the internal persona).</param>
    /// <param name="reviewCopy">True to allow an unapproved version, printed as a watermarked review copy. An approved version always gives the clean file.</param>
    Task<AiccOetPdfFile> SpeakingAsync(string versionId, string kind, bool reviewCopy, AiccActor actor, CancellationToken ct);
}

public sealed class AiccOetPdfService(
    IAiccLibExporter exporter, LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit, IAiccWrAnalysisService writingAnalysis) : IAiccOetPdfService
{
    public async Task<AiccOetPdfFile> WritingAsync(string versionId, string kind, bool reviewCopy, AiccActor actor, CancellationToken ct)
    {
        var k = (kind ?? string.Empty).Trim().ToLowerInvariant();
        if (k is not ("case-notes" or "model-answer" or "pack" or "review-pack"))
            throw ApiException.Validation("aicc_pdf_kind_invalid", "Choose case-notes, model-answer, pack or review-pack.");
        // The internal review pack exists to check a version BEFORE approval, so it loads any status; an unapproved one is watermarked like every review copy.
        var ctx = reviewCopy || k == "review-pack" ? await exporter.LoadReviewContextAsync(versionId, ct) : await exporter.LoadApprovedContextAsync(versionId, ct);
        if (ctx.Asset.Skill != AiccSkills.Writing || ctx.Asset.AssetType != AiccWrConstants.AssetType)
            throw ApiException.Validation("aicc_asset_type_invalid", "That version is not a Writing task.");
        var content = AiccWrContentReader.Read(ctx.Version.ContentJson);
        if (content.Notes.Count == 0) throw ApiException.Conflict("aicc_pdf_no_notes", "This task has no case notes to print.");
        if (k is "model-answer" or "pack" && content.ModelAnswer is not { Sentences.Count: > 0 })
            throw ApiException.Conflict("aicc_pdf_no_model_answer", "This task has no model answer yet. Generate one, review and approve it, then export again.");

        var bytes = k switch
        {
            "case-notes" => AiccOetPdf.WritingCaseNotes(content, ctx),
            "model-answer" => AiccOetPdf.WritingModelAnswer(content, ctx),
            // The same analysis the Writing studio shows for this exact version: no model call, nothing written.
            "review-pack" => AiccOetPdf.WritingReviewPack(content, ctx, await writingAnalysis.AnalyseAsync(versionId, ct)),
            _ => AiccOetPdf.WritingPack(content, ctx),
        };
        await RecordAsync(actor, versionId, "writing", k, AiccOetPdf.IsDraft(ctx), ct);
        return new AiccOetPdfFile(bytes, FileName(ctx, k));
    }

    public async Task<AiccOetPdfFile> SpeakingAsync(string versionId, string kind, bool reviewCopy, AiccActor actor, CancellationToken ct)
    {
        var k = (kind ?? string.Empty).Trim().ToLowerInvariant();
        if (k is not ("candidate" or "interlocutor" or "persona" or "pack"))
            throw ApiException.Validation("aicc_pdf_kind_invalid", "Choose candidate, interlocutor (the role-player card), persona or pack.");
        var ctx = reviewCopy ? await exporter.LoadReviewContextAsync(versionId, ct) : await exporter.LoadApprovedContextAsync(versionId, ct);
        if (ctx.Asset.Skill != AiccSkills.Speaking || ctx.Asset.AssetType != AiccSp.AssetType)
            throw ApiException.Validation("aicc_asset_type_invalid", "That version is not a Speaking scenario.");
        var parsed = AiccSpParser.Parse(ctx.Version.ContentJson);
        var scenario = parsed.Scenario ?? throw ApiException.Validation("aicc_sp_unreadable", parsed.Problem ?? "The scenario cannot be read.");
        var pair = AiccSpCardTemplate.Render(scenario, AiccSpClinicalCore.Hash(ctx.Version.ContentJson));

        var bytes = k switch
        {
            "candidate" => AiccOetPdf.SpeakingCandidate(scenario, pair.Candidate, ctx),
            "interlocutor" => AiccOetPdf.SpeakingInterlocutor(scenario, pair.Interlocutor, ctx),
            "persona" => AiccOetPdf.SpeakingPersona(scenario, pair.Interlocutor, ctx),
            _ => AiccOetPdf.SpeakingPack(scenario, pair, ctx),
        };
        await RecordAsync(actor, versionId, "speaking", k, AiccOetPdf.IsDraft(ctx), ct);
        // The file name says which of the three outputs it is, so the confidential one is never mistaken for a hand-out card.
        var fileKind = k switch
        {
            "interlocutor" => "role-player-card",
            "persona" => "internal-persona-CONFIDENTIAL",
            _ => k,
        };
        return new AiccOetPdfFile(bytes, FileName(ctx, fileKind));
    }

    private Task RecordAsync(AiccActor actor, string versionId, string skill, string kind, bool reviewCopy, CancellationToken ct)
        => tx.RunAsync(async () =>
        {
            await audit.AppendAsync(actor, reviewCopy ? "export.teaching_pdf_review_copy" : "export.teaching_pdf", "asset_version", versionId, null, new { skill, kind, reviewCopy }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);

    private static string FileName(AiccLibVersionContext ctx, string kind)
    {
        var slug = Regex.Replace(ctx.Asset.Title.ToLowerInvariant(), "[^a-z0-9]+", "-", RegexOptions.None, TimeSpan.FromSeconds(1)).Trim('-');
        if (slug.Length > 60) slug = slug[..60].Trim('-');
        if (slug.Length == 0) slug = "oet-practice";
        return $"{slug}-v{ctx.Version.VersionNumber}-{kind}{(AiccOetPdf.IsDraft(ctx) ? "-REVIEW-COPY-NOT-APPROVED" : string.Empty)}.pdf";
    }
}

internal static class AiccOetPdf
{
    private const string Deep = "#5B21B6";
    private const string Lavender = "#F3EFFD";
    private const string Edge = "#CFC4F0";
    private const string Ink = "#1F2937";
    private const string Grey = "#6B7280";
    private const string Alert = "#B91C1C";
    private const string AlertBg = "#FEF2F2";
    private const string Brand = "OET with Dr Ahmed Hesham";
    private const string Disclaimer = "Original practice material. Not an official OET test document.";

    static AiccOetPdf()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    /// <summary>True for a version that is not approved, staged or published: only the review-copy path can load one, so the file is marked as a draft.</summary>
    internal static bool IsDraft(AiccLibVersionContext ctx) => !AiccLibStatuses.IsExportable(ctx.Version.Status);

    // Writing

    public static byte[] WritingCaseNotes(AiccWrContent c, AiccLibVersionContext ctx) => FitCaseNotes(c, ctx).Bytes;

    /// <summary>How the candidate's case-notes sheet lays out at the size the export uses (owner acceptance brief 7 Dec 2026): pages, how full the last
    /// page is, and whether it is publication-ready (one page, or two with the second at least aicc.wr.case_notes_min_last_page_fill full).</summary>
    /// <remarks>Measured as the CLEAN candidate copy even for a version not yet approved, so the plan shown before approval matches what publishes.</remarks>
    public static AiccWrCaseNotesLayout WritingCaseNotesLayout(AiccWrContent c, AiccLibVersionContext ctx) => FitCaseNotes(c, ctx, clean: true).Layout;

    public static byte[] WritingModelAnswer(AiccWrContent c, AiccLibVersionContext ctx)
        => Build(ctx, "Writing model answer", d => d.Page(page => AddModelAnswer(page, c, ctx))).GeneratePdf();

    public static byte[] WritingPack(AiccWrContent c, AiccLibVersionContext ctx)
    {
        // The pack's first part is the same case-notes sheet, so it takes the size that sheet needs to stay within two pages.
        var fit = FitCaseNotes(c, ctx);
        return Build(ctx, "Writing practice pack", d =>
        {
            d.Page(page => AddCaseNotes(page, c, ctx, fit.Size, tight: fit.Tight));
            d.Page(page => AddAnswerSheet(page, c, ctx));
            d.Page(page => AddModelAnswer(page, c, ctx));
        }).GeneratePdf();
    }

    // The candidate's sheet must fit two readable A4 pages (QA 6 Dec 2026). It is drawn at the normal size and steps down only as far as it has to; 9 pt is the
    // readable floor, so notes that are still too long keep their third page rather than shrink further, and are flagged as not publication-ready.
    // Since 7 Dec 2026 a size whose second page would be nearly empty is skipped too, when a smaller readable size fits one page or fills the second.
    // The last two steps (15 Dec 2026) keep the readable sizes and tighten only the line spacing: most generated note sets of 60 to 85 lines needed a third
    // page at normal spacing and so could be approved but never published.
    private static readonly (float Size, bool Tight)[] CaseNoteSteps = [(10.5f, false), (10f, false), (9.5f, false), (9f, false), (9.5f, true), (9f, true)];

    private static (float Size, bool Tight, byte[] Bytes, AiccWrCaseNotesLayout Layout) FitCaseNotes(AiccWrContent c, AiccLibVersionContext ctx, bool clean = false)
    {
        var minFill = Tunables.AiccWrCaseNotesMinLastPageFill.Value;
        (float Size, bool Tight, byte[] Bytes, int Pages, int Fill)? firstTwoPages = null;
        (float Size, bool Tight, byte[] Bytes, int Pages, int Fill) last = (CaseNoteSteps[^1].Size, CaseNoteSteps[^1].Tight, [], 0, 0);
        foreach (var (size, tight) in CaseNoteSteps)
        {
            var bytes = Build(ctx, "Writing case notes", d => d.Page(page => AddCaseNotes(page, c, ctx, size, clean, tight))).GeneratePdf();
            var (pages, fill) = MeasureLastPage(bytes);
            last = (size, tight, bytes, pages, fill);
            if (pages == 1 || (pages == 2 && fill >= minFill)) return (size, tight, bytes, new AiccWrCaseNotesLayout(size, pages, fill, true, null));
            if (pages == 2) firstTwoPages ??= last;
        }

        if (firstTwoPages is { } two)
            return (two.Size, two.Tight, two.Bytes, new AiccWrCaseNotesLayout(two.Size, 2, two.Fill, false,
                $"The candidate case-notes sheet leaves its second page only {two.Fill}% full at {two.Size} pt, and no readable size (10.5 to 9 pt) fits it on one page or fills the second page to {minFill}%: a nearly empty final page. Edit the notes (shorten them to one page, or add the missing relevant detail) before publishing."));
        return (last.Size, last.Tight, last.Bytes, new AiccWrCaseNotesLayout(last.Size, last.Pages, last.Fill, false,
            $"The candidate case-notes sheet needs {last.Pages} A4 pages even at {last.Size} pt, the smallest readable size; it must fit two. Shorten the notes before publishing."));
    }

    // The page frame (Frame): a 34 pt margin, the header band (about 36 pt) and the content's 14 pt top padding; the footer text is 7.5 pt at the bottom.
    private const double HeaderBandPt = 34 + 38;

    /// <summary>The page count and how full the LAST page's body is, in percent of the printable height between the header band and the footer,
    /// read back from the PDF's own text layer (letters of 8 pt or more; the 7.5 pt footer is the bottom bound).</summary>
    internal static (int Pages, int LastPageFillPercent) MeasureLastPage(byte[] pdf)
    {
        using var doc = UglyToad.PdfPig.PdfDocument.Open(pdf);
        var pages = doc.NumberOfPages;
        if (pages == 0) return (0, 0);
        var page = doc.GetPage(pages);
        var top = page.Height - HeaderBandPt;
        var footer = page.Letters.Where(l => l.PointSize < 8 && l.GlyphRectangle.Top < 90).Select(l => l.GlyphRectangle.Top).DefaultIfEmpty(34).Max();
        var body = page.Letters.Where(l => l.PointSize >= 8 && l.GlyphRectangle.Top < top && l.GlyphRectangle.Bottom > footer + 1).ToList();
        if (body.Count == 0) return (pages, 0);
        var fill = (top - body.Min(l => l.GlyphRectangle.Bottom)) / Math.Max(1, top - footer);
        return (pages, (int)Math.Round(Math.Clamp(fill, 0, 1) * 100));
    }

    public static byte[] WritingReviewPack(AiccWrContent c, AiccLibVersionContext ctx, AiccWrVersionAnalysis analysis)
        => Build(ctx, "Writing internal review pack (confidential)", d => d.Page(page => AddReviewPack(page, c, ctx, analysis))).GeneratePdf();

    /// <summary>The candidate's sheet, laid out like an exam paper: the profession, the two times, who the candidate is, the patient, the notes under their
    /// headings and the task. It never prints a line number, a relevance label, the model answer, a content hash or an approver's name: the candidate must
    /// choose the relevant information unaided.</summary>
    private static void AddCaseNotes(PageDescriptor page, AiccWrContent c, AiccLibVersionContext ctx, float fontSize, bool clean = false, bool tight = false)
    {
        var min = Tunables.AiccWrWordMin.Value;
        var max = Tunables.AiccWrWordMax.Value;
        var profession = Profession(c, ctx);
        Frame(page, "Writing", profession, "Case notes and task", ctx, col =>
        {
            col.Spacing(10);
            col.Item().Text(profession.Length == 0 ? "Writing practice task" : "Writing practice task: " + profession).FontSize(14).Bold().FontColor(Deep);
            col.Item().Row(r =>
            {
                r.Spacing(24);
                r.AutoItem().Text(t => { t.Span("Reading time: ").Bold(); t.Span(Minutes(AiccWrWebsiteJson.ReadingTimeSeconds)); });
                r.AutoItem().Text(t => { t.Span("Writing time: ").Bold(); t.Span(Minutes(AiccWrWebsiteJson.WritingTimeSeconds)); });
            });
            col.Item().Text("Read the case notes below, then complete the writing task that follows.").Italic().FontColor(Grey);
            col.Item().Element(e => Box(e, "Case notes", body =>
            {
                body.Spacing(tight ? 2 : 4);
                var role = FirstText(c.Task.WriterRole, c.Skeleton?.WriterRole);
                if (role.Length > 0) body.Item().Text(role.StartsWith("You are", StringComparison.OrdinalIgnoreCase) ? role : "Your role: " + role);
                if (!string.IsNullOrWhiteSpace(c.Task.TodayDate)) body.Item().Text(t => { t.Span("Today's date: ").Bold(); t.Span(c.Task.TodayDate!.Trim()); });
                // The patient block comes from the fact skeleton. Notes that already open with their own patient heading carry it themselves, so it is not printed twice.
                var ownPatientHeading = c.Notes.Any(n => n.IsHeading && n.Text.Contains("patient", StringComparison.OrdinalIgnoreCase));
                var patient = PatientLines(ownPatientHeading ? null : c.Skeleton?.Patient);
                if (patient.Count > 0)
                {
                    body.Item().PaddingTop(6).Text("Patient details").Bold().FontColor(Deep);
                    foreach (var (label, value) in patient) body.Item().Text(t => { t.Span(label + ": ").Bold(); t.Span(value); });
                }

                // The notes are laid out in small groups that each stay on one page, so a heading never ends a page alone and a list is never left with a lone
                // line at the top or bottom of a page (QA 6 Dec 2026: the last "Pharmacy record" line sat alone at the top of page 2).
                foreach (var chunk in NoteGroups(c.Notes))
                    body.Item().ShowEntire().Column(lines =>
                    {
                        lines.Spacing(tight ? 2 : 4);
                        foreach (var note in chunk)
                        {
                            // A section heading is layout: a sub-header, never a bullet.
                            if (note.IsHeading)
                            {
                                lines.Item().PaddingTop(tight ? 3 : 6).Text(note.Text).Bold().FontColor(Deep);
                                continue;
                            }

                            lines.Item().Row(r =>
                            {
                                r.ConstantItem(14).Text("•");
                                r.RelativeItem().Text(note.Text).LineHeight(tight ? 1.1f : 1.3f);
                            });
                        }
                    });
            }));
            // The task and its instructions are one box that is never split: it moves to the next page whole (QA 6 Dec 2026).
            col.Item().ShowEntire().Element(e => Box(e, "Writing task", body =>
            {
                body.Spacing(6);
                if (!string.IsNullOrWhiteSpace(c.Task.Instruction)) body.Item().Text(c.Task.Instruction!).LineHeight(1.35f);
                var recipient = RecipientLines(c);
                // Each standard line is printed once: an older stored instruction that already carries it is not followed by a second copy (QA 5 Dec 2026).
                var plan = AiccWrTaskSheet.Plan(c.Task.Instruction, recipient, c.Task.Purpose, min, max);
                if (plan.PrintRecipient)
                {
                    body.Item().Text("Write to:").Bold();
                    body.Item().PaddingLeft(14).Text(string.Join('\n', recipient)).LineHeight(1.3f);
                }

                if (plan.PrintPurpose) body.Item().Text(t => { t.Span("Purpose of the letter: ").Bold(); t.Span(c.Task.Purpose!.Trim()); });
                if (plan.PrintAnswerHeading) body.Item().PaddingTop(4).Text(AiccWrTaskSheet.AnswerHeading).Bold();
                foreach (var line in plan.AnswerLines)
                    body.Item().Row(r =>
                    {
                        r.ConstantItem(14).Text("•");
                        r.RelativeItem().Text(line);
                    });
            }));
        }, candidate: true, fontSize: fontSize, clean: clean);
    }

    /// <summary>The notes split into runs that stay on one page: a heading is kept with the first two lines under it and the last two lines of a list are kept
    /// together, so a page never starts or ends on a heading or a lone line.</summary>
    private static List<List<AiccWrNote>> NoteGroups(IReadOnlyList<AiccWrNote> notes)
    {
        var groups = new List<List<AiccWrNote>>();
        var run = new List<AiccWrNote>();
        for (var i = 0; i < notes.Count; i++)
        {
            run.Add(notes[i]);
            // How many lines sit before and after this one inside its section (a section runs from a heading to the next heading).
            var before = 0;
            for (var k = i - 1; k >= 0 && !notes[k].IsHeading; k--) before++;
            var after = 0;
            for (var k = i + 1; k < notes.Count && !notes[k].IsHeading; k++) after++;
            var keepWithNext = notes[i].IsHeading ? i + 1 < notes.Count : after > 0 && (before == 0 || after == 1);
            if (keepWithNext) continue;
            groups.Add(run);
            run = [];
        }

        return groups;
    }

    private static string Minutes(int seconds) => (seconds / 60).ToString(CultureInfo.InvariantCulture) + " minutes";

    private static string FirstText(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? string.Empty;

    private static string Words(string? value) => (value ?? string.Empty).Replace('_', ' ');

    /// <summary>The recipient as the lines of an address block: name, role, then each address line.</summary>
    private static List<string> RecipientLines(AiccWrContent c)
    {
        var address = c.Recipient.Address.Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.Trim()).ToList();
        var name = c.Recipient.Name?.Trim();
        // An address that already holds the recipient's name is the whole block: adding the name and role again printed them twice (Pellow, 5 Dec 2026).
        if (!string.IsNullOrEmpty(name) && address.Any(line => line.Equals(name, StringComparison.OrdinalIgnoreCase))) return address;
        var lines = new List<string>();
        if (!string.IsNullOrEmpty(name)) lines.Add(name);
        if (!string.IsNullOrWhiteSpace(c.Recipient.Role)) lines.Add(c.Recipient.Role!.Trim());
        lines.AddRange(address);
        return lines;
    }

    /// <summary>The patient's identity from the fact skeleton. The date of birth wins over the age (the age is printed only when no date of birth is recorded),
    /// so the sheet never states an age the notes do not.</summary>
    private static List<(string Label, string Value)> PatientLines(AiccWrPatient? patient)
    {
        var lines = new List<(string Label, string Value)>();
        if (patient is null) return lines;
        var name = (patient.Name ?? string.Empty).Trim();
        var title = (patient.Title ?? string.Empty).Trim();
        if (name.Length > 0 && title.Length > 0 && !name.StartsWith(title, StringComparison.OrdinalIgnoreCase)) name = title + " " + name;
        if (name.Length > 0) lines.Add(("Name", name));
        var born = (patient.DateOfBirth ?? string.Empty).Trim();
        if (DateOnly.TryParseExact(born, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            born = date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        if (born.Length > 0) lines.Add(("Date of birth", born));
        else if (patient.Age is { } age) lines.Add(("Age", age.ToString(CultureInfo.InvariantCulture) + " years"));
        if (!string.IsNullOrWhiteSpace(patient.Sex)) lines.Add(("Sex", patient.Sex!.Trim()));
        return lines;
    }

    private static void AddAnswerSheet(PageDescriptor page, AiccWrContent c, AiccLibVersionContext ctx)
        => Frame(page, "Writing", Profession(c, ctx), "Answer sheet", ctx, col =>
        {
            col.Spacing(0);
            col.Item().PaddingBottom(8).Text("Write your answer on the lines below.").Italic().FontColor(Grey);
            // A review copy carries a banner, so it has fewer lines and still fits one page.
            for (var i = 0; i < (IsDraft(ctx) ? 28 : 31); i++) col.Item().Height(22).BorderBottom(0.5f).BorderColor(Edge);
        }, candidate: true);

    private static void AddModelAnswer(PageDescriptor page, AiccWrContent c, AiccLibVersionContext ctx)
    {
        var letter = c.ModelAnswer!;
        var bodyWords = AiccWrWordCount.BodyWords(letter);
        Frame(page, "Writing", Profession(c, ctx), "Model answer", ctx, col =>
        {
            col.Spacing(10);
            var typeLabel = AiccWrPrompts.LetterTypeLabel(c.LetterType);
            if (typeLabel.Length > 0) typeLabel = char.ToUpperInvariant(typeLabel[0]) + typeLabel[1..];
            col.Item().Text($"{typeLabel} - {bodyWords} words in the body of the letter ({AiccWrWordCount.DefinitionText})").FontColor(Grey);
            col.Item().Border(1).BorderColor(Edge).Padding(18).Column(paper =>
            {
                paper.Spacing(8);
                if (letter.RecipientBlock.Count > 0) paper.Item().Text(string.Join('\n', letter.RecipientBlock)).LineHeight(1.3f);
                if (!string.IsNullOrWhiteSpace(letter.Date)) paper.Item().Text(letter.Date!);
                if (!string.IsNullOrWhiteSpace(letter.Salutation)) paper.Item().Text(letter.Salutation!);
                if (!string.IsNullOrWhiteSpace(letter.ReLine)) paper.Item().Text(letter.ReLine!).Bold();
                foreach (var run in AiccWrContentReader.ParagraphRuns(letter))
                    paper.Item().Text(string.Join(' ', run.Select(i => letter.Sentences[i].Text))).LineHeight(1.4f);
                if (!string.IsNullOrWhiteSpace(letter.Closing)) paper.Item().Text(letter.Closing!).LineHeight(1.4f);
                if (!string.IsNullOrWhiteSpace(letter.SignOff)) paper.Item().Text(letter.SignOff!);
            });

            // A short teaching table: which case-note lines each paragraph rests on.
            var rows = AiccWrContentReader.ParagraphRuns(letter).Select((run, index) =>
            {
                var refs = run.SelectMany(i => letter.Sentences[i].SourceRefs).Distinct().OrderBy(n => n).ToList();
                return ($"{index + 1}", letter.Sentences[run[0]].ParagraphRole, refs.Count == 0 ? "-" : string.Join(", ", refs));
            }).ToList();
            if (rows.Count > 0)
            {
                col.Item().PaddingTop(6).Text("For teaching: where each paragraph comes from").Bold().FontColor(Deep);
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(60);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(3);
                    });
                    table.Header(h =>
                    {
                        h.Cell().Element(HeadCell).Text("Paragraph").Bold();
                        h.Cell().Element(HeadCell).Text("Purpose").Bold();
                        h.Cell().Element(HeadCell).Text("Case-note lines used").Bold();
                    });
                    foreach (var (n, role, notes) in rows)
                    {
                        table.Cell().Element(BodyCell).Text(n);
                        table.Cell().Element(BodyCell).Text(role.Replace('_', ' '));
                        table.Cell().Element(BodyCell).Text(notes);
                    }
                });
                col.Item().Text("Line numbers count every line of the case notes from the top, section headings included. The candidate's case-notes sheet does not print them; the internal review pack lists each line with its number.").FontSize(8.5f).FontColor(Grey);
            }
        // Layout rule (QA 5 Dec 2026): the model answer is always ONE page; content that would spill a few lines onto a near-empty second page is scaled down instead.
        }, onePage: true);
    }

    private static void Section(ColumnDescriptor col, string heading) => col.Item().PaddingTop(6).Text(heading).Bold().FontColor(Deep);

    private static void Fact(ColumnDescriptor body, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var text = value!.Trim();
        body.Item().Text(t => { t.Span(label + ": ").Bold(); t.Span(text); });
    }

    /// <summary>The INTERNAL review pack of one exact saved version: everything a reviewer needs on paper and nothing a candidate may see. Every figure comes
    /// from the stored version and the same analysis the Writing studio shows; nothing is generated for it.</summary>
    private static void AddReviewPack(PageDescriptor page, AiccWrContent c, AiccLibVersionContext ctx, AiccWrVersionAnalysis analysis)
        => Frame(page, "Writing", Profession(c, ctx), "INTERNAL REVIEW PACK - CONFIDENTIAL", ctx, col =>
        {
            col.Spacing(10);
            col.Item().Background(AlertBg).Border(1).BorderColor(Alert).Padding(8)
                .Text("INTERNAL - CONFIDENTIAL. For reviewers and approvers only. It shows line numbers, relevance labels and the model answer: never give it to a candidate. It is a record for review, not an approval.").Bold().FontColor(Alert);

            col.Item().Element(e => Box(e, "Version", body =>
            {
                body.Spacing(3);
                Fact(body, "Task", ctx.Asset.Title);
                Fact(body, "Version", ctx.Version.VersionNumber.ToString(CultureInfo.InvariantCulture));
                Fact(body, "Status", Words(ctx.Version.Status) + (IsDraft(ctx) ? " (not approved)" : string.Empty));
                Fact(body, "Content hash", ctx.Version.ContentHash);
                Fact(body, "Letter type", AiccWrPrompts.LetterTypeLabel(c.LetterType));
                Fact(body, "Origin", analysis.Origin);
                Fact(body, "Printed", DateTimeOffset.UtcNow.ToString("d MMMM yyyy HH:mm", CultureInfo.InvariantCulture) + " UTC");
            }));

            Section(col, "Case notes: every line with its number, relevance label and use in the model answer");
            var evidence = analysis.Evidence.Notes.GroupBy(item => item.N).ToDictionary(g => g.Key, g => g.First());
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.ConstantColumn(36);
                    cols.RelativeColumn(5);
                    cols.RelativeColumn(1.6f);
                    cols.RelativeColumn(2.4f);
                });
                table.Header(h =>
                {
                    h.Cell().Element(HeadCell).Text("Line").Bold();
                    h.Cell().Element(HeadCell).Text("Text").Bold();
                    h.Cell().Element(HeadCell).Text("Relevance").Bold();
                    h.Cell().Element(HeadCell).Text("In the model answer").Bold();
                });
                foreach (var note in c.Notes)
                {
                    table.Cell().Element(BodyCell).Text(note.N.ToString(CultureInfo.InvariantCulture));
                    if (note.IsHeading)
                    {
                        table.Cell().Element(BodyCell).Text(note.Text).Bold();
                        table.Cell().Element(BodyCell).Text("section heading").FontColor(Grey);
                        table.Cell().Element(BodyCell).Text("not a patient fact").FontColor(Grey);
                        continue;
                    }

                    var use = "-";
                    if (evidence.TryGetValue(note.N, out var found))
                        use = Words(found.Status) + (found.UsedBySentences.Count == 0 ? string.Empty : " (" + string.Join(", ", found.UsedBySentences) + ")");
                    table.Cell().Element(BodyCell).Text(note.Text);
                    table.Cell().Element(BodyCell).Text(note.Relevance);
                    table.Cell().Element(BodyCell).Text(use);
                }
            });

            col.Item().Element(e => Box(e, "Writing task", body =>
            {
                body.Spacing(3);
                if (!string.IsNullOrWhiteSpace(c.Task.Instruction)) body.Item().Text(c.Task.Instruction!).LineHeight(1.35f);
                Fact(body, "Today's date", c.Task.TodayDate);
                Fact(body, "Writer", FirstText(c.Task.WriterRole, c.Skeleton?.WriterRole));
                Fact(body, "Recipient", string.Join(", ", RecipientLines(c)));
                Fact(body, "Purpose", c.Task.Purpose);
                Fact(body, "Expected action", c.Task.ExpectedAction);
            }));

            Section(col, "Model answer: sentence ids and the case-note lines each sentence cites");
            if (c.ModelAnswer is not { Sentences.Count: > 0 } letter)
            {
                col.Item().Text("There is no model answer in this version.").Italic().FontColor(Grey);
            }
            else
            {
                var opening = letter.RecipientBlock.ToList();
                if (!string.IsNullOrWhiteSpace(letter.Date)) opening.Add(letter.Date!);
                if (!string.IsNullOrWhiteSpace(letter.Salutation)) opening.Add(letter.Salutation!);
                if (!string.IsNullOrWhiteSpace(letter.ReLine)) opening.Add(letter.ReLine!);
                if (opening.Count > 0) col.Item().Text(string.Join('\n', opening)).LineHeight(1.3f);
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(34);
                        cols.RelativeColumn(1.6f);
                        cols.RelativeColumn(6);
                        cols.RelativeColumn(1.4f);
                    });
                    table.Header(h =>
                    {
                        h.Cell().Element(HeadCell).Text("Id").Bold();
                        h.Cell().Element(HeadCell).Text("Paragraph").Bold();
                        h.Cell().Element(HeadCell).Text("Sentence").Bold();
                        h.Cell().Element(HeadCell).Text("Lines cited").Bold();
                    });
                    foreach (var sentence in letter.Sentences)
                    {
                        table.Cell().Element(BodyCell).Text(sentence.Id);
                        table.Cell().Element(BodyCell).Text(Words(sentence.ParagraphRole));
                        table.Cell().Element(BodyCell).Text(sentence.Text);
                        table.Cell().Element(BodyCell).Text(sentence.SourceRefs.Count == 0 ? "none" : string.Join(", ", sentence.SourceRefs));
                    }
                });
                var ending = new List<string>();
                if (!string.IsNullOrWhiteSpace(letter.Closing)) ending.Add(letter.Closing!);
                if (!string.IsNullOrWhiteSpace(letter.SignOff)) ending.Add(letter.SignOff!);
                if (ending.Count > 0) col.Item().Text(string.Join('\n', ending)).LineHeight(1.3f);
                col.Item().Text("Body words (platform convention): " + AiccWrWordCount.BodyWords(letter).ToString(CultureInfo.InvariantCulture)).FontColor(Grey);
            }

            Section(col, "Validation findings (" + analysis.Issues.Count.ToString(CultureInfo.InvariantCulture) + ")");
            if (analysis.Issues.Count == 0)
            {
                col.Item().Text("The automatic checks raised no finding. That is not a review and not an approval.").Italic().FontColor(Grey);
            }
            else
            {
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(58);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(1.8f);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(5);
                    });
                    table.Header(h =>
                    {
                        h.Cell().Element(HeadCell).Text("Severity").Bold();
                        h.Cell().Element(HeadCell).Text("Class").Bold();
                        h.Cell().Element(HeadCell).Text("Code").Bold();
                        h.Cell().Element(HeadCell).Text("Where").Bold();
                        h.Cell().Element(HeadCell).Text("Message").Bold();
                    });
                    foreach (var issue in analysis.Issues)
                    {
                        table.Cell().Element(BodyCell).Text(issue.Severity);
                        table.Cell().Element(BodyCell).Text(Words(issue.RuleClass));
                        table.Cell().Element(BodyCell).Text(Words(issue.Category));
                        table.Cell().Element(BodyCell).Text(issue.Anchor);
                        table.Cell().Element(BodyCell).Text(string.IsNullOrWhiteSpace(issue.Quote) ? issue.Explanation : issue.Explanation + " [" + issue.Quote + "]");
                    }
                });
            }

            col.Item().Text(analysis.RuleClassNote).FontSize(8.5f).FontColor(Grey);

            col.Item().Element(e => Box(e, "Platform rulebook check", body =>
            {
                body.Spacing(3);
                var check = analysis.EngineCheck;
                Fact(body, "Result", check.Ran ? check.Findings.ToString(CultureInfo.InvariantCulture) + " finding(s)" : "not run");
                Fact(body, "Validator version", check.ValidatorVersion);
                Fact(body, "Rulebook version", check.RulebookVersion);
                Fact(body, "Rule pack", check.RulePack);
                if (!string.IsNullOrWhiteSpace(check.Note)) body.Item().Text(check.Note).FontColor(Grey);
                body.Item().Text("This check reads the model answer against the platform's Model Answer rulebook. It does not judge clinical accuracy or relevance, it does not replace the independent review, and it is not an approval.").FontSize(8.5f).FontColor(Grey);
            }));

            Section(col, "Blind relevance comparison");
            var relevance = analysis.Relevance;
            if (relevance is null)
            {
                col.Item().Text("No blind relevance comparison is stored for this version.").Italic().FontColor(Grey);
            }
            else
            {
                col.Item().Text("Status: " + relevance.Status + (string.IsNullOrWhiteSpace(relevance.SkippedReason) ? string.Empty : " (" + relevance.SkippedReason + ")")
                                + ". Lines compared: " + relevance.Compared.ToString(CultureInfo.InvariantCulture)
                                + ", agreed: " + relevance.Agreed.ToString(CultureInfo.InvariantCulture)
                                + ", disagreements: " + relevance.Disagreements.Count.ToString(CultureInfo.InvariantCulture) + ".");
                if (relevance.Disagreements.Count > 0)
                {
                    var decisions = (analysis.RelevanceDecisions ?? Array.Empty<AiccWrRelevanceDecision>()).GroupBy(item => item.Line).ToDictionary(g => g.Key, g => g.Last());
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(36);
                            cols.RelativeColumn(1.4f);
                            cols.RelativeColumn(1.4f);
                            cols.RelativeColumn(1.2f);
                            cols.RelativeColumn(3);
                            cols.RelativeColumn(3);
                        });
                        table.Header(h =>
                        {
                            h.Cell().Element(HeadCell).Text("Line").Bold();
                            h.Cell().Element(HeadCell).Text("Author").Bold();
                            h.Cell().Element(HeadCell).Text("Blind reviewer").Bold();
                            h.Cell().Element(HeadCell).Text("Level").Bold();
                            h.Cell().Element(HeadCell).Text("Reviewer's reason").Bold();
                            h.Cell().Element(HeadCell).Text("Recorded human decision").Bold();
                        });
                        foreach (var gap in relevance.Disagreements)
                        {
                            var decided = "none recorded";
                            if (decisions.TryGetValue(gap.N, out var made))
                                decided = (made.Decision == AiccWrRelevance.DecisionAcceptReviewer ? "Accept the reviewer's label" : "Keep the author's label")
                                          + ", " + made.DecidedByName + ", " + made.DecidedAt.UtcDateTime.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture) + " UTC"
                                          + (string.IsNullOrWhiteSpace(made.Note) ? string.Empty : ". " + made.Note);
                            else if (gap.Level == AiccWrRelevance.LevelMajor)
                                decided = "NOT DECIDED: a person must record a decision";
                            table.Cell().Element(BodyCell).Text(gap.N.ToString(CultureInfo.InvariantCulture));
                            table.Cell().Element(BodyCell).Text(gap.Authored);
                            table.Cell().Element(BodyCell).Text(gap.Blind);
                            table.Cell().Element(BodyCell).Text(gap.Level);
                            table.Cell().Element(BodyCell).Text(gap.Reason ?? string.Empty);
                            table.Cell().Element(BodyCell).Text(decided);
                        }
                    });
                }
            }

            Section(col, "Approvals and overrides recorded for this version");
            if (ctx.Approvals.Count == 0)
                col.Item().Text("No approval, rejection or override is recorded for this version.").Italic().FontColor(Grey);
            foreach (var approval in ctx.Approvals.OrderBy(item => item.Ordinal).ThenBy(item => item.CreatedAt))
            {
                var line = approval.ApproverName + ", " + approval.CreatedAt.UtcDateTime.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture) + " UTC"
                           + (string.IsNullOrWhiteSpace(approval.OverrideReason) ? string.Empty : ". Override reason: " + approval.OverrideReason)
                           + (approval.OpenLowFindingsJson is { Length: > 2 } ? ". Open low findings were recorded with this decision." : string.Empty);
                col.Item().Text(t => { t.Span(approval.Ordinal.ToString(CultureInfo.InvariantCulture) + ". " + Words(approval.Decision) + ": ").Bold(); t.Span(line); });
            }
        });

    // Speaking

    public static byte[] SpeakingCandidate(AiccSpScenario s, AiccSpCandidateCardView card, AiccLibVersionContext ctx)
        => Build(ctx, "Speaking candidate card", d => d.Page(page => AddCandidateCard(page, s, card, ctx))).GeneratePdf();

    public static byte[] SpeakingInterlocutor(AiccSpScenario s, AiccSpInterlocutorCardView card, AiccLibVersionContext ctx)
        => Build(ctx, "Speaking role-player card", d => d.Page(page => AddInterlocutorCard(page, s, card, ctx))).GeneratePdf();

    /// <summary>The confidential internal persona document. It is a separate file on purpose: it is never part of a card or of the pack.</summary>
    public static byte[] SpeakingPersona(AiccSpScenario s, AiccSpInterlocutorCardView card, AiccLibVersionContext ctx)
        => Build(ctx, "Speaking internal persona (confidential)", d => d.Page(page => AddPersonaDocument(page, s, card, ctx))).GeneratePdf();

    /// <summary>The two hand-out cards only: the candidate card, then the role-player card. No cover page and nothing from the internal persona.</summary>
    public static byte[] SpeakingPack(AiccSpScenario s, AiccSpCardPair pair, AiccLibVersionContext ctx)
        => Build(ctx, "Speaking role-play cards", d =>
        {
            d.Page(page => AddCandidateCard(page, s, pair.Candidate, ctx));
            d.Page(page => AddInterlocutorCard(page, s, pair.Interlocutor, ctx));
        }).GeneratePdf();

    private static void AddCandidateCard(PageDescriptor page, AiccSpScenario s, AiccSpCandidateCardView card, AiccLibVersionContext ctx)
        => Frame(page, "Speaking", s.Profession, "Role play: candidate card", ctx, col =>
        {
            col.Spacing(10);
            col.Item().Text("Read the card. You have time to prepare before the role play begins.").Italic().FontColor(Grey);
            col.Item().Element(e => Box(e, "Candidate card", body =>
            {
                body.Spacing(8);
                body.Item().Text(t => { t.Span("Setting: ").Bold(); t.Span(card.Setting); });
                body.Item().Text(t => { t.Span("You are: ").Bold(); t.Span(card.CandidateRole); });
                body.Item().Text(t => { t.Span("Patient: ").Bold(); t.Span(card.Patient); });
                body.Item().Text(card.Background).LineHeight(1.4f);
                body.Item().PaddingTop(4).Text("Your task:").Bold();
                foreach (var task in card.Tasks)
                    body.Item().Row(r =>
                    {
                        r.ConstantItem(14).Text("•");
                        r.RelativeItem().Text(task.Text).LineHeight(1.35f);
                    });
            }));
        }, candidate: true, onePage: true);

    /// <summary>The role-player card: one page with the setting, the role, the background and the response prompts that mirror the candidate's tasks.
    /// Nothing from the internal persona is printed here (no opening cue, disclosure rules, hidden facts or "do not" list): that is the separate
    /// confidential persona document.</summary>
    private static void AddInterlocutorCard(PageDescriptor page, AiccSpScenario s, AiccSpInterlocutorCardView card, AiccLibVersionContext ctx)
        => Frame(page, "Speaking", s.Profession, "Role play: role-player card", ctx, col =>
        {
            col.Spacing(10);
            col.Item().Text("For the role-player only. Do not show this card to the candidate.").Italic().FontColor(Grey);
            col.Item().Element(e => Box(e, "Role-player card", body =>
            {
                body.Spacing(8);
                body.Item().Text(t => { t.Span("Setting: ").Bold(); t.Span(card.Setting); });
                body.Item().Text(t => { t.Span("You play: ").Bold(); t.Span(card.Role); });
                body.Item().Text(card.Background).LineHeight(1.4f);
                body.Item().PaddingTop(4).Text("Your task:").Bold();
                foreach (var prompt in card.Prompts)
                    body.Item().Row(r =>
                    {
                        r.ConstantItem(14).Text("•");
                        r.RelativeItem().Text(prompt.Text).LineHeight(1.35f);
                    });
            }));
        }, onePage: true);

    /// <summary>The confidential internal persona: everything the practice patient is set up with. It is never a hand-out, so it may run past one page.</summary>
    private static void AddPersonaDocument(PageDescriptor page, AiccSpScenario s, AiccSpInterlocutorCardView card, AiccLibVersionContext ctx)
        => Frame(page, "Speaking", s.Profession, "Internal persona: confidential", ctx, col =>
        {
            var p = card.Persona;
            col.Spacing(10);
            col.Item().Background(AlertBg).Border(1).BorderColor(Alert).Padding(8)
                .Text("CONFIDENTIAL - INTERNAL. For the content team and the practice-patient set-up only. Never give this document to a candidate and never hand it out as a role-play card.")
                .Bold().FontColor(Alert);
            col.Item().Text(s.Title).FontSize(14).Bold().FontColor(Deep);
            col.Item().Element(e => Box(e, "Patient persona", body =>
            {
                body.Spacing(4);
                SpLine(body, "Plays", card.Role);
                // Printed so the reviewer can check them against the candidate card's patient (the validator also does).
                SpLine(body, "Name", p.Name);
                SpLine(body, "Age", p.Age);
                SpLine(body, "Opening cue", p.OpeningLine);
                SpLine(body, "Affect", p.EmotionalStance);
                SpLine(body, "Communication style", p.CommunicationStyle);
                SpLine(body, "Health literacy", p.HealthLiteracy);
                SpList(body, "Fears and concerns", p.Fears);
                body.Item().PaddingTop(2).Text(card.ExamNoCoaching ? "Exam mode: no coaching and no hidden hints." : "Coaching is not forbidden on this card: fix this before release.").Italic().FontColor(Grey);
            }));
            if (card.HiddenFacts.Count > 0)
                col.Item().Element(e => Box(e, "Clinical facts and when they are disclosed", body =>
                {
                    body.Spacing(4);
                    foreach (var fact in card.HiddenFacts)
                        body.Item().Row(r =>
                        {
                            r.ConstantItem(14).Text("•");
                            r.RelativeItem().Text(t =>
                            {
                                t.Span(fact.Text);
                                t.Span("  [" + AiccSpDisclosure.Describe(fact.Disclosure, fact.Trigger, fact.AlsoAccept) + "]").FontColor(Grey);
                                if (!string.IsNullOrWhiteSpace(fact.Purpose)) t.Span("  Purpose: " + fact.Purpose).FontColor(Grey);
                            });
                        });
                    body.Item().PaddingTop(2).Text("A rule names a topic, never a sentence: any question that reasonably asks about it unlocks the fact.").Italic().FontColor(Grey);
                }));
            if (p.ResistancePoints.Count + p.SofteningConditions.Count + p.Branches.Count > 0)
                col.Item().Element(e => Box(e, "Resistance, softening and branching", body =>
                {
                    body.Spacing(4);
                    SpList(body, "Points of resistance", p.ResistancePoints);
                    SpList(body, "Softens when", p.SofteningConditions);
                    SpList(body, "If the conversation goes another way", p.Branches);
                }));
            if (!string.IsNullOrWhiteSpace(p.SafetyNet + p.ExpectedProgress + p.Ending))
                col.Item().Element(e => Box(e, "Safety-net and ending", body =>
                {
                    body.Spacing(4);
                    SpLine(body, "Safety-net", p.SafetyNet);
                    SpLine(body, "Expected progress", p.ExpectedProgress);
                    SpLine(body, "Likely natural close (guidance, never a script the candidate must reach)", p.Ending);
                }));
            if (card.ProhibitedActions.Count > 0)
                col.Item().Element(e => Box(e, "The patient must never", body => SpList(body, "Do not", card.ProhibitedActions)));
            // The author's notes plus the deterministic checks (specialist-knowledge tasks, timings, safety topics and doses the notes do not mention), so the
            // reviewer sees both. Review-only: set apart from the persona above by a rule, last in the document, never teaching material.
            var checks = AiccSpChecks.ClinicalReview(s).Select(AiccSpChecks.ReviewLine).ToList();
            if (s.ClinicalReviewNotes.Count > 0 || checks.Count > 0)
                col.Item().PaddingTop(6).BorderTop(1.5f).BorderColor(Alert).PaddingTop(8).Element(e => Box(e, "REVIEW ONLY - clinical reviewer", body =>
                {
                    body.Spacing(4);
                    body.Item().Text("Not teaching material and never part of a card. These timing, dose or monitoring points were not taken from a source, or the checks found wording to confirm. A clinical reviewer must confirm or correct each one before approval.").Italic().FontColor(Grey);
                    SpList(body, "To confirm", s.ClinicalReviewNotes);
                    SpList(body, "Found by the checks", checks);
                }));
        });

    private static void SpLine(ColumnDescriptor body, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) body.Item().Text(t => { t.Span(label + ": ").Bold(); t.Span(value!); });
    }

    private static void SpList(ColumnDescriptor body, string label, IReadOnlyList<string> values)
    {
        if (values.Count == 0) return;
        body.Item().Text(label + ":").Bold();
        foreach (var v in values)
            body.Item().Row(r =>
            {
                r.ConstantItem(14).Text("•");
                r.RelativeItem().Text(v);
            });
    }

    // Shared layout

    private static Document Build(AiccLibVersionContext ctx, string title, Action<IDocumentContainer> pages)
        => Document.Create(pages).WithMetadata(new DocumentMetadata
        {
            Title = $"{ctx.Asset.Title} - {title}{(IsDraft(ctx) ? " (DRAFT FOR REVIEW - NOT APPROVED)" : string.Empty)}",
            Author = Brand,
            Subject = title,
            Keywords = "OET practice material",
            Creator = Brand,
            Producer = Brand,
            CreationDate = DateTimeOffset.UtcNow,
            ModifiedDate = DateTimeOffset.UtcNow,
        });

    private static string Profession(AiccWrContent c, AiccLibVersionContext ctx) => string.IsNullOrWhiteSpace(c.Profession) ? ctx.Asset.Profession ?? string.Empty : c.Profession!;

    /// <param name="candidate">True for a page a candidate is handed (the Writing case-notes sheet and answer sheet, the Speaking candidate card): its footer names the version only,
    /// never the content hash or an approver.</param>
    /// <param name="onePage">True for a Speaking hand-out card (candidate or role-player) and the Writing model answer: it must stay ONE A4 page, so content
    /// that would overflow is scaled down to fit instead of running onto a second, nearly empty page.</param>
    /// <param name="fontSize">The body text size. Only the Writing case-notes sheet changes it, to stay within two pages.</param>
    private static void Frame(PageDescriptor page, string area, string profession, string label, AiccLibVersionContext ctx, Action<ColumnDescriptor> content,
        bool candidate = false, bool onePage = false, float fontSize = 10.5f, bool clean = false)
    {
        page.Size(PageSizes.A4);
        page.Margin(34);
        // Ligatures off, exactly as the other exports do, so the PDF text layer reads back cleanly.
        page.DefaultTextStyle(t => t.FontSize(fontSize).FontFamily("Lato").FontColor(Ink).DisableFontFeature("clig").DisableFontFeature("liga"));
        // `clean`: laid out as the approved candidate copy for measuring only (never returned as a file).
        var draft = !clean && IsDraft(ctx);
        // A review copy of an unapproved draft: a diagonal mark behind the text (as the learner PDFs do) plus a red banner at the top of every page.
        if (draft)
            page.Background().AlignCenter().AlignMiddle().Rotate(-30).Text("DRAFT - NOT APPROVED").FontSize(60).Bold().FontColor(Colors.Red.Lighten4);
        // The banner sits in the page header, so a review copy carries it on every page, not only the first.
        page.Header().Column(head =>
        {
            head.Item().Background(Deep).PaddingVertical(9).PaddingHorizontal(12).Row(r =>
            {
                r.RelativeItem().Text(area.ToUpperInvariant()).FontSize(15).Bold().FontColor(Colors.White);
                r.AutoItem().AlignRight().Text($"{profession}  |  {label}").FontSize(10).FontColor(Colors.White);
            });
            if (draft)
                head.Item().PaddingTop(6).Background(AlertBg).Border(1).BorderColor(Alert).Padding(6)
                    .Text("DRAFT FOR REVIEW. Not approved. For checking on paper only: do not give it to a candidate or publish it.").Bold().FontColor(Alert);
        });
        var body = page.Content().PaddingTop(14);
        (onePage ? body.ScaleToFit() : body).Column(content);
        // The three Speaking outputs of one version (candidate card, role-player card, persona) carry the same short id, so a printed set can be matched.
        var setId = area == "Speaking" ? " Version ID " + (ctx.Version.Id.Length > 8 ? ctx.Version.Id[..8] : ctx.Version.Id) + "." : string.Empty;
        page.Footer().Column(f =>
        {
            f.Item().LineHorizontal(0.5f).LineColor(Edge);
            f.Item().PaddingTop(4).Row(r =>
            {
                r.RelativeItem().Text(t =>
                {
                    t.DefaultTextStyle(x => x.FontSize(7.5f).FontColor(Grey));
                    t.Span($"{Brand}. {Disclaimer} {Provenance(ctx, candidate)}{setId}");
                });
                r.AutoItem().Text(t =>
                {
                    t.DefaultTextStyle(x => x.FontSize(7.5f).FontColor(Grey));
                    t.Span("Page ");
                    t.CurrentPageNumber();
                    t.Span(" of ");
                    t.TotalPages();
                });
            });
        });
    }

    private static string Provenance(AiccLibVersionContext ctx, bool candidate = false)
    {
        // A candidate's page carries a neutral version label only: no content hash, no status and no approver's name.
        if (candidate)
            return (IsDraft(ctx) ? "DRAFT FOR REVIEW, NOT APPROVED. " : string.Empty) + "Version " + ctx.Version.VersionNumber.ToString(CultureInfo.InvariantCulture) + ".";
        if (IsDraft(ctx))
        {
            var draftHash = ctx.Version.ContentHash.Length >= 10 ? ctx.Version.ContentHash[..10] : ctx.Version.ContentHash;
            return string.Create(CultureInfo.InvariantCulture, $"DRAFT FOR REVIEW, NOT APPROVED. Version {ctx.Version.VersionNumber} (ref {draftHash}), status {ctx.Version.Status.Replace('_', ' ')}.");
        }

        var approved = ctx.Approvals.Where(a => a.Decision is "approved" or "override").OrderBy(a => a.Ordinal).ToList();
        var by = approved.Count == 0
            ? string.Empty
            : " Approved by " + string.Join(" and ", approved.Select(a => a.ApproverName)) + (approved.Any(a => a.Decision == "override") ? " (with a documented override)" : string.Empty) + ".";
        var hash = ctx.Version.ContentHash.Length >= 10 ? ctx.Version.ContentHash[..10] : ctx.Version.ContentHash;
        return string.Create(CultureInfo.InvariantCulture, $"Version {ctx.Version.VersionNumber} (ref {hash}).{by}");
    }

    // A box that would split with less than this much room left on the page starts on the next page, so a heading never ends a page alone (S-01).
    private const float KeepWithBody = 110;

    private static void Box(IContainer container, string heading, Action<ColumnDescriptor> body)
        => container.EnsureSpace(KeepWithBody).Border(1).BorderColor(Edge).Column(col =>
        {
            col.Item().Background(Lavender).PaddingVertical(5).PaddingHorizontal(10).Text(heading).Bold().FontColor(Deep);
            col.Item().Padding(10).Column(body);
        });

    private static IContainer HeadCell(IContainer c) => c.Background(Lavender).PaddingVertical(4).PaddingHorizontal(6);

    private static IContainer BodyCell(IContainer c) => c.BorderBottom(0.5f).BorderColor(Edge).PaddingVertical(4).PaddingHorizontal(6);
}

/// <summary>What the Writing task box prints after the stored instruction.</summary>
public sealed record AiccWrTaskSheetPlan(IReadOnlyList<string> AnswerLines, bool PrintAnswerHeading, bool PrintRecipient, bool PrintPurpose);

/// <summary>
/// The standard OET answer instructions the platform prints under every Writing task, and the pure rule that prints each one exactly once (production QA,
/// 5 Dec 2026: older stored instructions already carried them, so the sheet showed them twice). The printer and the duplicate check share this one list.
/// </summary>
public static class AiccWrTaskSheet
{
    public const string AnswerHeading = "In your answer:";

    public static IReadOnlyList<string> StandardLines(int min, int max) =>
    [
        "Expand the relevant notes into complete sentences. Do not use note form.",
        "Do not include irrelevant information.",
        "Use letter format.",
        string.Create(CultureInfo.InvariantCulture, $"The body of the letter should be about {min} to {max} words long."),
    ];

    // How each standard line is recognised in a stored instruction, in the same order. The wording varies, so a key phrase decides. Matched on the
    // normalised text (lower case, letters and digits only, single spaces, padded with a space at each end).
    private static readonly Regex[] Signatures =
    [
        new(@" (?:complete sentences|note form) ", RegexOptions.CultureInvariant),
        new(@" irrelevant information ", RegexOptions.CultureInvariant),
        new(@" letter format ", RegexOptions.CultureInvariant),
        new(@" \d{2,3} (?:to |and )?\d{2,3} words | words long ", RegexOptions.CultureInvariant),
    ];

    private static readonly Regex NonWord = new(@"[^a-z0-9]+", RegexOptions.CultureInvariant);

    private static string Normalise(string? text) => " " + NonWord.Replace((text ?? string.Empty).ToLowerInvariant(), " ").Trim() + " ";

    public static AiccWrTaskSheetPlan Plan(string? instruction, IReadOnlyList<string> recipient, string? purpose, int min, int max)
    {
        var text = Normalise(instruction);
        var standard = StandardLines(min, max);
        var lines = new List<string>();
        for (var i = 0; i < standard.Count; i++)
            if (!Signatures[i].IsMatch(text)) lines.Add(standard[i]);
        var heading = lines.Count > 0 && !text.Contains(" in your answer ", StringComparison.Ordinal);
        var printRecipient = recipient.Count > 0 && !recipient.All(line => text.Contains(Normalise(line), StringComparison.Ordinal));
        var printPurpose = !string.IsNullOrWhiteSpace(purpose) && !text.Contains(Normalise(purpose), StringComparison.Ordinal);
        return new AiccWrTaskSheetPlan(lines, heading, printRecipient, printPurpose);
    }
}

/// <summary>The candidate case-notes sheet's layout (owner acceptance brief 7 Dec 2026). <c>Problem</c> is null when it is publication-ready.</summary>
public sealed record AiccWrCaseNotesLayout(float Size, int Pages, int LastPageFillPercent, bool Ready, string? Problem);
