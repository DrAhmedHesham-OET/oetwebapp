using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Free Sami Trial ledger (owner order D-016, hand-authored): one row per learner who used the introductory,
    /// lifetime, text-only allowance of 10 learner messages. Purely additive: one brand-new table, no backfill and
    /// no change to any existing object. Not a token quota; it never touches <c>AiQuotaCounters</c>.
    ///
    /// <para>
    /// Id <c>20270210090000</c> sorts after the current maximum in this folder
    /// (<c>20270209090000_WritingNeutralAssessmentWording</c>).
    /// </para>
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270210090000_AddCompanionFreeTrial")]
    public partial class AddCompanionFreeTrial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CompanionFreeTrials",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    MessagesUsed = table.Column<int>(type: "integer", nullable: false),
                    MessageLimit = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FirstMessageAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ExhaustedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ConvertedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ConvertedPlanCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ConvertedPlanName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanionFreeTrials", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CompanionFreeTrials_UserId",
                table: "CompanionFreeTrials",
                column: "UserId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "CompanionFreeTrials");
        }
    }
}
