using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OetLearner.Api.Data.Migrations;

[DbContext(typeof(LearnerDbContext))]
[Migration("20270421090000_RecordingSessions")]
public sealed class RecordingSessions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE IF NOT EXISTS "RecordingClients" (
            "Id" character varying(64) PRIMARY KEY,
            "Prefix" character varying(32) NOT NULL,
            "Name" character varying(128) NOT NULL,
            "SecretHash" character varying(64) NOT NULL,
            "CreatedByAdminId" character varying(64) NOT NULL,
            "CreatedByAdminName" character varying(160) NOT NULL,
            "CreatedAt" timestamp with time zone NOT NULL,
            "ExpiresAt" timestamp with time zone NULL,
            "LastUsedAt" timestamp with time zone NULL,
            "RevokedAt" timestamp with time zone NULL,
            "RevokedByAdminId" character varying(64) NULL,
            "RevokedByAdminName" character varying(160) NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_RecordingClients_Prefix" ON "RecordingClients" ("Prefix");
        CREATE INDEX IF NOT EXISTS "IX_RecordingClients_RevokedAt" ON "RecordingClients" ("RevokedAt");

        CREATE TABLE IF NOT EXISTS "RecordingSessions" (
            "Id" uuid PRIMARY KEY,
            "TargetAuthAccountId" character varying(64) NOT NULL,
            "TargetUserId" character varying(64) NOT NULL,
            "TargetRole" character varying(32) NOT NULL,
            "TargetEmail" character varying(256) NOT NULL,
            "TargetDisplayName" character varying(256) NOT NULL,
            "StartedByAdminId" character varying(64) NOT NULL,
            "StartedByAdminName" character varying(160) NOT NULL,
            "StartedAt" timestamp with time zone NOT NULL,
            "DurationMinutes" integer NOT NULL,
            "ExpiresAt" timestamp with time zone NOT NULL,
            "IsDemoAccount" boolean NOT NULL DEFAULT false,
            "RealAccountConfirmed" boolean NOT NULL DEFAULT false,
            "Note" character varying(512) NULL,
            "ClaimedAt" timestamp with time zone NULL,
            "ClaimedByClientId" character varying(64) NULL,
            "ClaimedByClientName" character varying(128) NULL,
            "ClaimedIpAddress" character varying(64) NULL,
            "ClaimedUserAgent" character varying(256) NULL,
            "SessionFamilyId" uuid NULL,
            "RevokedAt" timestamp with time zone NULL,
            "EndedAt" timestamp with time zone NULL,
            "EndReason" character varying(64) NULL,
            "RevokedByAdminId" character varying(64) NULL,
            "RevokedByAdminName" character varying(160) NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_RecordingSessions_TargetAuthAccountId_StartedAt" ON "RecordingSessions" ("TargetAuthAccountId", "StartedAt");
        CREATE INDEX IF NOT EXISTS "IX_RecordingSessions_TargetUserId_StartedAt" ON "RecordingSessions" ("TargetUserId", "StartedAt");
        CREATE INDEX IF NOT EXISTS "IX_RecordingSessions_SessionFamilyId" ON "RecordingSessions" ("SessionFamilyId");
        CREATE INDEX IF NOT EXISTS "IX_RecordingSessions_ExpiresAt" ON "RecordingSessions" ("ExpiresAt");

        ALTER TABLE "RefreshTokenRecords" ADD COLUMN IF NOT EXISTS "RecordingSessionId" uuid NULL;
        CREATE INDEX IF NOT EXISTS "IX_RefreshTokenRecords_RecordingSessionId" ON "RefreshTokenRecords" ("RecordingSessionId") WHERE "RecordingSessionId" IS NOT NULL;

        ALTER TABLE "AiPackageCreditTransactions" ADD COLUMN IF NOT EXISTS "RecordingSessionId" uuid NULL;
        CREATE INDEX IF NOT EXISTS "IX_AiPackageCreditTransactions_RecordingSessionId" ON "AiPackageCreditTransactions" ("RecordingSessionId") WHERE "RecordingSessionId" IS NOT NULL;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP INDEX IF EXISTS "IX_AiPackageCreditTransactions_RecordingSessionId";
        ALTER TABLE "AiPackageCreditTransactions" DROP COLUMN IF EXISTS "RecordingSessionId";
        DROP INDEX IF EXISTS "IX_RefreshTokenRecords_RecordingSessionId";
        ALTER TABLE "RefreshTokenRecords" DROP COLUMN IF EXISTS "RecordingSessionId";
        DROP TABLE IF EXISTS "RecordingSessions";
        DROP TABLE IF EXISTS "RecordingClients";
        """);
}
