using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Physiotherapy as an independent video library (owner brief 9 Dec 2026). Additive: one new table of "item also in library"
/// rows (<c>LibraryMemberships</c>). Then, in the SAME deploy that moves the physiotherapy plans onto the FULL_PHYSIOTHERAPY
/// scope, the approved first copy is written so a physiotherapy learner never sees an empty Writing library: the published
/// "Writing / Medicine" collections EXCEPT the 10-video "Batch 1 / Sessions" collection (vcat_f53ed89f962541e4879c360752cee430),
/// and the published Medicine videos in them. Idempotent (ON CONFLICT DO NOTHING); video ids and the Medicine library are untouched.
/// The physiotherapy extras (3 videos, 8 PDFs) are NOT touched here: they were Draft on purpose and are published afterwards, through
/// the normal publish gates, by the manual "physio-publish-extras" production step. The video rows mirror the admin copy tool exactly
/// (published, FULL_MEDICINE, and never a video that also sits in the excluded Batch 1 collection), so a later "copy" adds nothing new.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270331090000_PhysiotherapyVideoLibrary")]
public partial class PhysiotherapyVideoLibrary : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "LibraryMemberships",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                LibraryScope = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ItemKind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                ItemId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                AddedByAdminId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LibraryMemberships", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_LibraryMemberships_LibraryScope_ItemKind_ItemId",
            table: "LibraryMemberships",
            columns: new[] { "LibraryScope", "ItemKind", "ItemId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_LibraryMemberships_LibraryScope_ItemKind",
            table: "LibraryMemberships",
            columns: new[] { "LibraryScope", "ItemKind" });

        // First copy: the published Medicine Writing collections, minus Batch 1 / Sessions (Status 4 = Published).
        migrationBuilder.Sql(@"
INSERT INTO ""LibraryMemberships"" (""Id"", ""LibraryScope"", ""ItemKind"", ""ItemId"", ""Source"", ""AddedByAdminId"", ""AddedAt"")
SELECT 'lm_' || md5('FULL_PHYSIOTHERAPY|collection|' || c.""Id""), 'FULL_PHYSIOTHERAPY', 'collection', c.""Id"", 'copy', NULL, now()
FROM ""VideoCategories"" c
WHERE c.""Status"" = 4
  AND c.""Title"" ILIKE 'Writing / Medicine%'
  AND c.""Id"" <> 'vcat_f53ed89f962541e4879c360752cee430'
ON CONFLICT DO NOTHING;");

        migrationBuilder.Sql(@"
INSERT INTO ""LibraryMemberships"" (""Id"", ""LibraryScope"", ""ItemKind"", ""ItemId"", ""Source"", ""AddedByAdminId"", ""AddedAt"")
SELECT DISTINCT 'lm_' || md5('FULL_PHYSIOTHERAPY|video|' || i.""VideoId""), 'FULL_PHYSIOTHERAPY', 'video', i.""VideoId"", 'copy', NULL, now()
FROM ""VideoCategoryItems"" i
JOIN ""LibraryMemberships"" m
  ON m.""LibraryScope"" = 'FULL_PHYSIOTHERAPY' AND m.""ItemKind"" = 'collection' AND m.""ItemId"" = i.""CategoryId""
JOIN ""LibraryVideos"" v ON v.""Id"" = i.""VideoId""
WHERE v.""Status"" = 4
  AND UPPER(v.""VisibilityScope"") = 'FULL_MEDICINE'
  AND NOT EXISTS (
    SELECT 1 FROM ""VideoCategoryItems"" x
    WHERE x.""VideoId"" = i.""VideoId"" AND x.""CategoryId"" = 'vcat_f53ed89f962541e4879c360752cee430')
ON CONFLICT DO NOTHING;");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "LibraryMemberships");
    }
}
