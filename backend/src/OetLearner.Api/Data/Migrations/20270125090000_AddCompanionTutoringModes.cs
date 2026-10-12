using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Completion plan P06 (13 Oct 2026): bounded tutoring modes. Two nullable-behaviour
    /// boolean preferences on <c>CompanionPreferences</c> —
    /// <c>ExaminerMode</c> (F-051: teach the criteria the assessment scores, never
    /// award marks or impersonate an examiner) and <c>MethodologyEmphasis</c>
    /// (F-053: prefer the approved Dr Hesham methodology sources and say so; the
    /// content boundary still excludes protected workshops regardless). Additive
    /// only; every existing row keeps both off, which is today's behaviour.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270125090000_AddCompanionTutoringModes")]
    public partial class AddCompanionTutoringModes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ExaminerMode",
                table: "CompanionPreferences",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "MethodologyEmphasis",
                table: "CompanionPreferences",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MethodologyEmphasis",
                table: "CompanionPreferences");

            migrationBuilder.DropColumn(
                name: "ExaminerMode",
                table: "CompanionPreferences");
        }
    }
}
