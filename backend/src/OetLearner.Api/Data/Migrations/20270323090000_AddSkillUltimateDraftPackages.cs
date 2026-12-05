using System.Text.Json;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Writing Ultimate (GBP 60) and Speaking Ultimate (GBP 65) standalone skill tiers (owner brief 5 Dec 2026, section 02;
/// docs/SKILL-ULTIMATE-PACKAGES-2026-12-05.md). Data only, hand-authored, idempotent, Npgsql only.
///
/// Both rows are created as <b>Draft</b> (<c>BillingAddOnStatus.Draft = 0</c>): the storefront, the AI-packages endpoint and the
/// cart only read Active add-ons, so nothing is sold or shown until an admin publishes them from Admin &gt; Billing after the
/// brief's purchase / access / expiry / refund / cross-device checks and the owner's confirmation of the real voice cost.
/// The entitlement is the active subscription item code (<c>Services/Billing/SkillUltimatePackages.cs</c>), one skill each, with no
/// assessment-credit deduction; the grant JSON therefore carries no credits and no listening / reading allowance, and neither
/// card includes a private tutor session, a personal Writing correction or the other skill.
/// An existing row with the same code is left exactly as it is (an admin edit is never overwritten).
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270323090000_AddSkillUltimateDraftPackages")]
public partial class AddSkillUltimateDraftPackages : Migration
{
    private const string AuditAction = "SkillUltimatePackages";
    private const string Rule = "owner-2026-12-05-skill-ultimate-packages-held-as-draft";

    private const string WritingDescription =
        "Submit unlimited OET Writing letters for automated assessment using Dr Ahmed Hesham's Exclusive OET Rulebook. Get detailed feedback aligned with the OET Writing criteria on each completed submission.";
    private const string SpeakingDescription =
        "Practise unlimited live, two-way OET Speaking role-plays with a responsive virtual patient. Receive a transcript and detailed automated OET Speaking feedback after each completed role-play.";

    private static readonly string[] WritingFeatures =
    [
        "Unlimited Writing Letter Assessments",
        "Based on Dr Ahmed Hesham's Exclusive OET Rulebook",
        "Detailed, Criteria-Aligned Writing Feedback",
        "6 Months Access",
    ];

    private static readonly string[] SpeakingFeatures =
    [
        "Unlimited Live Speaking Cards",
        "Live Virtual Patient and Two-Way Role-Plays",
        "Transcript and Detailed OET Speaking Feedback",
        "6 Months Access",
    ];

    private static string Sql(string value) => value.Replace("'", "''", StringComparison.Ordinal);

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (!ActiveProvider.Contains("Npgsql", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // Shown straight after the matching Pro card (Writing Pro 190, Speaking Pro 220 in the seeded catalogue).
        Insert(migrationBuilder, "pkg_writing_pro", 5, 190, "pkg_writing_ultimate", "Writing Ultimate", WritingDescription, 60, "writing", WritingFeatures);
        Insert(migrationBuilder, "pkg_speaking_pro", 2, 222, "pkg_speaking_ultimate", "Speaking Ultimate", SpeakingDescription, 65, "speaking", SpeakingFeatures);
    }

    private static void Insert(
        MigrationBuilder migrationBuilder,
        string proCode,
        int afterPro,
        int fallbackOrder,
        string code,
        string name,
        string description,
        int price,
        string group,
        string[] features)
    {
        var id = $"addon_{code}";
        var versionId = $"addonv_{code}_v1";
        var featuresJson = Sql(JsonSerializer.Serialize(features));
        // No credits, no listening / reading allowance (a missing key reads as zero, never as unlimited).
        var grant = $$"""{"package_type":"{{group}}"}""";

        migrationBuilder.Sql($$"""
DO $migration$
DECLARE
    v_now timestamptz := now();
    v_order integer;
BEGIN
    IF EXISTS (SELECT 1 FROM "BillingAddOns" WHERE "Code" = '{{code}}') THEN
        RETURN;
    END IF;

    SELECT COALESCE(MAX("DisplayOrder") + {{afterPro}}, {{fallbackOrder}}) INTO v_order FROM "BillingAddOns" WHERE "Code" = '{{proCode}}';

    INSERT INTO "BillingAddOns" (
        "Id", "Code", "Name", "Description", "Price", "Currency", "Interval",
        "Status", "IsRecurring", "DurationDays", "GrantCredits", "GrantEntitlementsJson",
        "CompatiblePlanCodesJson", "ActiveVersionId", "LatestVersionId", "AppliesToAllPlans",
        "IsStackable", "QuantityStep", "MaxQuantity", "DisplayOrder", "CreatedAt", "UpdatedAt",
        "OriginalPriceGbp", "AddonKind", "RequiresEligibleParent", "EligibilityFlag",
        "LettersGranted", "SessionsGranted", "ExtensionDays", "AiPackageGroup", "AiFeaturesJson"
    )
    VALUES (
        '{{id}}', '{{code}}', '{{Sql(name)}}', '{{Sql(description)}}', {{price}}, 'GBP', 'one_time',
        0, false, 180, 0, '{{grant}}',
        '[]', '{{versionId}}', '{{versionId}}', true,
        true, 1, NULL, v_order, v_now, v_now,
        NULL, 'ai_package', false, '',
        0, 0, 0, '{{group}}', '{{featuresJson}}'
    );

    INSERT INTO "BillingAddOnVersions" (
        "Id", "AddOnId", "VersionNumber", "Code", "Name", "Description", "Price",
        "Currency", "Interval", "Status", "IsRecurring", "DurationDays", "GrantCredits",
        "GrantEntitlementsJson", "CompatiblePlanCodesJson", "AppliesToAllPlans", "IsStackable",
        "QuantityStep", "MaxQuantity", "DisplayOrder", "CreatedByAdminId", "CreatedByAdminName",
        "CreatedAt", "OriginalPriceGbp", "AddonKind", "RequiresEligibleParent", "EligibilityFlag",
        "LettersGranted", "SessionsGranted", "ExtensionDays", "AiPackageGroup", "AiFeaturesJson"
    )
    SELECT
        '{{versionId}}', '{{id}}', 1, '{{code}}', '{{Sql(name)}}', '{{Sql(description)}}', {{price}},
        'GBP', 'one_time', 0, false, 180, 0,
        '{{grant}}', '[]', true, true,
        1, NULL, v_order, 'system:skill-ultimate', 'System: skill Ultimate tiers, held as Draft (5 Dec 2026)',
        v_now, NULL, 'ai_package', false, '',
        0, 0, 0, '{{group}}', '{{featuresJson}}'
    WHERE NOT EXISTS (SELECT 1 FROM "BillingAddOnVersions" WHERE "Id" = '{{versionId}}');

    INSERT INTO "AuditEvents" ("Id", "OccurredAt", "ActorId", "ActorAuthAccountId", "ActorName", "Action", "ResourceType", "ResourceId", "Details")
    VALUES (
        'AUD-' || md5(random()::text || clock_timestamp()::text || '{{id}}'),
        v_now, 'system', NULL, 'System', '{{AuditAction}}', 'BillingAddOn', '{{id}}',
        json_build_object('code', '{{code}}', 'created', true, 'status', 'Draft', 'price', {{price}}, 'currency', 'GBP',
                          'durationDays', 180, 'rule', '{{Rule}}')::text);
END
$migration$;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Data-only and forward-only: a published tier may already have buyers, so it is never deleted here.
    }
}
