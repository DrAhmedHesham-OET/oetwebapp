using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Profession-level video access (15 Dec 2026 closeout, section 04). The eight Modified Allied Health professions become
/// independent video libraries exactly like Physiotherapy (<c>20270331090000_PhysiotherapyVideoLibrary</c>): their plans now resolve
/// to FULL_DENTISTRY, FULL_DIETETICS, FULL_OCCUPATIONAL_THERAPY, FULL_OPTOMETRY, FULL_PODIATRY, FULL_RADIOGRAPHY,
/// FULL_SPEECH_PATHOLOGY and FULL_VETERINARY instead of silently falling back to FULL_MEDICINE.
///
/// Data only, no schema change and no model-snapshot change. In the SAME deploy as that switch, so no learner of these professions
/// ever sees an empty Writing or Speaking library, the approved first share is written: every published Medicine
/// (FULL_MEDICINE) Listening, Reading, Writing and Speaking video, and the published collections that hold one and name Medicine,
/// become members of each of the eight libraries. Video ids and the Medicine library are untouched, nothing is uploaded twice, and
/// the admin copy tool (Admin > Content > Videos > Independent video libraries) adds anything published later.
/// Idempotent (ON CONFLICT DO NOTHING on the unique (LibraryScope, ItemKind, ItemId) index). Status 4 = Published.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270405090000_AlliedHealthVideoLibraries")]
public partial class AlliedHealthVideoLibraries : Migration
{
    private const string Scopes = @"(VALUES
  ('FULL_DENTISTRY'), ('FULL_DIETETICS'), ('FULL_OCCUPATIONAL_THERAPY'), ('FULL_OPTOMETRY'),
  ('FULL_PODIATRY'), ('FULL_RADIOGRAPHY'), ('FULL_SPEECH_PATHOLOGY'), ('FULL_VETERINARY')) AS s(scope)";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
INSERT INTO ""LibraryMemberships"" (""Id"", ""LibraryScope"", ""ItemKind"", ""ItemId"", ""Source"", ""AddedByAdminId"", ""AddedAt"")
SELECT 'lm_' || md5(s.scope || '|video|' || v.""Id""), s.scope, 'video', v.""Id"", 'copy', NULL, now()
FROM ""LibraryVideos"" v
CROSS JOIN " + Scopes + @"
WHERE v.""Status"" = 4
  AND UPPER(COALESCE(v.""VisibilityScope"", '')) = 'FULL_MEDICINE'
  AND LOWER(COALESCE(v.""SubtestCode"", '')) IN ('listening', 'reading', 'writing', 'speaking')
ON CONFLICT DO NOTHING;");

        migrationBuilder.Sql(@"
INSERT INTO ""LibraryMemberships"" (""Id"", ""LibraryScope"", ""ItemKind"", ""ItemId"", ""Source"", ""AddedByAdminId"", ""AddedAt"")
SELECT 'lm_' || md5(s.scope || '|collection|' || c.""Id""), s.scope, 'collection', c.""Id"", 'copy', NULL, now()
FROM ""VideoCategories"" c
CROSS JOIN " + Scopes + @"
WHERE c.""Status"" = 4
  AND c.""Title"" ILIKE '%Medicine%'
  AND EXISTS (
    SELECT 1
    FROM ""VideoCategoryItems"" i
    JOIN ""LibraryVideos"" v ON v.""Id"" = i.""VideoId""
    WHERE i.""CategoryId"" = c.""Id""
      AND v.""Status"" = 4
      AND UPPER(COALESCE(v.""VisibilityScope"", '')) = 'FULL_MEDICINE'
      AND LOWER(COALESCE(v.""SubtestCode"", '')) IN ('listening', 'reading', 'writing', 'speaking'))
ON CONFLICT DO NOTHING;");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Only the rows this migration wrote (source 'copy', no admin) in the eight allied libraries; later admin work stays.
        migrationBuilder.Sql(@"
DELETE FROM ""LibraryMemberships""
WHERE ""LibraryScope"" IN ('FULL_DENTISTRY', 'FULL_DIETETICS', 'FULL_OCCUPATIONAL_THERAPY', 'FULL_OPTOMETRY',
  'FULL_PODIATRY', 'FULL_RADIOGRAPHY', 'FULL_SPEECH_PATHOLOGY', 'FULL_VETERINARY')
  AND ""Source"" = 'copy' AND ""AddedByAdminId"" IS NULL;");
    }
}
