using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// The canonical Sami brand profile (owner order D-016, hand-authored): one admin-edited row holding every
    /// approved fact about OET with Dr Ahmed Hesham, read by Candidate Sami through the <c>companion_brand_profile</c>
    /// tool. Purely additive: one brand-new table; with no row the built-in, repo-verified default is used.
    ///
    /// <para>
    /// Id <c>20270211090000</c> sorts after <c>20270210090000_AddCompanionFreeTrial</c>.
    /// </para>
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270211090000_AddCompanionBrandProfile")]
    public partial class AddCompanionBrandProfile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CompanionBrandProfiles",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ProfileJson = table.Column<string>(type: "text", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedByAdminId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanionBrandProfiles", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "CompanionBrandProfiles");
        }
    }
}
