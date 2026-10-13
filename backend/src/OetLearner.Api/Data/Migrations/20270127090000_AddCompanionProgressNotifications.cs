using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Completion plan P09 (13 Oct 2026): consented companion progress
    /// notifications. <c>CompanionPreferences.ProgressNotificationsEnabled</c> is
    /// the learner's opt-in for the weekly progress summary, relevance-matched
    /// practice alerts and positive-moment prompts. Default false (consent
    /// required); delivery additionally honours the platform's per-account quiet
    /// hours and channel toggles at send time, and these events are in-app only.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270127090000_AddCompanionProgressNotifications")]
    public partial class AddCompanionProgressNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ProgressNotificationsEnabled",
                table: "CompanionPreferences",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ProgressNotificationsEnabled",
                table: "CompanionPreferences");
        }
    }
}
