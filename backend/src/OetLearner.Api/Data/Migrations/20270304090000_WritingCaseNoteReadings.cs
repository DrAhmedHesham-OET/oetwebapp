using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Owner decision (5 Nov 2026): the stored OCR reading of a Writing case-note PDF that has image-only pages, so the answer guard
/// can classify a scan without any OCR call on the candidate path. One row per media asset, found again by file hash.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270304090000_WritingCaseNoteReadings")]
public partial class WritingCaseNoteReadings : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WritingCaseNoteReadings",
            columns: table => new
            {
                MediaAssetId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                PageCount = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                PagesJson = table.Column<string>(type: "text", nullable: true),
                Model = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                LastError = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WritingCaseNoteReadings", x => x.MediaAssetId);
            });

        migrationBuilder.CreateIndex(
            name: "IX_WritingCaseNoteReadings_Sha256",
            table: "WritingCaseNoteReadings",
            column: "Sha256");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "WritingCaseNoteReadings");
    }
}
