using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Completion plan P04 (12 Oct 2026), F-004: the effective-dated exam-version
    /// substrate. <c>ExamVersions</c> rows are entered only from approved evidence
    /// (source URL + verifier required on the admin write path); the resolver
    /// resolves a date against the effective window or returns unknown — it never
    /// guesses official effective dates. Seeded empty on purpose: there is no
    /// verified OET version boundary on file to seed.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270124110000_AddExamVersions")]
    public partial class AddExamVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExamVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ExamFamilyCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ExamTypeCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    VersionCode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                    SourceUrl = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    VerifiedByUserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    VerifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ApprovedByUserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Notes = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExamVersions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExamVersions_ExamTypeCode_VersionCode",
                table: "ExamVersions",
                columns: new[] { "ExamTypeCode", "VersionCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExamVersions_ExamTypeCode_EffectiveFrom",
                table: "ExamVersions",
                columns: new[] { "ExamTypeCode", "EffectiveFrom" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExamVersions");
        }
    }
}
