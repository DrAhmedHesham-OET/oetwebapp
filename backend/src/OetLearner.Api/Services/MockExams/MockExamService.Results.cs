using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace OetLearner.Api.Services.MockExams;

/// <summary>
/// Results (brief sections 10-11): one result record per sitting feeds the dashboard, the branded Mock-only statement
/// PDF and the one-time e-mail. A sitting closes only when all four components are resolved; a forfeited or missed
/// Speaking gives a labelled incomplete summary that keeps the other three scores.
/// </summary>
public sealed partial class MockExamService
{
    static MockExamService()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    private async Task TryCompleteSittingAsync(MockExamSitting sitting, List<MockExamSection> sections, DateTimeOffset now, CancellationToken ct)
    {
        if (sitting.State is not (MockExamSittingStates.InProgress or MockExamSittingStates.AwaitingSpeaking or MockExamSittingStates.AwaitingResults)) return;

        if (sitting.LrwCompletedAt is not null && sections.All(Submitted) && !sections.All(Resolved) && sitting.State != MockExamSittingStates.AwaitingResults)
        {
            sitting.State = MockExamSittingStates.AwaitingResults;
            sitting.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            return;
        }
        if (!sections.All(Resolved)) return;

        // Never publish a fabricated or missing score as a valid result (owner addendum v1.2): a "scored" section without
        // a real 0-500 score, its matching grade and (Listening/Reading) a raw score holds the result for an admin.
        var invalid = sections.Where(s => s.State == MockExamSectionStates.Scored && !MockExamScoreRelease.HasValidScore(s)).ToList();
        if (invalid.Count > 0)
        {
            if (!await db.MockExamSittingEvents.AnyAsync(e => e.SittingId == sitting.Id && e.Kind == "result_held_invalid_score", ct))
            {
                AddEvent(sitting.Id, "result_held_invalid_score", "error", null, new { components = invalid.Select(s => s.Component).ToArray() });
                await db.SaveChangesAsync(ct);
            }
            logger.LogError("Mock Exam result {SittingId} held: a scored section has no valid score ({Components}).",
                sitting.Id, string.Join(",", invalid.Select(s => s.Component)));
            return;
        }

        var bySection = sections.ToDictionary(s => s.Component);
        var listening = bySection[MockExamComponents.Listening];
        var reading = bySection[MockExamComponents.Reading];
        var writing = bySection[MockExamComponents.Writing];
        var speaking = bySection[MockExamComponents.Speaking];
        var complete = sections.All(s => s.State == MockExamSectionStates.Scored);

        var result = await db.MockExamResults.FirstOrDefaultAsync(r => r.SittingId == sitting.Id, ct);
        if (result is null)
        {
            result = new MockExamResult { Id = NewId("mres_"), SittingId = sitting.Id, CreatedAt = now };
            db.MockExamResults.Add(result);
        }
        result.UserId = sitting.UserId;
        result.Reference = sitting.Reference;
        result.Profession = sitting.Profession;
        result.TargetCountry = sitting.TargetCountry;
        result.Status = complete ? MockExamResultStatuses.Complete : MockExamResultStatuses.Incomplete;
        result.ListeningRaw = listening.State == MockExamSectionStates.Scored ? listening.RawScore : null;
        result.ListeningScaled = listening.State == MockExamSectionStates.Scored ? listening.ScaledScore : null;
        result.ListeningGrade = listening.State == MockExamSectionStates.Scored ? listening.Grade : null;
        result.ReadingRaw = reading.State == MockExamSectionStates.Scored ? reading.RawScore : null;
        result.ReadingScaled = reading.State == MockExamSectionStates.Scored ? reading.ScaledScore : null;
        result.ReadingGrade = reading.State == MockExamSectionStates.Scored ? reading.Grade : null;
        result.WritingScaled = writing.State == MockExamSectionStates.Scored ? writing.ScaledScore : null;
        result.WritingGrade = writing.State == MockExamSectionStates.Scored ? writing.Grade : null;
        result.SpeakingScaled = speaking.State == MockExamSectionStates.Scored ? speaking.ScaledScore : null;
        result.SpeakingGrade = speaking.State == MockExamSectionStates.Scored ? speaking.Grade : null;
        result.WritingRoute = sitting.WritingRoute;
        result.SpeakingRoute = sitting.SpeakingRoute;
        result.SpeakingStatus = speaking.State switch
        {
            MockExamSectionStates.Scored => "completed",
            MockExamSectionStates.Forfeited => "not_completed_forfeited",
            _ => "not_completed",
        };
        result.ScoringVersionsJson = JsonSerializer.Serialize(sections.ToDictionary(s => s.Component, s => new { s.ScoreSource, s.ScoringVersion }));
        result.CompletedAt ??= now;
        result.PublishedAt ??= now;
        result.EmailStatus ??= MockExamMessageStatuses.Queued;
        result.UpdatedAt = now;

        sitting.State = complete ? MockExamSittingStates.Published : MockExamSittingStates.Incomplete;
        sitting.CompletedAt ??= now;
        sitting.ClosedAt ??= now;
        sitting.UpdatedAt = now;

        if (!string.IsNullOrWhiteSpace(sitting.MockAttemptId))
        {
            var attempt = await db.MockAttempts.FirstOrDefaultAsync(a => a.Id == sitting.MockAttemptId, ct);
            if (attempt is not null && attempt.State is not (AttemptState.Completed or AttemptState.Abandoned))
            {
                attempt.State = AttemptState.Completed;
                attempt.CompletedAt = now;
            }
        }

        AddEvent(sitting.Id, complete ? "results_published" : "incomplete_summary_published", "info", null, new { result.Status });
        var email = await db.Users.AsNoTracking().Where(u => u.Id == sitting.UserId).Select(u => u.Email).FirstOrDefaultAsync(ct);
        if (!string.IsNullOrWhiteSpace(email))
        {
            var link = AppLink($"/mock-exams/results/{sitting.Id}");
            await QueueMessageAsync(sitting.Id, null, "result_ready", $"result:{sitting.Id}", sitting.UserId, email,
                complete ? "Your Mock Exam results are ready" : "Your Mock Exam summary is ready",
                (complete
                    ? $"Your Full Mock {sitting.Reference} has been assessed and your Mock Statement of Results is ready."
                    : $"Your Full Mock {sitting.Reference} has closed. Speaking was not completed, so an incomplete Mock summary has been issued with your Listening, Reading and Writing results.")
                + $"\n\nView your results: {link}\n\nThis is a practice Mock result, not an official OET result.",
                new { resultId = result.Id, attachStatement = true }, ct);
        }
        await db.SaveChangesAsync(ct);
    }

    internal static string AppLink(string path)
    {
        var baseUrl = (Tunables.MockExamsAppBaseUrl.Value ?? string.Empty).Trim().TrimEnd('/');
        return string.IsNullOrWhiteSpace(baseUrl) ? path : baseUrl + path;
    }

    public async Task<object> CandidateResultAsync(string userId, string sittingId, CancellationToken ct)
    {
        var sitting = await OwnedSittingAsync(userId, sittingId, ct);
        var result = await db.MockExamResults.AsNoTracking().FirstOrDefaultAsync(r => r.SittingId == sitting.Id && r.PublishedAt != null, ct);
        if (result is null || sitting.State == MockExamSittingStates.Invalidated)
            throw ApiException.NotFound("mock_exam_result_not_ready", "The results are not published yet.");
        var history = await db.MockExamResults.AsNoTracking()
            .Where(r => r.UserId == userId && r.PublishedAt != null)
            .Join(db.MockExamSittings.AsNoTracking().Where(s => s.State != MockExamSittingStates.Invalidated), r => r.SittingId, s => s.Id, (r, s) => r)
            .OrderBy(r => r.PublishedAt)
            .ToListAsync(ct);
        var goal = await db.Goals.AsNoTracking().Where(g => g.UserId == userId).OrderByDescending(g => g.UpdatedAt)
            .Select(g => new { g.TargetListeningScore, g.TargetReadingScore, g.TargetWritingScore, g.TargetSpeakingScore, g.TargetCountry })
            .FirstOrDefaultAsync(ct);
        return new
        {
            result = ResultView(result),
            sitting = await SittingViewAsync(sitting, forCandidate: true, ct),
            history = history.Select(ResultView),
            targets = goal,
        };
    }

    /// <summary>Writing review after the Mock is complete: the candidate's own letter, the task and the model answer.</summary>
    public async Task<object> CandidateWritingReviewAsync(string userId, string sittingId, CancellationToken ct)
    {
        var sitting = await OwnedSittingAsync(userId, sittingId, ct);
        var published = await db.MockExamResults.AsNoTracking().AnyAsync(r => r.SittingId == sitting.Id && r.PublishedAt != null, ct);
        if (!published || sitting.State == MockExamSittingStates.Invalidated || sitting.WritingScenarioId is not { } scenarioId)
            throw ApiException.NotFound("mock_exam_review_closed", "The Writing review opens when your Mock results are published.");
        var section = await db.MockExamSections.AsNoTracking().FirstAsync(s => s.SittingId == sitting.Id && s.Component == MockExamComponents.Writing, ct);
        var scenario = await db.WritingScenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == scenarioId, ct);
        var notes = await db.WritingScenarioStructuredSentences.AsNoTracking().Where(s => s.ScenarioId == scenarioId).OrderBy(s => s.Ordinal).ToListAsync(ct);
        var safeNotes = WritingCaseNoteAnswerGuard.WithoutLeakedLetter(notes, r => r.SentenceText);
        var model = await db.WritingTaskModelAnswers.AsNoTracking()
            .Where(m => m.ScenarioId == scenarioId && m.Status == WritingAssessmentModelAnswerStatus.Ready)
            .Select(m => m.ModelAnswerText).FirstOrDefaultAsync(ct);
        return new
        {
            title = scenario?.Title,
            taskPrompt = scenario?.TaskPromptMarkdown,
            caseNotes = safeNotes.Select(n => n.SentenceText).ToList(),
            letter = section.ResponseText,
            modelAnswer = model,
            writingSubmissionId = section.Route == MockExamRoutes.WritingStandard ? section.WritingSubmissionId : null,
        };
    }

    // ── Statement PDF ───────────────────────────────────────────────────────────────────────────────────────────

    public async Task<(byte[] Bytes, string FileName)> CandidateStatementPdfAsync(string userId, string sittingId, CancellationToken ct)
    {
        var sitting = await OwnedSittingAsync(userId, sittingId, ct);
        return await StatementPdfAsync(sitting, ct);
    }

    public async Task<(byte[] Bytes, string FileName)> AdminStatementPdfAsync(string sittingId, CancellationToken ct)
    {
        var sitting = await db.MockExamSittings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sittingId, ct)
            ?? throw ApiException.NotFound("mock_exam_sitting_not_found", "Mock not found.");
        return await StatementPdfAsync(sitting, ct);
    }

    private async Task<(byte[] Bytes, string FileName)> StatementPdfAsync(MockExamSitting sitting, CancellationToken ct)
    {
        var result = await db.MockExamResults.AsNoTracking().FirstOrDefaultAsync(r => r.SittingId == sitting.Id && r.PublishedAt != null, ct);
        if (result is null || sitting.State == MockExamSittingStates.Invalidated)
            throw ApiException.NotFound("mock_exam_result_not_ready", "The results are not published yet.");
        var name = await db.Users.AsNoTracking().Where(u => u.Id == sitting.UserId).Select(u => u.DisplayName).FirstOrDefaultAsync(ct);
        var bytes = RenderStatement(result, name ?? "Candidate", sitting.CandidateTimezone);
        return (bytes, $"mock-statement-{result.Reference}.pdf");
    }

    public static byte[] RenderStatement(MockExamResult r, string candidateName, string? timezone)
    {
        var brand = string.IsNullOrWhiteSpace(Tunables.MockExamsBrandName.Value) ? "OET with Dr Ahmed Hesham" : Tunables.MockExamsBrandName.Value.Trim();
        var complete = r.Status == MockExamResultStatuses.Complete;
        TimeZoneInfo tz;
        try { tz = TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(timezone) ? "UTC" : timezone); }
        catch (Exception) { tz = TimeZoneInfo.Utc; }
        string Date(DateTimeOffset? d) => d is { } v ? TimeZoneInfo.ConvertTime(v, tz).ToString("d MMMM yyyy", CultureInfo.InvariantCulture) : "-";
        string Profession(string p) => string.IsNullOrWhiteSpace(p) ? "-" : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(p.Replace('_', ' ').Replace('-', ' '));

        var rows = new List<(string Component, string Score, string Grade, string Note)>
        {
            ("Listening", r.ListeningScaled?.ToString(CultureInfo.InvariantCulture) ?? "Not completed", r.ListeningGrade ?? "-", r.ListeningRaw is { } lr ? $"{lr} / 42 correct" : string.Empty),
            ("Reading", r.ReadingScaled?.ToString(CultureInfo.InvariantCulture) ?? "Not completed", r.ReadingGrade ?? "-", r.ReadingRaw is { } rr ? $"{rr} / 42 correct" : string.Empty),
            ("Writing", r.WritingScaled?.ToString(CultureInfo.InvariantCulture) ?? "Not completed", r.WritingGrade ?? "-",
                r.WritingRoute == MockExamRoutes.WritingPersonal ? "Personal assessment by Dr Ahmed Hesham" : "Standard assessment"),
            ("Speaking", r.SpeakingScaled?.ToString(CultureInfo.InvariantCulture)
                ?? (r.SpeakingStatus == "not_completed_forfeited" ? "Not Completed / Forfeited" : "Not Completed"),
                r.SpeakingGrade ?? "-",
                r.SpeakingRoute == MockExamRoutes.SpeakingMentor ? "Real Speaking Mentor" : "Live Virtual Patient"),
        };

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(42);
                page.DefaultTextStyle(style => style.FontSize(10.5f).DisableFontFeature("clig").DisableFontFeature("liga"));
                page.Content().Column(column =>
                {
                    column.Spacing(10);
                    column.Item().Text(brand).FontSize(12).SemiBold().FontColor(Colors.Grey.Darken2);
                    column.Item().Text(complete ? "Mock Statement of Results" : "Incomplete Mock Summary").FontSize(22).Bold().FontColor(Colors.Blue.Darken3);
                    column.Item().Text(complete
                            ? "Practice Mock Examination - not an official OET result"
                            : "Not a full statement of results: Speaking was not completed")
                        .FontSize(10).FontColor(Colors.Red.Darken2).SemiBold();

                    column.Item().Border(1).BorderColor(Colors.Grey.Lighten1).Padding(10).Column(box =>
                    {
                        box.Spacing(3);
                        box.Item().Text($"Candidate: {candidateName}").SemiBold();
                        box.Item().Text($"Mock reference: {r.Reference}");
                        box.Item().Text($"Profession: {Profession(r.Profession)}");
                        box.Item().Text($"Completed: {Date(r.CompletedAt)}    Issued: {Date(r.PublishedAt)}");
                    });

                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(1);
                            cols.RelativeColumn(3);
                        });
                        table.Header(h =>
                        {
                            foreach (var title in new[] { "Sub-test", "Score (0-500)", "Grade", "Notes" })
                            {
                                h.Cell().Background(Colors.Blue.Darken3).Padding(6).Text(title).FontColor(Colors.White).SemiBold();
                            }
                        });
                        foreach (var row in rows)
                        {
                            table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(6).Text(row.Component).SemiBold();
                            table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(6).Text(row.Score);
                            table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(6).Text(row.Grade);
                            table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(6).Text(row.Note).FontSize(9).FontColor(Colors.Grey.Darken2);
                        }
                    });

                    column.Item().PaddingTop(8).Text(
                            $"This document reports a practice Mock Examination taken with {brand}. It is not an official OET Statement of Results, "
                            + "is not issued, endorsed or verified by the OET test owners, and cannot be used as evidence of English language proficiency. "
                            + "Scores use the platform's approved, versioned scoring for practice and are shown on the familiar 0-500 scale in steps of 10.")
                        .FontSize(8.5f).FontColor(Colors.Grey.Darken1);
                });
                page.Footer().AlignCenter().Text(t =>
                {
                    t.DefaultTextStyle(s => s.FontSize(8).FontColor(Colors.Grey.Medium));
                    t.Span($"{brand} - Mock Examination Centre - {r.Reference}");
                });
            });
        });
        return document.GeneratePdf();
    }

    /// <summary>
    /// The branded result e-mail with its score graph, drawn at send time from the same canonical result record as the
    /// dashboard and the Statement PDF (owner addendum v1.2). Plain tables only, so every mail client shows the bars.
    /// </summary>
    public static string ResultEmailHtml(MockExamResult r, string candidateName, string link)
    {
        var enc = System.Text.Encodings.Web.HtmlEncoder.Default;
        var brand = string.IsNullOrWhiteSpace(Tunables.MockExamsBrandName.Value) ? "OET with Dr Ahmed Hesham" : Tunables.MockExamsBrandName.Value.Trim();
        var complete = r.Status == MockExamResultStatuses.Complete;
        var rows = new (string Label, int? Scaled, string? Grade, string Note)[]
        {
            ("Listening", r.ListeningScaled, r.ListeningGrade, r.ListeningRaw is { } lr ? $"{lr} / 42 correct" : string.Empty),
            ("Reading", r.ReadingScaled, r.ReadingGrade, r.ReadingRaw is { } rr ? $"{rr} / 42 correct" : string.Empty),
            ("Writing", r.WritingScaled, r.WritingGrade, r.WritingRoute == MockExamRoutes.WritingPersonal ? "Personal assessment by Dr Ahmed Hesham" : "Standard assessment"),
            ("Speaking", r.SpeakingScaled, r.SpeakingGrade, r.SpeakingRoute == MockExamRoutes.SpeakingMentor ? "Real Speaking Mentor" : "Live Virtual Patient"),
        };
        var sb = new System.Text.StringBuilder();
        sb.Append("<div style=\"font-family:Arial,Helvetica,sans-serif;color:#10233f;max-width:600px;margin:0 auto\">");
        sb.Append("<div style=\"background:#5b2a86;color:#ffffff;padding:18px 22px;border-radius:10px 10px 0 0\">")
          .Append("<div style=\"font-size:13px;letter-spacing:.06em;text-transform:uppercase;opacity:.85\">").Append(enc.Encode(brand)).Append("</div>")
          .Append("<div style=\"font-size:22px;font-weight:bold;margin-top:4px\">").Append(complete ? "Mock Statement of Results" : "Incomplete Mock Summary").Append("</div></div>");
        sb.Append("<div style=\"border:1px solid #e3e0ec;border-top:0;padding:20px 22px;border-radius:0 0 10px 10px\">");
        sb.Append("<p style=\"margin:0 0 6px\">Hello ").Append(enc.Encode(candidateName)).Append(",</p>");
        sb.Append("<p style=\"margin:0 0 14px\">").Append(complete
            ? $"Your Full Mock {enc.Encode(r.Reference)} has been assessed. Here are your results."
            : $"Your Full Mock {enc.Encode(r.Reference)} has closed. Speaking was not completed, so this is an incomplete summary with your Listening, Reading and Writing results.").Append("</p>");
        sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"border-collapse:collapse\">");
        foreach (var row in rows)
        {
            var pct = row.Scaled is { } s ? Math.Clamp(s, 0, 500) * 100 / 500 : 0;
            var gradeText = enc.Encode(row.Grade ?? "-");
            var missing = r.SpeakingStatus == "not_completed_forfeited" && row.Label == "Speaking" ? "Not completed (forfeited)" : "Not completed";
            sb.Append("<tr><td style=\"padding:8px 0 2px;font-weight:bold;width:90px\">").Append(row.Label).Append("</td>")
              .Append("<td style=\"padding:8px 0 2px;text-align:right;font-weight:bold\">")
              .Append(row.Scaled is { } v ? $"{v} / 500 &middot; Grade {gradeText}" : missing)
              .Append("</td></tr>");
            sb.Append("<tr><td colspan=\"2\" style=\"padding:0 0 2px\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"border-collapse:collapse;background:#efeaf6;border-radius:6px\"><tr>");
            if (pct > 0) sb.Append("<td width=\"").Append(pct).Append("%\" style=\"background:#7a45b0;height:14px;border-radius:6px;font-size:1px;line-height:1px\">&nbsp;</td>");
            if (pct < 100) sb.Append("<td style=\"height:14px;font-size:1px;line-height:1px\">&nbsp;</td>");
            sb.Append("</tr></table></td></tr>");
            if (!string.IsNullOrEmpty(row.Note)) sb.Append("<tr><td colspan=\"2\" style=\"padding:0 0 6px;font-size:12px;color:#5d6b82\">").Append(enc.Encode(row.Note)).Append("</td></tr>");
        }
        sb.Append("</table>");
        sb.Append("<p style=\"margin:18px 0\"><a href=\"").Append(enc.Encode(link)).Append("\" style=\"background:#5b2a86;color:#ffffff;text-decoration:none;padding:10px 18px;border-radius:6px;font-weight:bold;display:inline-block\">View your Mock result</a></p>");
        sb.Append("<p style=\"margin:0 0 6px;font-size:13px\">Your Statement of Results is attached as a PDF.</p>");
        sb.Append("<p style=\"margin:12px 0 0;font-size:11px;color:#8a1c1c\"><strong>Practice Mock Examination - not an official OET result.</strong> ")
          .Append("It is not issued, endorsed or verified by the OET test owners and cannot be used as evidence of English language proficiency.</p>");
        sb.Append("</div></div>");
        return sb.ToString();
    }

    /// <summary>
    /// Admin-click scoring self-check (owner addendum v1.2, "test all 0-500 score/grade mappings against approved
    /// calibration" and "same canonical score record across dashboard, graph, email and PDF"). Pure mapping checks plus a
    /// read-only audit of every published Mock result against its sections. Writes nothing, calls no provider.
    /// </summary>
    public async Task<object> ScoringSelfCheckAsync(CancellationToken ct)
    {
        var rows = MockExamScoreRelease.MappingChecks();
        var results = await db.MockExamResults.AsNoTracking().Where(r => r.PublishedAt != null).ToListAsync(ct);
        var sittingIds = results.Select(r => r.SittingId).ToList();
        var invalidated = await db.MockExamSittings.AsNoTracking()
            .Where(s => sittingIds.Contains(s.Id) && s.State == MockExamSittingStates.Invalidated).Select(s => s.Id).ToListAsync(ct);
        var sections = await db.MockExamSections.AsNoTracking().Where(s => sittingIds.Contains(s.SittingId)).ToListAsync(ct);
        var problems = new List<string>();
        var checkedCount = 0;
        foreach (var r in results.Where(r => !invalidated.Contains(r.SittingId)))
        {
            checkedCount++;
            var own = sections.Where(s => s.SittingId == r.SittingId).ToDictionary(s => s.Component);
            void Compare(string component, int? raw, int? scaled, string? grade)
            {
                if (!own.TryGetValue(component, out var s)) { problems.Add($"{r.Reference} {component}: section missing"); return; }
                var shownRaw = component is MockExamComponents.Listening or MockExamComponents.Reading ? s.RawScore : null;
                var sectionScored = s.State == MockExamSectionStates.Scored;
                var shown = string.Join("/", new[] { raw?.ToString(), scaled?.ToString(), grade }.Select(x => x ?? "-"));
                if ((sectionScored ? s.ScaledScore : null) != scaled || (sectionScored ? s.Grade : null) != grade || (sectionScored ? shownRaw : null) != raw)
                    problems.Add($"{r.Reference} {component}: result {shown} differs from the section");
                if (scaled is { } v && (v % 10 != 0 || v < 0 || v > 500 || grade != OetScoring.OetGradeLetterFromScaled(v)))
                    problems.Add($"{r.Reference} {component}: {shown} is not a valid reported score and grade");
                if (raw is { } rv && scaled is { } sv && OetScoring.OetReportedScaledScore(OetScoring.OetRawToScaled(rv)) != sv)
                    problems.Add($"{r.Reference} {component}: {rv}/42 shown as {sv}, approved mapping gives {OetScoring.OetReportedScaledScore(OetScoring.OetRawToScaled(rv))}");
            }
            Compare(MockExamComponents.Listening, r.ListeningRaw, r.ListeningScaled, r.ListeningGrade);
            Compare(MockExamComponents.Reading, r.ReadingRaw, r.ReadingScaled, r.ReadingGrade);
            Compare(MockExamComponents.Writing, null, r.WritingScaled, r.WritingGrade);
            Compare(MockExamComponents.Speaking, null, r.SpeakingScaled, r.SpeakingGrade);
            if (r.Status == MockExamResultStatuses.Complete
                && new[] { r.ListeningScaled, r.ReadingScaled, r.WritingScaled, r.SpeakingScaled }.Any(x => x is null))
                problems.Add($"{r.Reference}: issued as a full statement with a missing score");
        }
        rows.Add(new("Published Mock results use one canonical record", problems.Count == 0,
            problems.Count == 0 ? $"{checkedCount} published result(s) match their sections, grades and the approved mapping." : string.Join("; ", problems.Take(20))));
        return new { passed = rows.All(x => x.Pass), ranAt = DateTimeOffset.UtcNow, checks = rows.Select(x => new { check = x.Check, pass = x.Pass, detail = x.Detail }) };
    }

    // ── Admin operations ────────────────────────────────────────────────────────────────────────────────────────

    public async Task<object> AdminOverviewAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var states = await db.MockExamSittings.AsNoTracking().GroupBy(s => s.State).Select(g => new { state = g.Key, count = g.Count() }).ToListAsync(ct);
        var open = await db.MockExamAssessments.AsNoTracking()
            .Where(a => a.State == MockExamAssessmentStates.Pending || a.State == MockExamAssessmentStates.Draft)
            .Select(a => new { a.Component, a.DueAt })
            .ToListAsync(ct);
        var assessingSections = await db.MockExamSections.AsNoTracking()
            .Where(s => s.State == MockExamSectionStates.Assessing)
            .Select(s => new { s.Component, s.Route, s.AssessmentDueAt })
            .ToListAsync(ct);
        var messages = await db.MockExamMessages.AsNoTracking().GroupBy(m => m.Status).Select(g => new { status = g.Key, count = g.Count() }).ToListAsync(ct);
        var zoomFailures = await db.MockExamBookings.AsNoTracking()
            .CountAsync(b => b.Status == MockExamBookingStatuses.Confirmed && b.ZoomStatus == "failed", ct);
        var upcoming = await db.MockExamBookings.AsNoTracking()
            .CountAsync(b => b.Status == MockExamBookingStatuses.Confirmed && b.StartUtc > now, ct);
        var unconfirmed = await db.MockExamBookings.AsNoTracking()
            .CountAsync(b => b.Status == MockExamBookingStatuses.Confirmed && b.EndUtc < now.AddMinutes(-30), ct);
        var products = await db.BillingAddOns.AsNoTracking().Where(a => a.AddonKind == MockExamCommerce.AddonKind)
            .Select(a => new { a.Code, a.Name, a.Price, a.Currency, a.Status }).ToListAsync(ct);

        return new
        {
            serverNow = now,
            releaseMode = MockExamRelease.Mode,
            sittings = states,
            queue = new
            {
                pendingHuman = open.Count,
                overdueHuman = open.Count(a => a.DueAt < now),
                oldestDueAt = open.Count == 0 ? (DateTimeOffset?)null : open.Min(a => a.DueAt),
                assessing = assessingSections.GroupBy(s => $"{s.Component}:{s.Route}").Select(g => new
                {
                    key = g.Key,
                    count = g.Count(),
                    overdue = g.Count(s => s.AssessmentDueAt is { } due && due < now),
                }),
            },
            messages,
            bookings = new { upcoming, zoomFailures, awaitingCompletion = unconfirmed },
            inventory = await MockExamContentService.InventoryAsync(db, ct),
            products,
            sla = PolicyView(),
        };
    }

    public async Task<object> AdminSittingsAsync(string? state, string? search, CancellationToken ct)
    {
        var query = db.MockExamSittings.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(state)) query = query.Where(s => s.State == state);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            var lowered = term.ToLowerInvariant();
            var userIds = await db.Users.AsNoTracking()
                .Where(u => u.Email.ToLower() == lowered || u.Id == term)
                .Select(u => u.Id).ToListAsync(ct);
            query = query.Where(s => s.Reference == term.ToUpper() || s.Id == term || userIds.Contains(s.UserId));
        }
        var rows = await query.OrderByDescending(s => s.CreatedAt).Take(300).ToListAsync(ct);
        var ids = rows.Select(r => r.UserId).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => new { u.DisplayName, u.Email }, ct);
        return rows.Select(s => new
        {
            id = s.Id,
            reference = s.Reference,
            state = s.State,
            candidate = users.TryGetValue(s.UserId, out var u) ? u.DisplayName : null,
            email = u?.Email,
            profession = s.Profession,
            set = $"{s.SetCode} v{s.SetVersion}",
            writingRoute = s.WritingRoute,
            speakingRoute = s.SpeakingRoute,
            createdAt = s.CreatedAt,
            startedAt = s.StartedAt,
            completedAt = s.CompletedAt,
        });
    }

    public async Task<object> AdminSittingDetailAsync(string sittingId, CancellationToken ct)
    {
        var sitting = await db.MockExamSittings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sittingId, ct)
            ?? throw ApiException.NotFound("mock_exam_sitting_not_found", "Mock not found.");
        var user = await db.Users.AsNoTracking().Where(u => u.Id == sitting.UserId).Select(u => new { u.Id, u.DisplayName, u.Email, u.Timezone }).FirstOrDefaultAsync(ct);
        var sections = (await db.MockExamSections.AsNoTracking().Where(s => s.SittingId == sittingId).ToListAsync(ct)).OrderBy(s => s.SequenceOrder);
        var bookings = await db.MockExamBookings.AsNoTracking().Where(b => b.SittingId == sittingId).OrderBy(b => b.CreatedAt).ToListAsync(ct);
        var assessments = await db.MockExamAssessments.AsNoTracking().Where(a => a.SittingId == sittingId).ToListAsync(ct);
        var uses = await db.MockExamEntitlementUses.AsNoTracking().Where(u => u.SittingId == sittingId).ToListAsync(ct);
        var events = await db.MockExamSittingEvents.AsNoTracking().Where(e => e.SittingId == sittingId).OrderBy(e => e.OccurredAt).ToListAsync(ct);
        var messages = await db.MockExamMessages.AsNoTracking().Where(m => m.SittingId == sittingId).OrderBy(m => m.CreatedAt).ToListAsync(ct);
        var result = await db.MockExamResults.AsNoTracking().FirstOrDefaultAsync(r => r.SittingId == sittingId, ct);
        return new
        {
            sitting,
            candidate = user,
            view = await SittingViewAsync(sitting, forCandidate: false, ct),
            sections = sections.Select(s => new
            {
                s.Id, s.Component, s.Route, s.State, s.ContentPaperId, s.ContentAttemptId, s.WritingSubmissionId, s.StartedAt, s.ReadingEndsAt,
                s.DeadlineAt, s.SubmittedAt, s.SubmitTrigger, s.RawScore, s.RawMax, s.ScaledScore, s.Grade, s.ScoreSource, s.ScoringVersion,
                s.AssessmentDueAt, s.ScoredAt, s.FailureReason, s.ResponseRevision, s.ResponseSavedAt,
                letterLength = s.ResponseText == null ? 0 : s.ResponseText.Length,
            }),
            bookings = bookings.Select(b => new
            {
                b.Id, b.Status, b.MentorId, b.StartUtc, b.EndUtc, b.CandidateTimezone, b.RescheduleCount, b.PolicyVersion, b.PolicyAcceptedAt,
                b.ZoomStatus, b.ZoomError, b.ZoomMeetingId, hasJoinUrl = b.ZoomJoinUrl != null, b.CompletionConfirmedAt, b.CompletionConfirmedBy,
                b.RemindersSent, b.ForfeitedAt, b.CreatedAt,
            }),
            assessments = assessments.Select(a => new
            {
                a.Id, a.Component, a.Route, a.State, a.AssessorUserId, a.SubmittedAt, a.DueAt, a.ScaledScore, a.Grade, a.DraftSavedAt,
                a.PublishedAt, a.PublishedBy, a.OverdueEscalatedAt, hasVoice = a.VoiceMediaAssetId != null, hasDocument = a.DocumentMediaAssetId != null,
            }),
            entitlementUses = uses,
            events = events.Select(e => new { e.Kind, e.Severity, e.ActorId, e.OccurredAt, details = e.DetailsJson }),
            messages = messages.Select(m => new { m.Id, m.Kind, m.Status, m.ToEmail, m.Attempts, m.SentAt, m.LastError, m.CreatedAt }),
            result,
        };
    }

    /// <summary>
    /// Technical failure (brief section 13): closes the sitting as invalid, hides any result, cancels the appointment and
    /// open assessments, and restores exactly one replacement unit per kind it used (upgrades included). Earlier sittings
    /// and their results are untouched. The candidate then starts a fresh sitting on a different unseen paper.
    /// </summary>
    public async Task<object> InvalidateSittingAsync(string sittingId, string adminId, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 5)
            throw ApiException.Validation("mock_exam_reason_required", "Give the reason for invalidating this Mock.");
        var row = await db.MockExamSittings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sittingId, ct)
            ?? throw ApiException.NotFound("mock_exam_sitting_not_found", "Mock not found.");

        await using var tx = await MockExamLedger.BeginUserLockAsync(db, row.UserId, ct);
        var sitting = await db.MockExamSittings.FirstAsync(s => s.Id == sittingId, ct);
        if (sitting.State is MockExamSittingStates.Invalidated or MockExamSittingStates.Cancelled)
            throw ApiException.Conflict("mock_exam_already_closed", "This Mock is already invalidated or cancelled.");

        var now = DateTimeOffset.UtcNow;
        var meetings = new List<string?>();
        foreach (var booking in await db.MockExamBookings.Where(b => b.SittingId == sittingId && b.Status == MockExamBookingStatuses.Confirmed).ToListAsync(ct))
        {
            booking.Status = MockExamBookingStatuses.CancelledPlatform;
            booking.UpdatedAt = now;
            meetings.Add(booking.ZoomMeetingId);
            await QueueBookingNoticesAsync(sitting, booking, "booking_cancelled_platform", ct);
        }
        foreach (var assessment in await db.MockExamAssessments.Where(a => a.SittingId == sittingId && a.State != MockExamAssessmentStates.Published).ToListAsync(ct))
        {
            assessment.State = MockExamAssessmentStates.Cancelled;
            assessment.UpdatedAt = now;
        }
        foreach (var message in await db.MockExamMessages.Where(m => m.SittingId == sittingId && m.Status == MockExamMessageStatuses.Queued && m.Kind != "booking_cancelled_platform").ToListAsync(ct))
        {
            message.Status = MockExamMessageStatuses.Failed;
            message.LastError = "Mock invalidated";
            message.UpdatedAt = now;
        }
        var result = await db.MockExamResults.FirstOrDefaultAsync(r => r.SittingId == sittingId, ct);
        if (result is not null)
        {
            result.PublishedAt = null;
            result.UpdatedAt = now;
        }
        if (!string.IsNullOrWhiteSpace(sitting.MockAttemptId))
        {
            var attempt = await db.MockAttempts.FirstOrDefaultAsync(a => a.Id == sitting.MockAttemptId, ct);
            if (attempt is not null)
            {
                attempt.State = AttemptState.Abandoned;
                attempt.CompletedAt ??= now;
            }
        }

        var restored = sitting.StartedAt is null
            ? []
            : await MockExamLedger.RestoreForInvalidatedSittingAsync(db, sitting, adminId, reason.Trim(), now, ct);
        if (sitting.StartedAt is null)
        {
            await MockExamLedger.ReleaseReservedAsync(db, sitting.Id, null, "invalidated before start: " + reason.Trim(), now, ct);
        }
        sitting.State = MockExamSittingStates.Invalidated;
        sitting.InvalidatedAt = now;
        sitting.InvalidatedBy = adminId;
        sitting.InvalidationReason = MockExamLedger.Fit(reason.Trim(), 1000);
        sitting.ClosedAt = now;
        sitting.UpdatedAt = now;
        AddEvent(sittingId, "sitting_invalidated", "error", adminId, new { reason, restored = restored.Select(l => new { l.Kind, l.Quantity }) });
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud_{Guid.NewGuid():N}", OccurredAt = now, ActorId = adminId, ActorName = "admin",
            Action = "Mock Exam Sitting Invalidated", ResourceType = "MockExamSitting", ResourceId = sittingId,
            Details = MockExamLedger.Fit($"{sitting.Reference}: {reason.Trim()} (restored {restored.Count} lot(s))", 2000),
        });
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        foreach (var meeting in meetings) await TryDeleteZoomAsync(meeting, ct);
        return new { invalidated = true, restored = restored.Select(l => new { l.Kind, l.Quantity, l.ExpiresAt }) };
    }

    public sealed record MockExamGrantRequest(string? UserIdOrEmail, string? Kind, int Quantity, int? ValidityDays, string? Reason);

    /// <summary>Admin grant (compensation or staff testing): an audited lot with no payment.</summary>
    public async Task<object> AdminGrantAsync(string adminId, MockExamGrantRequest request, CancellationToken ct)
    {
        var kind = (request.Kind ?? string.Empty).Trim();
        if (!MockExamEntitlementKinds.All.Contains(kind)) throw ApiException.Validation("mock_exam_kind", "Choose what to grant.");
        if (request.Quantity is < 1 or > 10) throw ApiException.Validation("mock_exam_quantity", "Grant between 1 and 10.");
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length < 5) throw ApiException.Validation("mock_exam_reason_required", "Give a reason.");
        var key = (request.UserIdOrEmail ?? string.Empty).Trim();
        var lowered = key.ToLowerInvariant();
        var user = await db.Users.AsNoTracking().Where(u => u.Id == key || u.Email.ToLower() == lowered).Select(u => new { u.Id, u.Email }).FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("mock_exam_user_not_found", "No learner with that id or e-mail.");
        var now = DateTimeOffset.UtcNow;
        var days = request.ValidityDays is > 0 and <= 1095 ? request.ValidityDays.Value : Tunables.MockExamsDefaultValidityDays.Value;
        var lot = new MockExamEntitlementLot
        {
            Id = "mel_" + Guid.NewGuid().ToString("N"),
            UserId = user.Id,
            Kind = kind,
            Quantity = request.Quantity,
            Source = "admin_grant",
            SourceReference = MockExamLedger.Fit($"grant:{Guid.NewGuid():N}", 128),
            ProductName = "Admin grant",
            TermsJson = JsonSerializer.Serialize(new { grant = true, validityDays = days, reason = request.Reason.Trim() }),
            ValidFrom = now,
            ExpiresAt = now.AddDays(days),
            CreatedBy = MockExamLedger.Fit(adminId, 64),
            Note = MockExamLedger.Fit(request.Reason.Trim(), 500),
            CreatedAt = now,
        };
        db.MockExamEntitlementLots.Add(lot);
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud_{Guid.NewGuid():N}", OccurredAt = now, ActorId = adminId, ActorName = "admin",
            Action = "Mock Exam Entitlement Granted", ResourceType = "MockExamCandidate", ResourceId = user.Id,
            Details = MockExamLedger.Fit($"{kind} x{request.Quantity} for {days} days: {request.Reason.Trim()}", 2000),
        });
        await db.SaveChangesAsync(ct);
        return new { lot.Id, lot.Kind, lot.Quantity, lot.ExpiresAt };
    }

    public async Task<object> AdminCandidateLedgerAsync(string userIdOrEmail, CancellationToken ct)
    {
        var key = (userIdOrEmail ?? string.Empty).Trim();
        var lowered = key.ToLowerInvariant();
        var user = await db.Users.AsNoTracking().Where(u => u.Id == key || u.Email.ToLower() == lowered)
            .Select(u => new { u.Id, u.DisplayName, u.Email, u.ActiveProfessionId }).FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("mock_exam_user_not_found", "No learner with that id or e-mail.");
        var now = DateTimeOffset.UtcNow;
        var lots = await db.MockExamEntitlementLots.AsNoTracking().Where(l => l.UserId == user.Id).OrderBy(l => l.CreatedAt).ToListAsync(ct);
        var uses = await db.MockExamEntitlementUses.AsNoTracking().Where(u => u.UserId == user.Id).OrderBy(u => u.ReservedAt).ToListAsync(ct);
        var profile = await db.MockExamCandidateProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == user.Id, ct);
        return new
        {
            user,
            acknowledgedAt = profile?.ComputerBasedAcknowledgedAt,
            balances = await MockExamLedger.BalancesAsync(db, user.Id, now, ct),
            lots,
            uses,
        };
    }
}
