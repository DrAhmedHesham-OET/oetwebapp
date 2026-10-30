using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Final Master brief (owner, 30 Oct 2026, "OET_FINAL_MASTER_FOR_FAISAL"): supersedes every earlier poster, pricing and access PDF.
///
/// <list type="bullet">
/// <item><b>Final prices.</b> Classic Full Course + SAMI is GBP 105 for Medicine, Pharmacy, Physiotherapy and Modified Allied Health
/// (<c>full-condensed-medicine</c>, <c>full-pharmacy</c>, <c>full-physiotherapy</c>, <c>full-allied-health</c>); Classic Nursing is
/// GBP 65 and the Nursing Premium Bundle GBP 105 (<c>full-nursing</c>, <c>full-nursing-premium</c>). A price moves only while the
/// plan still holds one of the previous list prices, as a new immutable plan version, so an admin's own later price is never
/// overwritten and existing subscriptions keep what they paid.</item>
/// <item><b>Retired from NEW sale (hidden only, nothing deleted, every subscriber keeps access):</b> the old Nursing Course +
/// Assessment Package GBP 75 (<c>full-nursing-assessment</c>); the legacy Full Crash GBP 65 / 75 / 85 (<c>crash-course</c>,
/// <c>crash-3letters</c>, <c>crash-5letters</c>), replaced by the three new Full Crash tiers; and the Nursing rows of Ultimate, the
/// Full OET Course and the Complete OET Bundle (<c>ultimate-nursing</c>, <c>full-practice-nursing</c>, <c>full-tutorbook-nursing</c>),
/// because Nursing is never sold those tiers (the server also refuses them by plan code).</item>
/// </list>
///
/// <para>Idempotent (each step acts only on a row still in the previous state) and Postgres-only, same method as
/// <c>20270227100000_PhysiotherapyClassicPrice100</c>. Re-show a plan or change a price in Admin > Billing > Pricing if ever needed.</para>
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270228090000_FinalMasterCatalog30Oct")]
public partial class FinalMasterCatalog30Oct : Migration
{
    private const string VersionColumns =
        "\"Id\", \"PlanId\", \"VersionNumber\", \"Code\", \"Name\", \"Description\", \"Price\", \"Currency\", \"Interval\", " +
        "\"DurationMonths\", \"IsVisible\", \"IsRenewable\", \"TrialDays\", \"DisplayOrder\", \"IncludedCredits\", " +
        "\"IncludedSubtestsJson\", \"EntitlementsJson\", \"Status\", \"ArchivedAt\", \"CreatedByAdminId\", " +
        "\"CreatedByAdminName\", \"CreatedAt\", \"OriginalPriceGbp\", \"AccessDurationDays\", \"WritingAddonsEnabled\", " +
        "\"SpeakingAddonsEnabled\", \"SpeakingPracticeAccessEnabled\", \"TutorBookDiscountEnabled\", \"Profession\", " +
        "\"ProductCategory\", \"DashboardModulesJson\", \"BundledWritingAssessments\", \"BundledSpeakingSessions\", " +
        "\"BundledAiCredits\", \"BundledTutorBook\", \"BundledBasicEnglish\", \"IsDraft\", \"ExtensionAllowed\", " +
        "\"RecallUpdatesEnabled\", \"DeliveryMethod\", \"TelegramInviteUrl\", \"DeliveryInstructions\", \"ContentOverridesJson\", " +
        "\"WebsiteWritingAssessments\", \"WebsiteSpeakingCards\", \"WebsiteListeningExams\", \"WebsiteReadingExams\"";

    private const string VersionSelect =
        "'plan-version-' || md5(random()::text || clock_timestamp()::text || bp.\"Id\"), bp.\"Id\", v_latest + 1, bp.\"Code\", " +
        "bp.\"Name\", bp.\"Description\", bp.\"Price\", bp.\"Currency\", bp.\"Interval\", bp.\"DurationMonths\", bp.\"IsVisible\", " +
        "bp.\"IsRenewable\", bp.\"TrialDays\", bp.\"DisplayOrder\", bp.\"IncludedCredits\", bp.\"IncludedSubtestsJson\", " +
        "bp.\"EntitlementsJson\", bp.\"Status\", bp.\"ArchivedAt\", NULL, 'System: owner final master 30 Oct 2026', " +
        "v_now, bp.\"OriginalPriceGbp\", bp.\"AccessDurationDays\", bp.\"WritingAddonsEnabled\", bp.\"SpeakingAddonsEnabled\", " +
        "bp.\"SpeakingPracticeAccessEnabled\", bp.\"TutorBookDiscountEnabled\", bp.\"Profession\", bp.\"ProductCategory\", " +
        "bp.\"DashboardModulesJson\", bp.\"BundledWritingAssessments\", bp.\"BundledSpeakingSessions\", bp.\"BundledAiCredits\", " +
        "bp.\"BundledTutorBook\", bp.\"BundledBasicEnglish\", bp.\"IsDraft\", bp.\"ExtensionAllowed\", bp.\"RecallUpdatesEnabled\", " +
        "bp.\"DeliveryMethod\", bp.\"TelegramInviteUrl\", bp.\"DeliveryInstructions\", bp.\"ContentOverridesJson\", " +
        "bp.\"WebsiteWritingAssessments\", bp.\"WebsiteSpeakingCards\", bp.\"WebsiteListeningExams\", bp.\"WebsiteReadingExams\"";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // 1. Final prices: (code, new price, previous list prices the plan must still hold for the move to apply).
        migrationBuilder.Sql($$"""
DO $migration$
DECLARE
    v_row RECORD;
    v_plan RECORD;
    v_latest integer;
    v_version_id text;
    v_now timestamptz := now();
BEGIN
    FOR v_row IN
        SELECT * FROM (VALUES
            ('full-condensed-medicine', 105::numeric, ARRAY[100]::numeric[]),
            ('full-pharmacy',           105::numeric, ARRAY[100]::numeric[]),
            ('full-physiotherapy',      105::numeric, ARRAY[75, 80, 100]::numeric[]),
            ('full-allied-health',      105::numeric, ARRAY[75, 80]::numeric[]),
            ('full-nursing',             65::numeric, ARRAY[60]::numeric[]),
            ('full-nursing-premium',    105::numeric, ARRAY[85, 100]::numeric[])
        ) AS t(code, new_price, old_prices)
    LOOP
        v_version_id := NULL;
        SELECT * INTO v_plan FROM "BillingPlans" WHERE "Code" = v_row.code AND "Price" = ANY (v_row.old_prices);
        IF NOT FOUND THEN
            CONTINUE;
        END IF;

        UPDATE "BillingPlans" SET "Price" = v_row.new_price, "UpdatedAt" = v_now WHERE "Id" = v_plan."Id";

        SELECT COALESCE(MAX("VersionNumber"), 0) INTO v_latest FROM "BillingPlanVersions" WHERE "PlanId" = v_plan."Id";
        IF v_latest > 0 THEN
            INSERT INTO "BillingPlanVersions" ({{VersionColumns}})
            SELECT {{VersionSelect}}
            FROM "BillingPlans" bp
            WHERE bp."Id" = v_plan."Id"
            RETURNING "Id" INTO v_version_id;

            UPDATE "BillingPlans" SET "ActiveVersionId" = v_version_id, "LatestVersionId" = v_version_id WHERE "Id" = v_plan."Id";
        END IF;

        INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
        VALUES (
            'AUD-' || md5(random()::text || clock_timestamp()::text || v_plan."Id"),
            v_now, 'system', NULL, 'System', 'FinalMasterPrice30Oct', 'BillingPlan', v_plan."Id",
            json_build_object('code', v_plan."Code", 'priceBefore', v_plan."Price", 'priceAfter', v_row.new_price, 'newVersionId', v_version_id,
                              'rule', 'owner-2026-10-30-final-master')::text);
    END LOOP;
END
$migration$;
""");

        // 2. Retire from NEW sale (hide only; the rows, prices and every subscription stay).
        migrationBuilder.Sql("""
WITH hidden AS (
    UPDATE "BillingPlans" SET "IsVisible" = false, "UpdatedAt" = now()
    WHERE "Code" IN ('full-nursing-assessment', 'crash-course', 'crash-3letters', 'crash-5letters',
                     'ultimate-nursing', 'full-practice-nursing', 'full-tutorbook-nursing')
      AND "IsVisible" = true
    RETURNING "Id", "Code"
)
INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
SELECT 'AUD-' || md5(random()::text || clock_timestamp()::text || h."Id"),
       now(), 'system', NULL, 'System', 'FinalMasterRetireFromSale30Oct', 'BillingPlan', h."Id",
       json_build_object('code', h."Code", 'rule', 'owner-2026-10-30-final-master')::text
FROM hidden h;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Prices and visibility are not reversed by a rollback; change them in Admin > Billing > Pricing if ever needed.
    }
}
