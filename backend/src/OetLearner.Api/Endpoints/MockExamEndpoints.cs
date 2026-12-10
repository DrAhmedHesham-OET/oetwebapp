using System.Security.Claims;
using OetLearner.Api.Services;
using OetLearner.Api.Services.MockExams;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Mock Examination Centre (owner brief v1.0, 7 Dec 2026; docs/MOCK-EXAM-CENTRE-2026-12-07.md).
/// <list type="bullet">
/// <item>Public: the release status every surface reads (Coming Soon / staff / public).</item>
/// <item>Candidate (<c>/v1/mock-exams</c>): catalogue, sittings, timed Writing, Speaking booking, results. Closed (404
/// <c>mock_exams_coming_soon</c>) until the release mode allows the account.</item>
/// <item>Mentor (<c>/v1/expert/mock-exams</c>): calendar, appointments, role-player material, Speaking assessment.</item>
/// <item>Admin (<c>/v1/admin/mock-exams</c>): operations (<c>mock_exams:manage</c>) and assessment (<c>mock_exams:assess</c>).</item>
/// </list>
/// </summary>
public static class MockExamEndpoints
{
    private const string Read = "AdminMockExamsRead";
    private const string Manage = "AdminMockExamsManage";
    private const string Assess = "AdminMockExamsAssess";

    public sealed record ProblemRequest(string? Kind, string? Note);
    public sealed record ReasonRequest(string? Reason);
    public sealed record VirtualSpeakingFixtureRequest(int? CombinedScaled, string? Reason);
    public sealed record TimezoneRequest(string? Timezone);

    private static string Uid(HttpContext http) => http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw ApiException.Unauthorized("unauthorized", "Sign in again.");

    public static IEndpointRouteBuilder MapMockExamEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/mock-exams/status", (HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new
            {
                releaseMode = MockExamRelease.Mode,
                comingSoon = !MockExamRelease.IsAllowed(http.User),
                available = MockExamRelease.IsAllowed(http.User),
            });
        }).AllowAnonymous().AllowPublicWebsiteRead(app);

        MapLearner(app);
        MapExpert(app);
        MapAdmin(app);
        return app;
    }

    private static void MapLearner(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/v1/mock-exams")
            .RequireAuthorization("LearnerOnly")
            .RequireRateLimiting("PerUser")
            .AddEndpointFilter<MockExamReleaseFilter>();

        g.MapGet("/catalogue", async (HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.CatalogueAsync(Uid(http), ct)));
        g.MapPost("/acknowledge-computer-based", async (HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.AcknowledgeComputerBasedAsync(Uid(http), ct)));
        g.MapGet("/dashboard", async (HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.DashboardAsync(Uid(http), ct)));
        g.MapGet("/policy", () => Results.Ok(MockExamService.PolicyView()));
        g.MapGet("/by-mock-attempt/{mockAttemptId}", async (string mockAttemptId, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.SittingForMockAttemptAsync(Uid(http), mockAttemptId, ct)));

        g.MapPost("/sittings", async (MockExamCreateSittingRequest req, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.CreateSittingAsync(Uid(http), req, ct)));
        g.MapGet("/sittings/{id}", async (string id, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.GetSittingAsync(Uid(http), id, ct)));
        g.MapPut("/sittings/{id}/routes", async (string id, MockExamRoutesRequest req, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.ChangeRoutesAsync(Uid(http), id, req, ct)));
        g.MapPost("/sittings/{id}/cancel", async (string id, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.CancelBeforeStartAsync(Uid(http), id, ct)));
        g.MapPost("/sittings/{id}/equipment-check", async (string id, MockExamEquipmentRequest req, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.RecordEquipmentCheckAsync(Uid(http), id, req, ct)));
        g.MapPost("/sittings/{id}/start", async (string id, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.StartAsync(Uid(http), id, ct)));
        g.MapPost("/sittings/{id}/launch/{component}", async (string id, string component, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.LaunchObjectiveAsync(Uid(http), id, component, ct)));

        g.MapGet("/sittings/{id}/writing", async (string id, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.GetWritingAsync(Uid(http), id, ct)));
        g.MapPost("/sittings/{id}/writing/start", async (string id, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.StartWritingAsync(Uid(http), id, ct)));
        g.MapPut("/sittings/{id}/writing", async (string id, MockExamWritingSaveRequest req, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.SaveWritingAsync(Uid(http), id, req, ct)));
        g.MapPost("/sittings/{id}/writing/submit", async (string id, MockExamWritingSubmitRequest req, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.SubmitWritingAsync(Uid(http), id, req, ct)));
        g.MapGet("/sittings/{id}/writing/review", async (string id, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.CandidateWritingReviewAsync(Uid(http), id, ct)));

        g.MapPost("/sittings/{id}/speaking/virtual/start", async (string id, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.StartVirtualSpeakingAsync(Uid(http), id, ct)));
        g.MapGet("/sittings/{id}/speaking/slots", async (string id, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.CandidateSlotsAsync(Uid(http), id, ct)));
        g.MapPost("/sittings/{id}/speaking/book", async (string id, MockExamBookRequest req, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.BookMentorAsync(Uid(http), id, req, ct)));
        g.MapPost("/sittings/{id}/speaking/reschedule", async (string id, MockExamBookRequest req, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.RescheduleAsync(Uid(http), Uid(http), id, req, platformResponsible: false, ct)));
        g.MapPost("/sittings/{id}/speaking/forfeit", async (string id, MockExamForfeitRequest req, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.ForfeitSpeakingAsync(Uid(http), id, req, ct)));

        g.MapGet("/sittings/{id}/result", async (string id, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.CandidateResultAsync(Uid(http), id, ct)));
        g.MapGet("/sittings/{id}/result/pdf", async (string id, HttpContext http, MockExamService s, CancellationToken ct) =>
        {
            var (bytes, name) = await s.CandidateStatementPdfAsync(Uid(http), id, ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.File(bytes, "application/pdf", name);
        });
        g.MapGet("/assessments/{assessmentId}/files/{kind}", async (string assessmentId, string kind, HttpContext http, MockExamService s, CancellationToken ct) =>
        {
            var file = await s.OpenAssessmentFileAsync(assessmentId, kind, Uid(http), isAdmin: false, asCandidate: true, ct);
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.Stream(file.Stream, file.ContentType, file.FileName, enableRangeProcessing: true);
        });
    }

    private static void MapExpert(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/v1/expert/mock-exams").RequireAuthorization("ExpertOnly").RequireRateLimiting("PerUser");

        g.MapGet("/me", async (HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.MentorSelfAsync(Uid(http), ct)));
        g.MapPut("/me/professions", async (MockExamMentorProfessionsRequest req, HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.MentorSetProfessionsAsync(Uid(http), req, ct)));
        g.MapPut("/me/timezone", async (TimezoneRequest req, HttpContext http, MockExamService s, CancellationToken ct) =>
        {
            var mentor = await s.MentorForExpertAsync(Uid(http), ct);
            return Results.Ok(await s.SetMentorTimezoneAsync(mentor.Id, req.Timezone, ct));
        });
        g.MapPost("/me/availability/rules", async (MockExamAvailabilityRuleRequest req, HttpContext http, MockExamService s, CancellationToken ct) =>
        {
            var mentor = await s.MentorForExpertAsync(Uid(http), ct);
            return Results.Ok(await s.AddAvailabilityRuleAsync(mentor.Id, req, ct));
        });
        g.MapDelete("/me/availability/rules/{ruleId}", async (string ruleId, HttpContext http, MockExamService s, CancellationToken ct) =>
        {
            var mentor = await s.MentorForExpertAsync(Uid(http), ct);
            return Results.Ok(await s.DeleteAvailabilityRuleAsync(mentor.Id, ruleId, ct));
        });
        g.MapPost("/me/availability/overrides", async (MockExamAvailabilityOverrideRequest req, HttpContext http, MockExamService s, CancellationToken ct) =>
        {
            var mentor = await s.MentorForExpertAsync(Uid(http), ct);
            return Results.Ok(await s.AddAvailabilityOverrideAsync(mentor.Id, req, ct));
        });
        g.MapDelete("/me/availability/overrides/{overrideId}", async (string overrideId, HttpContext http, MockExamService s, CancellationToken ct) =>
        {
            var mentor = await s.MentorForExpertAsync(Uid(http), ct);
            return Results.Ok(await s.DeleteAvailabilityOverrideAsync(mentor.Id, overrideId, ct));
        });

        g.MapGet("/bookings", async (HttpContext http, MockExamService s, CancellationToken ct) => Results.Ok(await s.MentorBookingsAsync(Uid(http), ct)));
        g.MapGet("/bookings/{bookingId}/materials", async (string bookingId, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.MentorMaterialsAsync(Uid(http), bookingId, isAdmin: false, ct)));
        g.MapPost("/bookings/{bookingId}/complete", async (string bookingId, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.MentorConfirmCompletedAsync(Uid(http), bookingId, isAdmin: false, ct)));
        g.MapPost("/bookings/{bookingId}/problem", async (string bookingId, ProblemRequest req, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.MentorReportProblemAsync(Uid(http), bookingId, (req.Kind ?? string.Empty).Trim(), req.Note, isAdmin: false, ct)));

        MapAssessmentRoutes(g, isAdmin: false, readPolicy: null, writePolicy: null);
    }

    private static void MapAssessmentRoutes(RouteGroupBuilder g, bool isAdmin, string? readPolicy, string? writePolicy)
    {
        RouteHandlerBuilder R(RouteHandlerBuilder b) => readPolicy is null ? b : b.WithAdminRead(readPolicy);
        RouteHandlerBuilder W(RouteHandlerBuilder b) => writePolicy is null ? b : b.WithAdminWrite(writePolicy);

        R(g.MapGet("/assessments", async (string? component, bool? includePublished, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.AssessmentQueueAsync(Uid(http), isAdmin, component, includePublished ?? false, ct))));
        R(g.MapGet("/assessments/{id}", async (string id, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.AssessmentDetailAsync(id, Uid(http), isAdmin, ct))));
        W(g.MapPut("/assessments/{id}/draft", async (string id, MockExamAssessmentDraftRequest req, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.SaveAssessmentDraftAsync(id, Uid(http), isAdmin, req, ct))));
        W(g.MapPost("/assessments/{id}/files/{kind}", async (string id, string kind, HttpContext http, IFormFile file, int? durationSeconds, MockExamService s, CancellationToken ct) =>
        {
            await using var stream = file.OpenReadStream();
            return Results.Ok(await s.UploadAssessmentFileAsync(id, Uid(http), isAdmin, kind, stream, file.ContentType, file.Length, durationSeconds, ct));
        }).DisableAntiforgery());
        W(g.MapDelete("/assessments/{id}/files/{kind}", async (string id, string kind, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.RemoveAssessmentFileAsync(id, Uid(http), isAdmin, kind, ct))));
        W(g.MapPost("/assessments/{id}/publish", async (string id, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.PublishAssessmentAsync(id, Uid(http), isAdmin, ct))));
        R(g.MapGet("/assessments/{id}/files/{kind}", async (string id, string kind, HttpContext http, MockExamService s, CancellationToken ct) =>
        {
            var file = await s.OpenAssessmentFileAsync(id, kind, Uid(http), isAdmin, asCandidate: false, ct);
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.Stream(file.Stream, file.ContentType, file.FileName, enableRangeProcessing: true);
        }));
    }

    private static void MapAdmin(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/v1/admin/mock-exams").RequireAuthorization("AdminOnly").RequireRateLimiting("PerUser");

        g.MapGet("/overview", async (MockExamService s, CancellationToken ct) => Results.Ok(await s.AdminOverviewAsync(ct))).WithAdminRead(Read);
        // Admin-click scoring self-check (owner addendum v1.2): pure mapping checks + read-only audit of published results.
        g.MapPost("/scoring-self-check", async (MockExamService s, CancellationToken ct) => Results.Ok(await s.ScoringSelfCheckAsync(ct))).WithAdminRead(Read);
        g.MapGet("/sittings", async (string? state, string? q, MockExamService s, CancellationToken ct) => Results.Ok(await s.AdminSittingsAsync(state, q, ct))).WithAdminRead(Read);
        g.MapGet("/sittings/{id}", async (string id, MockExamService s, CancellationToken ct) => Results.Ok(await s.AdminSittingDetailAsync(id, ct))).WithAdminRead(Read);
        g.MapGet("/sittings/{id}/statement.pdf", async (string id, HttpContext http, MockExamService s, CancellationToken ct) =>
        {
            var (bytes, name) = await s.AdminStatementPdfAsync(id, ct);
            http.Response.Headers.CacheControl = "no-store";
            return Results.File(bytes, "application/pdf", name);
        }).WithAdminRead(Read);
        g.MapPost("/sittings/{id}/sync", async (string id, MockExamService s, CancellationToken ct) =>
        {
            await s.SyncSittingAsync(id, ct);
            return Results.Ok(await s.AdminSittingDetailAsync(id, ct));
        }).WithAdminWrite(Manage);
        g.MapPost("/sittings/{id}/invalidate", async (string id, ReasonRequest req, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.InvalidateSittingAsync(id, Uid(http), req.Reason ?? string.Empty, ct))).WithAdminWrite(Manage);
        g.MapPost("/sittings/{id}/reopen-speaking", async (string id, ReasonRequest req, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.ReopenSpeakingAsync(id, Uid(http), req.Reason ?? string.Empty, ct))).WithAdminWrite(Manage);
        g.MapPost("/sittings/{id}/close-speaking", async (string id, ReasonRequest req, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.AdminCloseSpeakingAsync(id, Uid(http), req.Reason ?? string.Empty, ct))).WithAdminWrite(Manage);
        // Staff test fixture (owner brief 10 Dec 2026): completes a running virtual Speaking session of a MEC-TEST sitting; refused while the Centre is public.
        g.MapPost("/sittings/{id}/test-fixture/virtual-speaking", async (string id, VirtualSpeakingFixtureRequest req, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.AdminApplyVirtualSpeakingFixtureAsync(id, Uid(http), req.CombinedScaled, req.Reason ?? string.Empty, ct))).WithAdminWrite(Manage);
        g.MapPost("/sittings/{id}/retry-writing", async (string id, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.RetryStandardWritingAsync(id, Uid(http), ct))).WithAdminWrite(Manage);
        g.MapGet("/sittings/{id}/speaking/slots", async (string id, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.AdminSlotsAsync(id, ct))).WithAdminRead(Read);
        g.MapPost("/sittings/{id}/speaking/rebook", async (string id, MockExamBookRequest req, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.RescheduleAsync(Uid(http), null, id, req, platformResponsible: true, ct))).WithAdminWrite(Manage);

        g.MapPost("/bookings/{bookingId}/meeting", async (string bookingId, MockExamService.MockExamMeetingRequest req, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.AdminSetMeetingAsync(bookingId, Uid(http), req, ct))).WithAdminWrite(Manage);
        g.MapGet("/bookings/{bookingId}/materials", async (string bookingId, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.MentorMaterialsAsync(Uid(http), bookingId, isAdmin: true, ct))).WithAdminRead(Read);
        g.MapPost("/bookings/{bookingId}/complete", async (string bookingId, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.MentorConfirmCompletedAsync(Uid(http), bookingId, isAdmin: true, ct))).WithAdminWrite(Manage);
        g.MapPost("/bookings/{bookingId}/problem", async (string bookingId, ProblemRequest req, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.MentorReportProblemAsync(Uid(http), bookingId, (req.Kind ?? string.Empty).Trim(), req.Note, isAdmin: true, ct))).WithAdminWrite(Manage);
        g.MapPost("/messages/{messageId}/resend", async (string messageId, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.AdminResendMessageAsync(messageId, Uid(http), ct))).WithAdminWrite(Manage);

        g.MapGet("/candidates/ledger", async (string q, MockExamService s, CancellationToken ct) => Results.Ok(await s.AdminCandidateLedgerAsync(q, ct))).WithAdminRead(Read);
        g.MapPost("/grants", async (MockExamService.MockExamGrantRequest req, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.AdminGrantAsync(Uid(http), req, ct))).WithAdminWrite(Manage);

        g.MapGet("/sets", async (MockExamService s, CancellationToken ct) => Results.Ok(await s.AdminSetsAsync(ct))).WithAdminRead(Read);
        g.MapGet("/sets/{id}", async (string id, MockExamService s, CancellationToken ct) => Results.Ok(await s.AdminSetAsync(id, ct))).WithAdminRead(Read);
        g.MapPost("/sets/import", async (MockExamSetImportRequest req, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.ImportSetAsync(Uid(http), req.Manifest, ct))).WithAdminWrite(Manage);
        g.MapPut("/sets/{id}", async (string id, MockExamSetImportRequest req, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.UpdateSetAsync(Uid(http), id, req.Manifest, ct))).WithAdminWrite(Manage);
        g.MapPost("/sets/test-copy", async (MockExamTestCopyRequest req, HttpContext http, OetLearner.Api.Data.LearnerDbContext db,
                OetLearner.Api.Services.Reading.IReadingStructureService reading, CancellationToken ct)
            => Results.Ok(await MockExamTestContent.CreateAsync(db, reading, Uid(http), req, ct))).WithAdminWrite(Manage);
        g.MapPost("/sets/{id}/validate", async (string id, MockExamService s, CancellationToken ct) => Results.Ok(await s.ValidateSetAsync(id, ct))).WithAdminWrite(Manage);
        g.MapPost("/sets/{id}/transition", async (string id, MockExamSetTransitionRequest req, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.TransitionSetAsync(Uid(http), id, req.Action, ct))).WithAdminWrite(Manage);

        g.MapGet("/products", async (MockExamService s, CancellationToken ct) => Results.Ok(await s.AdminProductsAsync(ct))).WithAdminRead(Read);
        g.MapPost("/products", async (MockExamProductRequest req, HttpContext http, AdminService admin, MockExamService s, CancellationToken ct) =>
        {
            var (create, _) = MockExamService.ProductRequests(req);
            await admin.CreateBillingAddOnAsync(Uid(http), AdminName(http), create, ct);
            return Results.Ok(await s.AdminProductsAsync(ct));
        }).WithAdminWrite(Manage);
        g.MapPut("/products/{addOnId}", async (string addOnId, MockExamProductRequest req, HttpContext http, AdminService admin, MockExamService s, CancellationToken ct) =>
        {
            await s.EnsureMockProductAsync(addOnId, ct);
            var (_, update) = MockExamService.ProductRequests(req);
            await admin.UpdateBillingAddOnAsync(Uid(http), AdminName(http), addOnId, update, ct);
            return Results.Ok(await s.AdminProductsAsync(ct));
        }).WithAdminWrite(Manage);

        g.MapGet("/mentors", async (MockExamService s, CancellationToken ct) => Results.Ok(await s.AdminMentorsAsync(ct))).WithAdminRead(Read);
        g.MapPost("/mentors", async (MockExamMentorUpsertRequest req, HttpContext http, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.AdminUpsertMentorAsync(Uid(http), req, ct))).WithAdminWrite(Manage);
        g.MapGet("/mentors/{mentorId}/availability", async (string mentorId, MockExamService s, CancellationToken ct) => Results.Ok(await s.AvailabilityAsync(mentorId, ct))).WithAdminRead(Read);
        g.MapPut("/mentors/{mentorId}/timezone", async (string mentorId, TimezoneRequest req, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.SetMentorTimezoneAsync(mentorId, req.Timezone, ct))).WithAdminWrite(Manage);
        g.MapPost("/mentors/{mentorId}/availability/rules", async (string mentorId, MockExamAvailabilityRuleRequest req, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.AddAvailabilityRuleAsync(mentorId, req, ct))).WithAdminWrite(Manage);
        g.MapDelete("/mentors/{mentorId}/availability/rules/{ruleId}", async (string mentorId, string ruleId, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.DeleteAvailabilityRuleAsync(mentorId, ruleId, ct))).WithAdminWrite(Manage);
        g.MapPost("/mentors/{mentorId}/availability/overrides", async (string mentorId, MockExamAvailabilityOverrideRequest req, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.AddAvailabilityOverrideAsync(mentorId, req, ct))).WithAdminWrite(Manage);
        g.MapDelete("/mentors/{mentorId}/availability/overrides/{overrideId}", async (string mentorId, string overrideId, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.DeleteAvailabilityOverrideAsync(mentorId, overrideId, ct))).WithAdminWrite(Manage);
        g.MapGet("/calendar", async (string? profession, int? days, MockExamService s, CancellationToken ct)
            => Results.Ok(await s.AdminCalendarAsync(profession, days ?? 14, ct))).WithAdminRead(Read);

        MapAssessmentRoutes(g, isAdmin: true, readPolicy: Assess, writePolicy: Assess);
    }

    private static string AdminName(HttpContext http) => http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
}
