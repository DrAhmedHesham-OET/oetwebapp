using System.Text.Json.Nodes;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static OetLearner.Api.Services.AiCommandCentre.ReadingFactory.AiccRdText;

namespace OetLearner.Api.Services.AiCommandCentre.ReadingFactory;

/// <summary>The two printable files of a draft part: the candidate question paper (text booklet, question paper, answer sheet) and the tutor pack
/// (keys, evidence, solver results, matrix). A version that is not approved carries the DRAFT mark on every page.</summary>
internal static class AiccRdPdf
{
    // Character counts that fit well inside one A4 page, so a block kept whole can never be taller than the page.
    private const int ExtractKeptWhole = 1500, EntryKeptWhole = 3000;

    static AiccRdPdf()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static byte[] Candidate(JsonObject candidate, bool draft)
    {
        var title = Str(candidate, "title") ?? "Reading";
        var questions = Objects(candidate["questions"]);
        // A listening candidate file never carries the script: it holds the question paper and the answer sheet only.
        var listening = AiccRd.IsListening(Str(candidate, "skill"));
        // Parts B and C print each text followed by its own questions; Part A keeps the separate text booklet.
        var paired = questions.Any(q => Str(q, "text") is not null);
        return Document.Create(document =>
        {
            if (listening)
            {
                document.Page(page => Frame(page, title + " - Question paper", draft, column =>
                {
                    if (Str(candidate, "rubric") is { Length: > 0 } rubric) column.Item().Text(rubric);
                    foreach (var recording in questions.GroupBy(q => Str(q, "text") ?? ""))
                    {
                        var asked = recording.ToList();
                        var heading = Str(asked[0], "heading") ?? "";
                        // The recording's name, instruction and first question stay together, so none of them is left at the foot of a page.
                        column.Item().PaddingTop(10).ShowEntire().Column(start =>
                        {
                            start.Item().Text(recording.Key).FontSize(12).Bold();
                            if (Str(asked[0], "context") is { Length: > 0 } context) start.Item().Text(context);
                            start.Item().Text(Instruction(Str(asked[0], "type") ?? "", listening: true)).Italic();
                            if (heading.Length > 0) start.Item().PaddingTop(6).Text(heading).Bold();
                            Ask(start, asked[0]);
                        });
                        column.Item().Height(8);
                        foreach (var question in asked.Skip(1))
                        {
                            if (Str(question, "heading") is { Length: > 0 } next && next != heading)
                            {
                                heading = next;
                                column.Item().PaddingTop(6).Text(next).Bold();
                            }

                            Ask(column, question);
                            // Room to write while the recording plays.
                            column.Item().Height(8);
                        }
                    }

                    if (Str(candidate, "closing") is { Length: > 0 } closing) column.Item().PaddingTop(10).Text(closing).Bold();
                }));
            }
            else if (paired)
            {
                document.Page(page => Frame(page, title, draft, column =>
                {
                    foreach (var text in Objects(candidate["texts"]))
                    {
                        var own = questions.Where(q => Str(q, "text") == Str(text, "label")).ToList();
                        // A short extract (Part B) stays on one page with its question; a long text flows as usual.
                        var item = column.Item();
                        ((Str(text, "body")?.Length ?? 0) <= ExtractKeptWhole ? item.ShowEntire() : item).Column(block =>
                        {
                            block.Spacing(4);
                            Passage(block, text);
                            if (own.Count == 0) return;
                            block.Item().PaddingTop(8).Text(Instruction(Str(own[0], "type") ?? "")).Italic();
                            foreach (var question in own) Ask(block, question);
                        });
                    }
                }));
            }
            else
            {
                document.Page(page => Frame(page, title + " - Text booklet", draft, column =>
                {
                    var texts = Objects(candidate["texts"]).ToList();
                    for (var i = 0; i < texts.Count; i++)
                    {
                        if (texts.Count == 4 && i == 2) column.Item().PageBreak();
                        column.Item().Column(block =>
                        {
                            block.Spacing(1);
                            Passage(block, texts[i], booklet: true);
                        });
                    }
                }, margin: 28));
                document.Page(page => Frame(page, title + " - Question paper", draft, column =>
                {
                    foreach (var group in questions.GroupBy(q => Str(q, "type") ?? ""))
                    {
                        column.Item().PaddingTop(8).Text($"Questions {Str(group.First(), "number")} to {Str(group.Last(), "number")}").Bold();
                        column.Item().Text(Instruction(group.Key)).Italic();
                        foreach (var question in group) Ask(column, question);
                    }
                }));
            }

            document.Page(page => Frame(page, title + " - Answer sheet", draft, column =>
            {
                column.Item().PaddingBottom(8).Text("Name: ______________________________");
                foreach (var question in questions)
                    column.Item().Height(24).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).AlignBottom().Text($"{Str(question, "number")}.");
            }));
        }).GeneratePdf();
    }

    /// <summary>The Listening audio script, speech only, no keys. The platform's script reader splits it on the "Part X" lines and the narrator's
    /// lines, and shows every other line to the learner, so it carries no page header or footer.</summary>
    public static byte[] Script(IReadOnlyList<JsonObject> parts, bool draft)
        => Document.Create(document => document.Page(page => Frame(page, "Audio script", draft, column =>
        {
            foreach (var part in parts)
            {
                var letter = AiccRdReport.PartOf(part).Letter;
                column.Item().PaddingTop(10).Text("Part " + letter).FontSize(12).Bold();
                var texts = Objects(part["texts"]);
                for (var i = 0; i < texts.Count; i++)
                {
                    // A heading such as "Consultation 1: ..." would be read as a speaker. The second extract of Parts A and C is
                    // announced in the words the reader looks for.
                    var line = i != 1 || letter == "B" ? $"Extract {i + 1}."
                        : letter == "A" ? "Now look at the notes for extract two." : "Now look at extract two.";
                    column.Item().PaddingTop(6).Text("N: " + line);
                    Body(column, Str(texts[i], "body"));
                }
            }
        }, furniture: false))).GeneratePdf();

    /// <summary>The Listening answer key, for staff only.</summary>
    public static byte[] AnswerKey(IReadOnlyList<JsonObject> parts, bool draft)
        => Document.Create(document => document.Page(page => Frame(page, "Answer key", draft, column =>
        {
            foreach (var item in parts.SelectMany(p => Objects(p["items"]).OrderBy(i => Int(i, "number"))))
            {
                var accepted = item["revised"]?["accepted"] is JsonArray { Count: > 0 } a ? "  (also accepted: " + string.Join("; ", a.Select(x => x?.ToString())) + ")" : "";
                column.Item().Text($"{Str(item, "number")}.  {Str(item["revised"], "key")}{accepted}");
            }
        }))).GeneratePdf();

    private static void Passage(ColumnDescriptor column, JsonObject text, bool booklet = false)
    {
        // A heading keeps a few lines of its text with it.
        column.Item().PaddingTop(6).EnsureSpace(70).Text($"{Str(text, "label")}: {Str(text, "title")}").FontSize(12).Bold();
        Body(column, Str(text, "body"), booklet);
    }

    private static void Ask(ColumnDescriptor column, JsonObject question)
        // One block, so a page break never separates a question from its options.
        => column.Item().ShowEntire().Column(block =>
        {
            block.Spacing(4);
            block.Item().Text($"{Str(question, "number")}.  {Str(question, "stem")}");
            if (question["options"] is JsonObject options) Choices(block, options);
        });

    private static void Choices(ColumnDescriptor column, JsonObject options)
    {
        foreach (var option in options)
            column.Item().PaddingLeft(20).Text($"{option.Key}   {option.Value}");
    }

    public static byte[] Tutor(JsonObject paper, AiccRdResult? result, bool draft)
        => Document.Create(document =>
        {
            document.Page(page => Frame(page, "Tutor pack - keys and evidence", draft, column =>
            {
                column.Item().Text($"{Str(paper, "paper_id")}: {Str(paper, "title")}");
                column.Item().Text("Verdict: " + (result?.Verdict ?? AiccRdReport.NotRun)).Bold();
                if (paper["cost"] is JsonObject cost)
                    column.Item().Text($"Cost of this part: {Str(cost, "model_calls")} model calls, estimated USD {Str(cost, "estimated_usd")}"
                                       + (Str(cost, "actual_charge_usd") is { Length: > 0 } paid ? $", charged USD {paid}." : ", no charge reported by a provider."));
                var items = Objects(paper["items"]);
                foreach (var item in items)
                {
                    // One block per question, so its key and reasons stay under it. An unusually long one may still break:
                    // kept whole it could outgrow a page and fail the export.
                    var revised = item["revised"] as JsonObject;
                    var gs = item["gs"] as JsonObject;
                    var summary = AiccRdReport.SolveSummary(item);
                    var size = new[] { revised, item["distractors"], item["evidence"] }.Sum(n => n?.ToJsonString().Length ?? 0) + (Str(item, "rationale")?.Length ?? 0) + summary.Length;
                    var entry = column.Item().PaddingTop(6);
                    (size <= EntryKeptWhole ? entry.ShowEntire() : entry.EnsureSpace(60)).Column(block =>
                    {
                        block.Spacing(4);
                        var accepted = revised?["accepted"] is JsonArray { Count: > 0 } a ? "  (also accepted: " + string.Join("; ", a.Select(x => x?.ToString())) + ")" : "";
                        block.Item().Text($"{Str(item, "number")}.  {Str(revised, "stem")}").Bold();
                        if (revised?["options"] is JsonObject choices) Choices(block, choices);
                        block.Item().Text($"Key: {Str(revised, "key")}{accepted}");
                        if (Str(item, "rationale") is { Length: > 0 } why) block.Item().Text("Why: " + why);
                        foreach (var reason in DistractorReasons(item)) block.Item().PaddingLeft(20).Text(reason);
                        block.Item().Text($"Evidence ({Str(item["evidence"], "location")}): \"{Str(item["evidence"], "quote")}\"");
                        block.Item().Text("Independent solve: " + summary);
                        if (gs?["leakage"] is JsonObject leak)
                            block.Item().Text("Question-only guess: " + AiccRdReport.ReviewAnswer(item, leak, blind: true));
                    });
                }

                column.Item().PageBreak();
                var part = AiccRdReport.PartOf(paper);
                column.Item().Text($"Score sheet for {part.SkillName} Part {part.Letter}").Bold();
                column.Item().Text("Award one mark for each correct answer. Accept the listed alternatives.");
                foreach (var item in items)
                    column.Item().Text($"Question {Str(item, "number")}       _____ / 1");
                column.Item().Text($"Part {part.Letter} total       _____ / {items.Count}").Bold();
                if (part.Letter == "C")
                    column.Item().Text("Complete paper only       A _____ + B _____ + C _____ = _____ / 42");
                column.Item().PageBreak();
                if (part.Listening) column.Item().Text("Scripts (never shown to candidates)").Bold();
                foreach (var text in Objects(paper["texts"])) Passage(column, text);
            }));
            if (result is not null)
                document.Page(page => Frame(page, "Checks and rule coverage matrix", draft, column =>
                {
                    Table(column, result.Checks.Select(c => new[] { c.Key, c.Result, c.Detail }).Prepend(new[] { "Check", "Result", "Detail" }).ToList());
                    Table(column, result.Matrix.Select(r => new[] { r.Id, r.Stage, r.Severity, r.Method, r.Result, r.Note })
                        .Prepend(new[] { "Rule", "Stage", "Severity", "Method", "Result", "Note" }).ToList());
                }));
        }).GeneratePdf();

    private static string Instruction(string type, bool listening = false) => type switch
    {
        AiccRd.Matching => "Write the letter of the text (A, B, C or D) that answers each question.",
        AiccRd.Gap => "Complete the notes with the word or short phrase you hear.",
        "MultipleChoice3" when listening => "Choose the answer (A, B or C) that fits best according to what you hear.",
        "MultipleChoice3" => "Choose the answer (A, B or C) that fits best according to the text.",
        "MultipleChoice4" => "Choose the answer (A, B, C or D) that fits best according to the text.",
        "SentenceCompletion" => "Complete each sentence with a word or short phrase from one of the texts.",
        _ => "Answer each question with a word or short phrase from one of the texts.",
    };

    private static void Frame(PageDescriptor page, string heading, bool draft, Action<ColumnDescriptor> content, bool furniture = true, float margin = 36)
    {
        page.Size(PageSizes.A4);
        page.Margin(margin);
        // Ligatures off so the PDF text layer reads back cleanly, as in the other exports.
        page.DefaultTextStyle(t => t.FontSize(10).FontFamily("Lato").DisableFontFeature("clig").DisableFontFeature("liga"));
        if (draft) page.Background().AlignCenter().AlignMiddle().Rotate(-30).Text("DRAFT - NOT APPROVED").FontSize(60).Bold().FontColor(Colors.Red.Lighten4);
        page.Content().Column(column =>
        {
            column.Spacing(4);
            content(column);
        });
        if (!furniture) return;
        page.Header().PaddingBottom(8).Text(draft ? heading + "   [DRAFT - NOT APPROVED]" : heading).FontSize(13).Bold();
        page.Footer().PaddingTop(8).AlignRight().Text(t =>
        {
            t.DefaultTextStyle(x => x.FontSize(7.5f));
            t.Span("OET with Dr Ahmed Hesham. Original practice material. Page ");
            t.CurrentPageNumber();
        });
    }

    /// <summary>A passage's Markdown as far as the texts use it: paragraphs, bullets, headings and simple tables.</summary>
    private static void Body(ColumnDescriptor column, string? body, bool booklet = false)
    {
        var lines = (body ?? "").Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('|'))
            {
                var rows = new List<string[]>();
                for (; i < lines.Length && lines[i].Trim().StartsWith('|'); i++)
                {
                    var cells = lines[i].Trim().Trim('|').Split('|').Select(Clean).ToArray();
                    if (!cells.All(c => c.All(ch => ch is '-' or ':'))) rows.Add(cells);
                }

                i--;
                if (rows.Count > 0) Table(column, rows, booklet);
                continue;
            }

            if (line.StartsWith('#'))
            {
                column.Item().PaddingTop(2).EnsureSpace(45).Text(Clean(line.TrimStart('#'))).Bold();
                continue;
            }

            var bullet = line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal);
            column.Item().Text(bullet ? "•  " + Clean(line[2..]) : Clean(line));
        }
    }

    private static string Clean(string value) => value.Replace("**", "").Replace("`", "").Trim();

    private static void Table(ColumnDescriptor column, IReadOnlyList<string[]> rows, bool booklet = false)
    {
        var width = rows.Max(r => r.Length);
        column.Item().PaddingVertical(4).Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                for (var i = 0; i < width; i++)
                {
                    var longest = booklet ? rows.Max(row => i < row.Length ? row[i].Length : 0) : 0;
                    columns.RelativeColumn(booklet ? MathF.Sqrt(Math.Clamp(longest, 10, 160)) : 1);
                }
            });
            // The first row is the heading row: printed again on each new page. A row is never cut across two pages.
            var verticalPadding = booklet ? 1.5f : 3f;
            table.Header(header =>
            {
                for (var i = 0; i < width; i++) Cell(header.Cell(), rows[0], i, verticalPadding, head: true);
            });
            foreach (var row in rows.Skip(1))
                for (var i = 0; i < width; i++) Cell(table.Cell(), row, i, verticalPadding);
        });
    }

    private static void Cell(IContainer cell, string[] row, int i, float verticalPadding, bool head = false)
    {
        var value = i < row.Length ? row[i] : "";
        var box = cell.Border(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingHorizontal(3).PaddingVertical(verticalPadding);
        // A very long cell may still break: kept whole it could outgrow a page and fail the export.
        var text = (value.Length <= 400 ? box.ShowEntire() : box).Text(value);
        if (head) text.Bold();
    }
}
