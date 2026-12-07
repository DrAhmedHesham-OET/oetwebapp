using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>Mock Examination Centre (owner brief v1.0, 07 Dec 2026): dedicated entitlement ledger, exclusive sets,
/// sittings and sections, human assessments, mentors and bookings, the canonical result record, the email outbox,
/// the sitting timeline and candidate acknowledgements. Additive only; no existing table changes.</summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270327090000_MockExamCentre")]
public partial class MockExamCentre : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MockExamEntitlementLots",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Quantity = table.Column<int>(type: "integer", nullable: false),
                Source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                SourceReference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ProductCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ProductName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                UnitPricePaid = table.Column<decimal>(type: "numeric(12,2)", nullable: true),
                Currency = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                QuoteId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                PaymentReference = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                TermsJson = table.Column<string>(type: "text", nullable: false),
                ValidFrom = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ReversedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ReversalReference = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                RestoredForSittingId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                CreatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MockExamEntitlementLots", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamEntitlementLots_UserId_Kind",
            table: "MockExamEntitlementLots",
            columns: new[] { "UserId", "Kind" });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamEntitlementLots_SourceReference",
            table: "MockExamEntitlementLots",
            column: "SourceReference",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MockExamEntitlementLots_QuoteId",
            table: "MockExamEntitlementLots",
            column: "QuoteId");

        migrationBuilder.CreateTable(
            name: "MockExamEntitlementUses",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                LotId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                SittingId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ReservedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ConsumedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ReleasedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MockExamEntitlementUses", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamEntitlementUses_UserId_State",
            table: "MockExamEntitlementUses",
            columns: new[] { "UserId", "State" });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamEntitlementUses_LotId",
            table: "MockExamEntitlementUses",
            column: "LotId");

        migrationBuilder.CreateIndex(
            name: "IX_MockExamEntitlementUses_SittingId_Kind",
            table: "MockExamEntitlementUses",
            columns: new[] { "SittingId", "Kind" },
            unique: true);

        migrationBuilder.CreateTable(
            name: "MockExamSets",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ProfessionsCsv = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                ListeningPaperId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ReadingPaperId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                FormsJson = table.Column<string>(type: "text", nullable: false),
                ManifestJson = table.Column<string>(type: "text", nullable: false),
                ScoringMappingVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CalibrationReference = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                ValidationJson = table.Column<string>(type: "text", nullable: false),
                ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                MockBundleId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ListeningBundleSectionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ReadingBundleSectionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                CreatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ReviewedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ApprovedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                RetiredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MockExamSets", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamSets_Code_Version",
            table: "MockExamSets",
            columns: new[] { "Code", "Version" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MockExamSets_Status",
            table: "MockExamSets",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "IX_MockExamSets_ContentHash",
            table: "MockExamSets",
            column: "ContentHash");

        migrationBuilder.CreateTable(
            name: "MockExamSittings",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Reference = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Profession = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                TargetCountry = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                SetId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SetCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SetVersion = table.Column<int>(type: "integer", nullable: false),
                WritingScenarioId = table.Column<Guid>(type: "uuid", nullable: true),
                SpeakingMockSetId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                WritingRoute = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                SpeakingRoute = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                State = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                MockAttemptId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                CandidateTimezone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                EquipmentCheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LrwCompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                SpeakingCompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                StartBy = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                InvalidatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                InvalidatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                InvalidationReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                RestoredFromSittingId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MockExamSittings", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamSittings_UserId_State",
            table: "MockExamSittings",
            columns: new[] { "UserId", "State" });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamSittings_Reference",
            table: "MockExamSittings",
            column: "Reference",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MockExamSittings_State_UpdatedAt",
            table: "MockExamSittings",
            columns: new[] { "State", "UpdatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamSittings_MockAttemptId",
            table: "MockExamSittings",
            column: "MockAttemptId");

        migrationBuilder.CreateTable(
            name: "MockExamSections",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SittingId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Component = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                SequenceOrder = table.Column<int>(type: "integer", nullable: false),
                Route = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                State = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                ContentPaperId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                MockSectionAttemptId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ContentAttemptId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                WritingSubmissionId = table.Column<Guid>(type: "uuid", nullable: true),
                ResponseText = table.Column<string>(type: "text", nullable: true),
                ResponseRevision = table.Column<int>(type: "integer", nullable: false),
                ResponseSavedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ReadingEndsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DeadlineAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                SubmitTrigger = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                RawScore = table.Column<int>(type: "integer", nullable: true),
                RawMax = table.Column<int>(type: "integer", nullable: true),
                ScaledScore = table.Column<int>(type: "integer", nullable: true),
                Grade = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                ScoreSource = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ScoringVersion = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                AssessmentDueAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ScoredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                FailureReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MockExamSections", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamSections_SittingId_Component",
            table: "MockExamSections",
            columns: new[] { "SittingId", "Component" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MockExamSections_UserId_State",
            table: "MockExamSections",
            columns: new[] { "UserId", "State" });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamSections_ContentAttemptId",
            table: "MockExamSections",
            column: "ContentAttemptId");

        migrationBuilder.CreateIndex(
            name: "IX_MockExamSections_WritingSubmissionId",
            table: "MockExamSections",
            column: "WritingSubmissionId");

        migrationBuilder.CreateIndex(
            name: "IX_MockExamSections_State_DeadlineAt",
            table: "MockExamSections",
            columns: new[] { "State", "DeadlineAt" });

        migrationBuilder.CreateTable(
            name: "MockExamAssessments",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SittingId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SectionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CandidateUserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Component = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Route = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                AssessorUserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DueAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CriterionScoresJson = table.Column<string>(type: "text", nullable: false),
                ScaledScore = table.Column<int>(type: "integer", nullable: true),
                Grade = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                WrittenFeedback = table.Column<string>(type: "text", nullable: true),
                VoiceMediaAssetId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                VoiceDurationSeconds = table.Column<int>(type: "integer", nullable: true),
                DocumentMediaAssetId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                DraftSavedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DraftSavedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                PublishedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                OverdueEscalatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MockExamAssessments", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamAssessments_SittingId_Component",
            table: "MockExamAssessments",
            columns: new[] { "SittingId", "Component" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MockExamAssessments_State_DueAt",
            table: "MockExamAssessments",
            columns: new[] { "State", "DueAt" });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamAssessments_AssessorUserId_State",
            table: "MockExamAssessments",
            columns: new[] { "AssessorUserId", "State" });

        migrationBuilder.CreateTable(
            name: "MockExamMentors",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ExpertUserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                TutorProfileId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                DisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ProfessionsCsv = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MockExamMentors", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamMentors_ExpertUserId",
            table: "MockExamMentors",
            column: "ExpertUserId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MockExamMentors_TutorProfileId",
            table: "MockExamMentors",
            column: "TutorProfileId");

        migrationBuilder.CreateTable(
            name: "MockExamBookings",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SittingId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                MentorId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                MentorUserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                TutorProfileId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                StartUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                EndUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CandidateTimezone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                RescheduleCount = table.Column<int>(type: "integer", nullable: false),
                PolicyVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                PolicyAcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ZoomMeetingId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ZoomJoinUrl = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                ZoomStartUrl = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                ZoomPassword = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ZoomStatus = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ZoomError = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ZoomAttempts = table.Column<int>(type: "integer", nullable: false),
                CompletionConfirmedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CompletionConfirmedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                RemindersSent = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ForfeitedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ReplacedByBookingId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MockExamBookings", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamBookings_SittingId",
            table: "MockExamBookings",
            column: "SittingId");

        migrationBuilder.CreateIndex(
            name: "IX_MockExamBookings_MentorId_StartUtc",
            table: "MockExamBookings",
            columns: new[] { "MentorId", "StartUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamBookings_Status_StartUtc",
            table: "MockExamBookings",
            columns: new[] { "Status", "StartUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamBookings_TutorProfileId_StartUtc",
            table: "MockExamBookings",
            columns: new[] { "TutorProfileId", "StartUtc" });

        migrationBuilder.CreateTable(
            name: "MockExamResults",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SittingId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Reference = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Profession = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                TargetCountry = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ListeningRaw = table.Column<int>(type: "integer", nullable: true),
                ListeningScaled = table.Column<int>(type: "integer", nullable: true),
                ListeningGrade = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                ReadingRaw = table.Column<int>(type: "integer", nullable: true),
                ReadingScaled = table.Column<int>(type: "integer", nullable: true),
                ReadingGrade = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                WritingScaled = table.Column<int>(type: "integer", nullable: true),
                WritingGrade = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                SpeakingScaled = table.Column<int>(type: "integer", nullable: true),
                SpeakingGrade = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                WritingRoute = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                SpeakingRoute = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                SpeakingStatus = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                ScoringVersionsJson = table.Column<string>(type: "text", nullable: false),
                CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                EmailStatus = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                EmailSentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MockExamResults", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamResults_SittingId",
            table: "MockExamResults",
            column: "SittingId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MockExamResults_UserId_UpdatedAt",
            table: "MockExamResults",
            columns: new[] { "UserId", "UpdatedAt" });

        migrationBuilder.CreateTable(
            name: "MockExamMessages",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SittingId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                BookingId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Kind = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                DedupeKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                RecipientUserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ToEmail = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                Subject = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                PayloadJson = table.Column<string>(type: "text", nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ClaimedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                ProviderMessageId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MockExamMessages", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamMessages_DedupeKey",
            table: "MockExamMessages",
            column: "DedupeKey",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MockExamMessages_Status_NextAttemptAt",
            table: "MockExamMessages",
            columns: new[] { "Status", "NextAttemptAt" });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamMessages_SittingId",
            table: "MockExamMessages",
            column: "SittingId");

        migrationBuilder.CreateTable(
            name: "MockExamSittingEvents",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SittingId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Kind = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Severity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ActorId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                DetailsJson = table.Column<string>(type: "text", nullable: false),
                OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MockExamSittingEvents", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamSittingEvents_SittingId_OccurredAt",
            table: "MockExamSittingEvents",
            columns: new[] { "SittingId", "OccurredAt" });

        migrationBuilder.CreateIndex(
            name: "IX_MockExamSittingEvents_Kind_OccurredAt",
            table: "MockExamSittingEvents",
            columns: new[] { "Kind", "OccurredAt" });

        migrationBuilder.CreateTable(
            name: "MockExamCandidateProfiles",
            columns: table => new
            {
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ComputerBasedAcknowledgedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                AcknowledgementVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MockExamCandidateProfiles", x => x.UserId);
            });

    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "MockExamCandidateProfiles");
        migrationBuilder.DropTable(name: "MockExamSittingEvents");
        migrationBuilder.DropTable(name: "MockExamMessages");
        migrationBuilder.DropTable(name: "MockExamResults");
        migrationBuilder.DropTable(name: "MockExamBookings");
        migrationBuilder.DropTable(name: "MockExamMentors");
        migrationBuilder.DropTable(name: "MockExamAssessments");
        migrationBuilder.DropTable(name: "MockExamSections");
        migrationBuilder.DropTable(name: "MockExamSittings");
        migrationBuilder.DropTable(name: "MockExamSets");
        migrationBuilder.DropTable(name: "MockExamEntitlementUses");
        migrationBuilder.DropTable(name: "MockExamEntitlementLots");
    }
}
