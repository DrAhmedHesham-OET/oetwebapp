using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Owner brief 21 Nov 2026: the Webinars Management System (docs/WEBINARS.md). Four new tables and nothing else: the webinar,
/// one row per registration, the email outbox / send log, and the Zoom attendance evidence. No existing table is touched.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270315090000_Webinars")]
public partial class Webinars : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Webinars",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Slug = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Subtitle = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                DescriptionMarkup = table.Column<string>(type: "text", nullable: false),
                AgendaMarkup = table.Column<string>(type: "text", nullable: false),
                PresenterName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                PresenterTitle = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                PresenterBio = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                SpeakerPhotoKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                PosterKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                PosterAltText = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                Audience = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ProfessionsCsv = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                Language = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                StartsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DurationMinutes = table.Column<int>(type: "integer", nullable: false),
                TimeZoneId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                RegistrationOpensAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                RegistrationClosesAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Visibility = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                IsFeatured = table.Column<bool>(type: "boolean", nullable: false),
                Capacity = table.Column<int>(type: "integer", nullable: true),
                RegistrationDisabled = table.Column<bool>(type: "boolean", nullable: false),
                PhoneField = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ProfessionField = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                CountryField = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ZoomMode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ZoomEventType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ZoomEventId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                ZoomOccurrenceId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                ZoomHostUserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                ZoomApprovalType = table.Column<int>(type: "integer", nullable: true),
                ZoomJoinUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                ZoomSyncStatus = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ZoomSyncError = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ZoomSyncedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ConfirmationSubject = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                ConfirmationPreheader = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                ConfirmationBodyMarkup = table.Column<string>(type: "text", nullable: false),
                ConfirmationCtaLabel = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                SenderDisplayName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                EmailVersion = table.Column<int>(type: "integer", nullable: false),
                LastTestEmailVersion = table.Column<int>(type: "integer", nullable: false),
                LastTestEmailAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LastTestEmailTo = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                RemindersEnabled = table.Column<bool>(type: "boolean", nullable: false),
                ReminderHoursCsv = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                FollowUpEnabled = table.Column<bool>(type: "boolean", nullable: false),
                FollowUpSubject = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                FollowUpBodyMarkup = table.Column<string>(type: "text", nullable: false),
                FollowUpHoursAfter = table.Column<int>(type: "integer", nullable: false),
                RecordingUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                ResourcesMarkup = table.Column<string>(type: "text", nullable: false),
                ReplayPublished = table.Column<bool>(type: "boolean", nullable: false),
                PostEventNotes = table.Column<string>(type: "text", nullable: true),
                AttendanceSyncStatus = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                AttendanceSyncedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                AttendanceSyncError = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                AttendanceSyncDueAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                AttendanceSyncAttempts = table.Column<int>(type: "integer", nullable: false),
                UnmatchedParticipants = table.Column<int>(type: "integer", nullable: false),
                ScheduleVersion = table.Column<int>(type: "integer", nullable: false),
                PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CancelledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CancellationReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ArchivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                RescheduledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DuplicatedFromId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                CreatedByAdminId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedByAdminName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Webinars", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "WebinarRegistrations",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                WebinarId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                FirstName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                LastName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                EmailNormalized = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Phone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                Profession = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Country = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                MarketingConsent = table.Column<bool>(type: "boolean", nullable: false),
                MarketingConsentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                PrivacyPolicyVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Source = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                SourceCampaign = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                IpHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                JoinToken = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ZoomRegistrantId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                ZoomJoinUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                ZoomEventIdProvisioned = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                ZoomStatus = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                ZoomError = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ZoomAttempts = table.Column<int>(type: "integer", nullable: false),
                ZoomNextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                EmailStatus = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ConfirmationSentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LastEmailAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LastEmailError = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                ResendCount = table.Column<int>(type: "integer", nullable: false),
                ResendWindowStartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LastResendAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                AttendanceStatus = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                AttendanceSource = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                FirstJoinAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LastLeaveAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                TotalDurationSeconds = table.Column<int>(type: "integer", nullable: true),
                JoinCount = table.Column<int>(type: "integer", nullable: false),
                AttendanceSyncedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                AttendanceOverrideReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                AttendanceOverrideBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                AttendanceOverrideAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CancelledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CancelledReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                AnonymisedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WebinarRegistrations", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "WebinarMessages",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                WebinarId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                RegistrationId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                DedupeKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ToEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Subject = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                PayloadJson = table.Column<string>(type: "text", nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ClaimedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LastError = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ProviderMessageId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                RequestedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WebinarMessages", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "WebinarAttendanceSegments",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                WebinarId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                RegistrationId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ZoomInstanceUuid = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                ZoomRegistrantId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                ZoomParticipantId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                DisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                JoinAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LeaveAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DurationSeconds = table.Column<int>(type: "integer", nullable: false),
                MatchedBy = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                Source = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                SyncedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WebinarAttendanceSegments", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Webinars_Slug",
            table: "Webinars",
            column: "Slug",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Webinars_Status_StartsAt",
            table: "Webinars",
            columns: new[] { "Status", "StartsAt" });

        migrationBuilder.CreateIndex(
            name: "IX_WebinarRegistrations_WebinarId_EmailNormalized",
            table: "WebinarRegistrations",
            columns: new[] { "WebinarId", "EmailNormalized" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_WebinarRegistrations_JoinToken",
            table: "WebinarRegistrations",
            column: "JoinToken",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_WebinarRegistrations_EmailNormalized",
            table: "WebinarRegistrations",
            column: "EmailNormalized");

        migrationBuilder.CreateIndex(
            name: "IX_WebinarRegistrations_UserId",
            table: "WebinarRegistrations",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_WebinarRegistrations_Status_ZoomNextAttemptAt",
            table: "WebinarRegistrations",
            columns: new[] { "Status", "ZoomNextAttemptAt" });

        migrationBuilder.CreateIndex(
            name: "IX_WebinarMessages_DedupeKey",
            table: "WebinarMessages",
            column: "DedupeKey",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_WebinarMessages_Status_NextAttemptAt",
            table: "WebinarMessages",
            columns: new[] { "Status", "NextAttemptAt" });

        migrationBuilder.CreateIndex(
            name: "IX_WebinarMessages_WebinarId_CreatedAt",
            table: "WebinarMessages",
            columns: new[] { "WebinarId", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_WebinarMessages_RegistrationId",
            table: "WebinarMessages",
            column: "RegistrationId");

        migrationBuilder.CreateIndex(
            name: "IX_WebinarAttendanceSegments_WebinarId_RegistrationId",
            table: "WebinarAttendanceSegments",
            columns: new[] { "WebinarId", "RegistrationId" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "WebinarAttendanceSegments");
        migrationBuilder.DropTable(name: "WebinarMessages");
        migrationBuilder.DropTable(name: "WebinarRegistrations");
        migrationBuilder.DropTable(name: "Webinars");
    }
}
