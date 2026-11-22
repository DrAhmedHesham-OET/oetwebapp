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
    /// <param name="kind">case-notes, model-answer or pack.</param>
    /// <param name="reviewCopy">True to allow an unapproved version, printed as a watermarked review copy. An approved version always gives the clean file.</param>
    Task<AiccOetPdfFile> WritingAsync(string versionId, string kind, bool reviewCopy, AiccActor actor, CancellationToken ct);

    /// <param name="kind">candidate, interlocutor or pack.</param>
    /// <param name="reviewCopy">True to allow an unapproved version, printed as a watermarked review copy. An approved version always gives the clean file.</param>
    Task<AiccOetPdfFile> SpeakingAsync(string versionId, string kind, bool reviewCopy, AiccActor actor, CancellationToken ct);
}

public sealed class AiccOetPdfService(IAiccLibExporter exporter, LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit) : IAiccOetPdfService
{
    public async Task<AiccOetPdfFile> WritingAsync(string versionId, string kind, bool reviewCopy, AiccActor actor, CancellationToken ct)
    {
        var k = (kind ?? string.Empty).Trim().ToLowerInvariant();
        if (k is not ("case-notes" or "model-answer" or "pack"))
            throw ApiException.Validation("aicc_pdf_kind_invalid", "Choose case-notes, model-answer or pack.");
        var ctx = reviewCopy ? await exporter.LoadReviewContextAsync(versionId, ct) : await exporter.LoadApprovedContextAsync(versionId, ct);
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
            _ => AiccOetPdf.WritingPack(content, ctx),
        };
        await RecordAsync(actor, versionId, "writing", k, AiccOetPdf.IsDraft(ctx), ct);
        return new AiccOetPdfFile(bytes, FileName(ctx, k));
    }

    public async Task<AiccOetPdfFile> SpeakingAsync(string versionId, string kind, bool reviewCopy, AiccActor actor, CancellationToken ct)
    {
        var k = (kind ?? string.Empty).Trim().ToLowerInvariant();
        if (k is not ("candidate" or "interlocutor" or "pack"))
            throw ApiException.Validation("aicc_pdf_kind_invalid", "Choose candidate, interlocutor or pack.");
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
            _ => AiccOetPdf.SpeakingPack(scenario, pair, ctx),
        };
        await RecordAsync(actor, versionId, "speaking", k, AiccOetPdf.IsDraft(ctx), ct);
        return new AiccOetPdfFile(bytes, FileName(ctx, k));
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
    private const string Brand = "OET with Dr Hesham";
    private const string Disclaimer = "Original practice material. Not an official OET test document.";

    static AiccOetPdf()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    /// <summary>True for a version that is not approved, staged or published: only the review-copy path can load one, so the file is marked as a draft.</summary>
    internal static bool IsDraft(AiccLibVersionContext ctx) => !AiccLibStatuses.IsExportable(ctx.Version.Status);

    // ── Writing ─────────────────────────────────────────────────────────────

    public static byte[] WritingCaseNotes(AiccWrContent c, AiccLibVersionContext ctx)
        => Build(ctx, "Writing case notes", d => d.Page(page => AddCaseNotes(page, c, ctx))).GeneratePdf();

    public static byte[] WritingModelAnswer(AiccWrContent c, AiccLibVersionContext ctx)
        => Build(ctx, "Writing model answer", d => d.Page(page => AddModelAnswer(page, c, ctx))).GeneratePdf();

    public static byte[] WritingPack(AiccWrContent c, AiccLibVersionContext ctx)
        => Build(ctx, "Writing practice pack", d =>
        {
            d.Page(page => AddCaseNotes(page, c, ctx));
            d.Page(page => AddAnswerSheet(page, c, ctx));
            d.Page(page => AddModelAnswer(page, c, ctx));
        }).GeneratePdf();

    private static void AddCaseNotes(PageDescriptor page, AiccWrContent c, AiccLibVersionContext ctx)
    {
        var min = Tunables.AiccWrWordMin.Value;
        var max = Tunables.AiccWrWordMax.Value;
        Frame(page, "Writing", Profession(c, ctx), "Case notes and task", ctx, col =>
        {
            col.Spacing(12);
            col.Item().Text("Read the case notes below, then complete the writing task that follows.").Italic().FontColor(Grey);
            col.Item().Element(e => Box(e, "Case notes", body =>
            {
                body.Spacing(4);
                foreach (var note in c.Notes) body.Item().Row(r =>
                {
                    r.ConstantItem(14).Text("•");
                    r.RelativeItem().Text(note.Text).LineHeight(1.3f);
                });
            }));
            col.Item().Element(e => Box(e, "Writing task", body =>
            {
                body.Spacing(6);
                if (!string.IsNullOrWhiteSpace(c.Task.Instruction)) body.Item().Text(c.Task.Instruction!).LineHeight(1.35f);
                if (!string.IsNullOrWhiteSpace(c.Task.TodayDate)) body.Item().Text(t => { t.Span("Today's date: ").Bold(); t.Span(c.Task.TodayDate!); });
                body.Item().PaddingTop(4).Text("In your answer:").Bold();
                foreach (var line in new[]
                {
                    "Expand the relevant notes into complete sentences. Do not use note form.",
                    "Do not include irrelevant information.",
                    "Use letter format.",
                    $"The body of the letter should be about {min} to {max} words long.",
                })
                    body.Item().Row(r =>
                    {
                        r.ConstantItem(14).Text("•");
                        r.RelativeItem().Text(line);
                    });
            }));
        });
    }

    private static void AddAnswerSheet(PageDescriptor page, AiccWrContent c, AiccLibVersionContext ctx)
        => Frame(page, "Writing", Profession(c, ctx), "Answer sheet", ctx, col =>
        {
            col.Spacing(0);
            col.Item().PaddingBottom(8).Text("Write your answer on the lines below.").Italic().FontColor(Grey);
            // A review copy carries a banner, so it has fewer lines and still fits one page.
            for (var i = 0; i < (IsDraft(ctx) ? 28 : 31); i++) col.Item().Height(22).BorderBottom(0.5f).BorderColor(Edge);
        });

    private static void AddModelAnswer(PageDescriptor page, AiccWrContent c, AiccLibVersionContext ctx)
    {
        var letter = c.ModelAnswer!;
        var bodyWords = AiccWrWordCount.BodyWords(letter);
        Frame(page, "Writing", Profession(c, ctx), "Model answer", ctx, col =>
        {
            col.Spacing(10);
            var typeLabel = AiccWrPrompts.LetterTypeLabel(c.LetterType);
            if (typeLabel.Length > 0) typeLabel = char.ToUpperInvariant(typeLabel[0]) + typeLabel[1..];
            col.Item().Text($"{typeLabel} - {bodyWords} words in the body of the letter").FontColor(Grey);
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
                col.Item().Text("The case-note lines are numbered in the order they appear on the case-notes sheet.").FontSize(8.5f).FontColor(Grey);
            }
        });
    }

    // ── Speaking ────────────────────────────────────────────────────────────

    public static byte[] SpeakingCandidate(AiccSpScenario s, AiccSpCandidateCardView card, AiccLibVersionContext ctx)
        => Build(ctx, "Speaking candidate card", d => d.Page(page => AddCandidateCard(page, s, card, ctx))).GeneratePdf();

    public static byte[] SpeakingInterlocutor(AiccSpScenario s, AiccSpInterlocutorCardView card, AiccLibVersionContext ctx)
        => Build(ctx, "Speaking interlocutor card", d => d.Page(page => AddInterlocutorCard(page, s, card, ctx))).GeneratePdf();

    public static byte[] SpeakingPack(AiccSpScenario s, AiccSpCardPair pair, AiccLibVersionContext ctx)
        => Build(ctx, "Speaking practice pack", d =>
        {
            d.Page(page => Frame(page, "Speaking", s.Profession, "Role-play practice pack", ctx, col =>
            {
                col.Spacing(10);
                col.Item().Text(s.Title).FontSize(18).Bold().FontColor(Deep);
                col.Item().Text($"{s.Setting} - {s.CardType.Replace('_', ' ')} - {s.Difficulty}").FontColor(Grey);
                col.Item().Element(e => Box(e, "How to use this pack", body =>
                {
                    body.Spacing(4);
                    foreach (var step in new[]
                    {
                        "Give the candidate card to the candidate. Keep the interlocutor card for yourself: it is for tutors and role-players only.",
                        "Suggested timing: about 3 minutes for the candidate to read the card and prepare, then about 5 minutes for the role play.",
                        "The role-player follows the interlocutor card: stays in character, answers what is asked and reveals hidden information only as the card allows.",
                        "Do not coach during the role play. Give feedback afterwards.",
                    })
                        body.Item().Row(r =>
                        {
                            r.ConstantItem(14).Text("•");
                            r.RelativeItem().Text(step).LineHeight(1.3f);
                        });
                }));
                col.Item().Element(e => Box(e, "In this pack", body =>
                {
                    body.Item().Text("Page 2: candidate card (hand out).\nPage 3: interlocutor card (confidential).").LineHeight(1.4f);
                }));
            }));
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
        });

    private static void AddInterlocutorCard(PageDescriptor page, AiccSpScenario s, AiccSpInterlocutorCardView card, AiccLibVersionContext ctx)
        => Frame(page, "Speaking", s.Profession, "Role play: interlocutor card", ctx, col =>
        {
            col.Spacing(10);
            col.Item().Background(AlertBg).Border(1).BorderColor(Alert).Padding(8)
                .Text("Confidential. For tutors and role-players only. Never give this card to the candidate.").Bold().FontColor(Alert);
            col.Item().Element(e => Box(e, "Interlocutor card", body =>
            {
                body.Spacing(6);
                body.Item().Text(t => { t.Span("Setting: ").Bold(); t.Span(card.Setting); });
                body.Item().Text(t => { t.Span("You play: ").Bold(); t.Span(card.Role); });
                body.Item().Text(card.Background).LineHeight(1.4f);
                body.Item().PaddingTop(4).Text("Prompts to cover:").Bold();
                var n = 0;
                foreach (var prompt in card.Prompts)
                    body.Item().Row(r =>
                    {
                        r.ConstantItem(18).Text($"{++n}.");
                        r.RelativeItem().Text(prompt.Text).LineHeight(1.35f);
                    });
            }));
            col.Item().Element(e => Box(e, "Patient persona", body =>
            {
                body.Spacing(4);
                void Line(string label, string? value)
                {
                    if (!string.IsNullOrWhiteSpace(value)) body.Item().Text(t => { t.Span(label + ": ").Bold(); t.Span(value!); });
                }

                void List(string label, IReadOnlyList<string> values)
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

                var p = card.Persona;
                Line("Opening line", p.OpeningLine);
                Line("Emotional stance", p.EmotionalStance);
                Line("Communication style", p.CommunicationStyle);
                Line("Health literacy", p.HealthLiteracy);
                List("Fears and concerns", p.Fears);
                List("Points of resistance", p.ResistancePoints);
                List("Softens when", p.SofteningConditions);
                Line("Expected progress", p.ExpectedProgress);
                Line("Ending", p.Ending);
            }));
            if (card.HiddenFacts.Count > 0)
                col.Item().Element(e => Box(e, "Hidden information and when to reveal it", body =>
                {
                    body.Spacing(4);
                    foreach (var fact in card.HiddenFacts)
                        body.Item().Row(r =>
                        {
                            r.ConstantItem(14).Text("•");
                            r.RelativeItem().Text(t =>
                            {
                                t.Span(fact.Text);
                                t.Span("  [" + AiccSpDisclosure.Describe(fact.Disclosure, fact.Trigger) + "]").FontColor(Grey);
                            });
                        });
                }));
            if (card.ProhibitedActions.Count > 0)
                col.Item().Element(e => Box(e, "Do not", body =>
                {
                    foreach (var action in card.ProhibitedActions)
                        body.Item().Row(r =>
                        {
                            r.ConstantItem(14).Text("•");
                            r.RelativeItem().Text(action);
                        });
                }));
            col.Item().Text(card.ExamNoCoaching ? "Exam mode: no coaching and no hidden hints." : "Coaching is not forbidden on this card: fix this before release.").Italic().FontColor(Grey);
        });

    // ── Shared layout ───────────────────────────────────────────────────────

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

    private static void Frame(PageDescriptor page, string area, string profession, string label, AiccLibVersionContext ctx, Action<ColumnDescriptor> content)
    {
        page.Size(PageSizes.A4);
        page.Margin(34);
        // Ligatures off, exactly as the other exports do, so the PDF text layer reads back cleanly.
        page.DefaultTextStyle(t => t.FontSize(10.5f).FontFamily("Lato").FontColor(Ink).DisableFontFeature("clig").DisableFontFeature("liga"));
        var draft = IsDraft(ctx);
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
        page.Content().PaddingTop(14).Column(content);
        page.Footer().Column(f =>
        {
            f.Item().LineHorizontal(0.5f).LineColor(Edge);
            f.Item().PaddingTop(4).Row(r =>
            {
                r.RelativeItem().Text(t =>
                {
                    t.DefaultTextStyle(x => x.FontSize(7.5f).FontColor(Grey));
                    t.Span($"{Brand}. {Disclaimer} {Provenance(ctx)}");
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

    private static string Provenance(AiccLibVersionContext ctx)
    {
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

    private static void Box(IContainer container, string heading, Action<ColumnDescriptor> body)
        => container.Border(1).BorderColor(Edge).Column(col =>
        {
            col.Item().Background(Lavender).PaddingVertical(5).PaddingHorizontal(10).Text(heading).Bold().FontColor(Deep);
            col.Item().Padding(10).Column(body);
        });

    private static IContainer HeadCell(IContainer c) => c.Background(Lavender).PaddingVertical(4).PaddingHorizontal(6);

    private static IContainer BodyCell(IContainer c) => c.BorderBottom(0.5f).BorderColor(Edge).PaddingVertical(4).PaddingHorizontal(6);
}
