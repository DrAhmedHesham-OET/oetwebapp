using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Completes the admin-configurable Claude Max retry and Reading reasoning batch (hand-authored, owner rule 2026-10-23:
    /// every backend tunable is editable in the admin panel). Purely additive: four nullable columns on
    /// <c>RuntimeSettings</c>; null keeps the built-in defaults (32,000 output tokens, "writing,speaking" never retried,
    /// 400 questions and 40 minutes per Reading pass).
    ///
    /// <para>
    /// Id <c>20270220090000</c> sorts after <c>20270219090000_AddClaudeMaxFallbackAndReadingReasoningSettings</c>.
    /// </para>
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270220090000_AddClaudeMaxFallbackLimitsAndExclusions")]
    public partial class AddClaudeMaxFallbackLimitsAndExclusions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(name: "AiProviderClaudeMaxFallbackMaxTokens", table: "RuntimeSettings", type: "integer", nullable: true);
            migrationBuilder.AddColumn<string>(name: "AiProviderClaudeMaxFallbackExcludedFeaturesCsv", table: "RuntimeSettings", type: "character varying(512)", maxLength: 512, nullable: true);
            migrationBuilder.AddColumn<int>(name: "ReadingReasoningMaxQuestionsPerPass", table: "RuntimeSettings", type: "integer", nullable: true);
            migrationBuilder.AddColumn<int>(name: "ReadingReasoningBudgetMinutes", table: "RuntimeSettings", type: "integer", nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "AiProviderClaudeMaxFallbackMaxTokens", table: "RuntimeSettings");
            migrationBuilder.DropColumn(name: "AiProviderClaudeMaxFallbackExcludedFeaturesCsv", table: "RuntimeSettings");
            migrationBuilder.DropColumn(name: "ReadingReasoningMaxQuestionsPerPass", table: "RuntimeSettings");
            migrationBuilder.DropColumn(name: "ReadingReasoningBudgetMinutes", table: "RuntimeSettings");
        }
    }
}
