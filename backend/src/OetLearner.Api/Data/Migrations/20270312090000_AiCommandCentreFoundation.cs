using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// AI Command Centre foundation (owner specification v2.1, 12 Nov 2026): agent registry, immutable release bundles, environment
/// pointers, resumable jobs and steps, the per-call ledger, versioned assets, review runs / reviewer snapshots / findings /
/// adjudications, approvals, publications, the append-only hash-chained audit log and a kind-discriminated document store.
/// Additive only: no existing table is touched and no row is inserted, so deploying this changes nothing for any learner.
/// The audit table also gets a trigger that refuses UPDATE and DELETE (the trigger is not part of the EF model, so it stays out
/// of the snapshot). Id <c>20270312090000</c> sorts after <c>20270311090000_FreePracticeWeightedPolicy</c>.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270312090000_AiCommandCentreFoundation")]
public partial class AiCommandCentreFoundation : Migration
{
    private const string AuditAppendOnlySql = """
        CREATE OR REPLACE FUNCTION aicc_audit_entries_append_only() RETURNS trigger AS $$
        BEGIN
            RAISE EXCEPTION 'AiccAuditEntries is append-only: % refused', TG_OP;
        END;
        $$ LANGUAGE plpgsql;

        DROP TRIGGER IF EXISTS trg_aicc_audit_entries_append_only ON "AiccAuditEntries";

        CREATE TRIGGER trg_aicc_audit_entries_append_only
            BEFORE UPDATE OR DELETE ON "AiccAuditEntries"
            FOR EACH ROW EXECUTE FUNCTION aicc_audit_entries_append_only();
        """;

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AiccAgents",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AgentType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Skill = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                DisplayName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Activation = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                RuntimeBinding = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                MissingDependenciesJson = table.Column<string>(type: "text", nullable: false),
                Description = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
            },
            constraints: table => { table.PrimaryKey("PK_AiccAgents", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "AiccReleaseBundles",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AgentId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Number = table.Column<int>(type: "integer", nullable: false),
                Label = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                ModelConfigJson = table.Column<string>(type: "text", nullable: false),
                PromptVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                PromptText = table.Column<string>(type: "text", nullable: false),
                RulebookVersion = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                ReviewPolicyJson = table.Column<string>(type: "text", nullable: false),
                OutputSchemaJson = table.Column<string>(type: "text", nullable: false),
                KnowledgeSourcesJson = table.Column<string>(type: "text", nullable: false),
                ReleaseNotes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                IsRetired = table.Column<bool>(type: "boolean", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table => { table.PrimaryKey("PK_AiccReleaseBundles", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "AiccEnvironmentPointers",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AgentId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Environment = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                BundleId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                PreviousBundleId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                UpdatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
            },
            constraints: table => { table.PrimaryKey("PK_AiccEnvironmentPointers", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "AiccJobs",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AgentId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                BundleId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Kind = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                IdempotencyKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                InputJson = table.Column<string>(type: "text", nullable: false),
                ResultAssetVersionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ErrorCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ErrorMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                EstimatedCostUsd = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: false),
                SpendCapUsd = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Version = table.Column<int>(type: "integer", nullable: false),
            },
            constraints: table => { table.PrimaryKey("PK_AiccJobs", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "AiccJobSteps",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                JobId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Ordinal = table.Column<int>(type: "integer", nullable: false),
                Name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                IdempotencyKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                AttemptCount = table.Column<int>(type: "integer", nullable: false),
                MaxAttempts = table.Column<int>(type: "integer", nullable: false),
                InputHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                OutputJson = table.Column<string>(type: "text", nullable: true),
                ErrorMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
            },
            constraints: table => { table.PrimaryKey("PK_AiccJobSteps", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "AiccLedgerEntries",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                JobId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                StepId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ReviewRunId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                AgentId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                AssetVersionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                Provider = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Model = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                ReasoningEffort = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                InputUnits = table.Column<long>(type: "bigint", nullable: false),
                OutputUnits = table.Column<long>(type: "bigint", nullable: false),
                CachedUnits = table.Column<long>(type: "bigint", nullable: false),
                AudioSeconds = table.Column<double>(type: "double precision", nullable: false),
                Retries = table.Column<int>(type: "integer", nullable: false),
                LatencyMs = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ErrorCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                EstimatedCostUsd = table.Column<decimal>(type: "numeric(12,6)", precision: 12, scale: 6, nullable: false),
                ActualChargeUsd = table.Column<decimal>(type: "numeric(12,6)", precision: 12, scale: 6, nullable: true),
                UsageRecordId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ActorId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table => { table.PrimaryKey("PK_AiccLedgerEntries", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "AiccAssets",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Skill = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Profession = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                AssetType = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                Topic = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                Difficulty = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                Title = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                CurrentVersionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                PublishedVersionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                RequiresSecondApproval = table.Column<bool>(type: "boolean", nullable: false),
                IsArchived = table.Column<bool>(type: "boolean", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table => { table.PrimaryKey("PK_AiccAssets", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "AiccAssetVersions",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AssetId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                VersionNumber = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ContentJson = table.Column<string>(type: "text", nullable: false),
                ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SourceBundleId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                RulebookVersion = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                ParentVersionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Author = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
            },
            constraints: table => { table.PrimaryKey("PK_AiccAssetVersions", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "AiccReviewRuns",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AssetVersionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Profile = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Round = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Result = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                Degraded = table.Column<bool>(type: "boolean", nullable: false),
                DegradedReason = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                RequiredRolesJson = table.Column<string>(type: "text", nullable: false),
                ReportJson = table.Column<string>(type: "text", nullable: true),
                StartedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
            },
            constraints: table => { table.PrimaryKey("PK_AiccReviewRuns", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "AiccReviewerInputSnapshots",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ReviewRunId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Role = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                Provider = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Model = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ReasoningEffort = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                InputText = table.Column<string>(type: "text", nullable: false),
                InputHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                OutputText = table.Column<string>(type: "text", nullable: true),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                ErrorMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                LatencyMs = table.Column<int>(type: "integer", nullable: false),
                LedgerEntryId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table => { table.PrimaryKey("PK_AiccReviewerInputSnapshots", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "AiccFindings",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ReviewRunId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ExecutionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                AssetVersionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ReviewerRole = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                Provider = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Model = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                Severity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Category = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                LocationSpan = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                EvidenceQuote = table.Column<string>(type: "text", nullable: false),
                SourceRef = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                RuleId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Explanation = table.Column<string>(type: "text", nullable: false),
                SuggestedFix = table.Column<string>(type: "text", nullable: true),
                Confidence = table.Column<double>(type: "double precision", nullable: false),
                QuoteVerified = table.Column<bool>(type: "boolean", nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                DuplicateOfId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table => { table.PrimaryKey("PK_AiccFindings", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "AiccAdjudications",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                FindingId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Decision = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                Reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                ActorKind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Actor = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                IsOverride = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table => { table.PrimaryKey("PK_AiccAdjudications", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "AiccApprovals",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AssetVersionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Ordinal = table.Column<int>(type: "integer", nullable: false),
                Approver = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ApproverName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Decision = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                OpenLowFindingsJson = table.Column<string>(type: "text", nullable: false),
                OverrideReason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                Signature = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table => { table.PrimaryKey("PK_AiccApprovals", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "AiccPublications",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                AssetVersionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                TargetKind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                TargetRef = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Actor = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                RollbackTargetVersionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                WhereUsedJson = table.Column<string>(type: "text", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UnpublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
            },
            constraints: table => { table.PrimaryKey("PK_AiccPublications", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "AiccAuditEntries",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Seq = table.Column<long>(type: "bigint", nullable: false),
                Actor = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ActorName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ActorRole = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                EntityKind = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                EntityId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                BeforeJson = table.Column<string>(type: "text", nullable: true),
                AfterJson = table.Column<string>(type: "text", nullable: true),
                Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                PrevHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
            },
            constraints: table => { table.PrimaryKey("PK_AiccAuditEntries", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "AiccDocuments",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Kind = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                RefId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                BodyJson = table.Column<string>(type: "text", nullable: false),
                CreatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table => { table.PrimaryKey("PK_AiccDocuments", x => x.Id); });

        migrationBuilder.CreateIndex(name: "IX_AiccAgents_AgentType", table: "AiccAgents", column: "AgentType");
        migrationBuilder.CreateIndex(name: "IX_AiccReleaseBundles_AgentId_Number", table: "AiccReleaseBundles", columns: new[] { "AgentId", "Number" }, unique: true);
        migrationBuilder.CreateIndex(name: "IX_AiccReleaseBundles_AgentId_ContentHash", table: "AiccReleaseBundles", columns: new[] { "AgentId", "ContentHash" }, unique: true);
        migrationBuilder.CreateIndex(name: "IX_AiccEnvironmentPointers_AgentId_Environment", table: "AiccEnvironmentPointers", columns: new[] { "AgentId", "Environment" }, unique: true);
        migrationBuilder.CreateIndex(name: "IX_AiccJobs_IdempotencyKey", table: "AiccJobs", column: "IdempotencyKey", unique: true);
        migrationBuilder.CreateIndex(name: "IX_AiccJobs_Status_CreatedAt", table: "AiccJobs", columns: new[] { "Status", "CreatedAt" });
        migrationBuilder.CreateIndex(name: "IX_AiccJobSteps_JobId_Ordinal", table: "AiccJobSteps", columns: new[] { "JobId", "Ordinal" }, unique: true);
        migrationBuilder.CreateIndex(name: "IX_AiccJobSteps_IdempotencyKey", table: "AiccJobSteps", column: "IdempotencyKey", unique: true);
        migrationBuilder.CreateIndex(name: "IX_AiccLedgerEntries_CreatedAt", table: "AiccLedgerEntries", column: "CreatedAt");
        migrationBuilder.CreateIndex(name: "IX_AiccLedgerEntries_JobId", table: "AiccLedgerEntries", column: "JobId");
        migrationBuilder.CreateIndex(name: "IX_AiccAssets_Skill_AssetType", table: "AiccAssets", columns: new[] { "Skill", "AssetType" });
        migrationBuilder.CreateIndex(name: "IX_AiccAssetVersions_AssetId_VersionNumber", table: "AiccAssetVersions", columns: new[] { "AssetId", "VersionNumber" }, unique: true);
        migrationBuilder.CreateIndex(name: "IX_AiccAssetVersions_Status", table: "AiccAssetVersions", column: "Status");
        migrationBuilder.CreateIndex(name: "IX_AiccReviewRuns_AssetVersionId_Round", table: "AiccReviewRuns", columns: new[] { "AssetVersionId", "Round" });
        migrationBuilder.CreateIndex(name: "IX_AiccReviewerInputSnapshots_ReviewRunId", table: "AiccReviewerInputSnapshots", column: "ReviewRunId");
        migrationBuilder.CreateIndex(name: "IX_AiccFindings_ReviewRunId", table: "AiccFindings", column: "ReviewRunId");
        migrationBuilder.CreateIndex(name: "IX_AiccFindings_AssetVersionId_Status", table: "AiccFindings", columns: new[] { "AssetVersionId", "Status" });
        migrationBuilder.CreateIndex(name: "IX_AiccAdjudications_FindingId", table: "AiccAdjudications", column: "FindingId");
        migrationBuilder.CreateIndex(name: "IX_AiccApprovals_AssetVersionId_Ordinal", table: "AiccApprovals", columns: new[] { "AssetVersionId", "Ordinal" });
        migrationBuilder.CreateIndex(name: "IX_AiccPublications_AssetVersionId", table: "AiccPublications", column: "AssetVersionId");
        migrationBuilder.CreateIndex(name: "IX_AiccPublications_TargetKind_TargetRef_Status", table: "AiccPublications", columns: new[] { "TargetKind", "TargetRef", "Status" });
        migrationBuilder.CreateIndex(name: "IX_AiccAuditEntries_Seq", table: "AiccAuditEntries", column: "Seq", unique: true);
        migrationBuilder.CreateIndex(name: "IX_AiccAuditEntries_EntityKind_EntityId", table: "AiccAuditEntries", columns: new[] { "EntityKind", "EntityId" });
        migrationBuilder.CreateIndex(name: "IX_AiccDocuments_Kind_RefId", table: "AiccDocuments", columns: new[] { "Kind", "RefId" });

        migrationBuilder.Sql(AuditAppendOnlySql);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""DROP TRIGGER IF EXISTS trg_aicc_audit_entries_append_only ON "AiccAuditEntries";""");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS aicc_audit_entries_append_only();");

        foreach (var table in new[]
                 {
                     "AiccDocuments", "AiccAuditEntries", "AiccPublications", "AiccApprovals", "AiccAdjudications", "AiccFindings",
                     "AiccReviewerInputSnapshots", "AiccReviewRuns", "AiccAssetVersions", "AiccAssets", "AiccLedgerEntries",
                     "AiccJobSteps", "AiccJobs", "AiccEnvironmentPointers", "AiccReleaseBundles", "AiccAgents",
                 })
        {
            migrationBuilder.DropTable(name: table);
        }
    }
}
