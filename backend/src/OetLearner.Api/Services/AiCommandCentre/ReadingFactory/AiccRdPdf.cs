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
                        Passage(column, text);
                        var own = questions.Where(q => Str(q, "text") == Str(text, "label")).ToList();
                        if (own.Count == 0) continue;
                        column.Item().PaddingTop(8).Text(Instruction(Str(own[0], "type") ?? "")).Italic();
                        foreach (var question in own) Ask(column, question);
                    }
                }));
            }
            else
            {
                document.Page(page => Frame(page, title + " - Text booklet", draft, column =>
                {
                    foreach (var text in Objects(candidate["texts"])) Passage(column, text);
                }));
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

    private static void Passage(ColumnDescriptor column, JsonObject text)
    {
        column.Item().PaddingTop(6).Text($"{Str(text, "label")}: {Str(text, "title")}").FontSize(12).Bold();
        Body(column, Str(text, "body"));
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
                foreach (var item in Objects(paper["items"]))
                {
                    var revised = item["revised"] as JsonObject;
                    var gs = item["gs"] as JsonObject;
                    var accepted = revised?["accepted"] is JsonArray { Count: > 0 } a ? "  (also accepted: " + string.Join("; ", a.Select(x => x?.ToString())) + ")" : "";
                    column.Item().PaddingTop(6).Text($"{Str(item, "number")}.  {Str(revised, "stem")}").Bold();
                    if (revised?["options"] is JsonObject choices) Choices(column, choices);
                    column.Item().Text($"Key: {Str(revised, "key")}{accepted}");
                    if (Str(item, "rationale") is { Length: > 0 } why) column.Item().Text("Why: " + why);
                    if (item["distractors"] is JsonObject wrong)
                        foreach (var other in wrong)
                            column.Item().PaddingLeft(20).Text($"Why not {other.Key}: " + (other.Value is JsonObject o ? $"{Str(o, "attraction")} {Str(o, "failure")}" : other.Value?.ToString()));
                    column.Item().Text($"Evidence ({Str(item["evidence"], "location")}): \"{Str(item["evidence"], "quote")}\"");
                    var solve = Objects(gs?["solves"]).FirstOrDefault();
                    column.Item().Text(solve is null
                        ? "Independent solve: no answer."
                        : $"Independent solve: {Str(solve, "answer")} ({(Str(solve, "agrees") == "true" ? "agrees" : "DOES NOT AGREE")})"
                          + (Str(solve, "second_defensible") is { Length: > 0 } second ? $"; second defensible answer: {second}" : ""));
                    if (gs?["leakage"] is JsonObject leak)
                        column.Item().Text($"Question-only guess: {Str(leak, "answer")} ({(Str(leak, "guessed") == "true" ? "matches the key" : "does not match")})");
                }

                column.Item().PageBreak();
                if (AiccRd.IsListening(Str(paper, "skill"))) column.Item().Text("Scripts (never shown to candidates)").Bold();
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

    private static void Frame(PageDescriptor page, string heading, bool draft, Action<ColumnDescriptor> content)
    {
        page.Size(PageSizes.A4);
        page.Margin(36);
        // Ligatures off so the PDF text layer reads back cleanly, as in the other exports.
        page.DefaultTextStyle(t => t.FontSize(10).FontFamily("Lato").DisableFontFeature("clig").DisableFontFeature("liga"));
        if (draft) page.Background().AlignCenter().AlignMiddle().Rotate(-30).Text("DRAFT - NOT APPROVED").FontSize(60).Bold().FontColor(Colors.Red.Lighten4);
        page.Header().PaddingBottom(8).Text(draft ? heading + "   [DRAFT - NOT APPROVED]" : heading).FontSize(13).Bold();
        page.Content().Column(column =>
        {
            column.Spacing(4);
            content(column);
        });
        page.Footer().AlignRight().Text(t =>
        {
            t.DefaultTextStyle(x => x.FontSize(7.5f));
            t.Span("OET with Dr Ahmed Hesham. Original practice material. Page ");
            t.CurrentPageNumber();
        });
    }

    /// <summary>A passage's Markdown as far as the texts use it: paragraphs, bullets, headings and simple tables.</summary>
    private static void Body(ColumnDescriptor column, string? body)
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
                if (rows.Count > 0) Table(column, rows);
                continue;
            }

            var bullet = line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal);
            column.Item().Text(bullet ? "•  " + Clean(line[2..]) : Clean(line.TrimStart('#')));
        }
    }

    private static string Clean(string value) => value.Replace("**", "").Replace("`", "").Trim();

    private static void Table(ColumnDescriptor column, IReadOnlyList<string[]> rows)
    {
        var width = rows.Max(r => r.Length);
        column.Item().PaddingVertical(4).Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                for (var i = 0; i < width; i++) columns.RelativeColumn();
            });
            foreach (var row in rows)
                for (var i = 0; i < width; i++)
                    table.Cell().Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(3).Text(i < row.Length ? row[i] : "");
        });
    }
}
