using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Makes the Claude Max retry for a failed paid Anthropic API call and the Reading reasoning batch admin runtime
    /// settings (hand-authored). Purely additive: nine nullable columns on <c>RuntimeSettings</c>; null keeps the built-in
    /// defaults (Sonnet 5.5 at extra-high thinking on the two Max accounts), so nothing changes until an admin sets a value.
    ///
    /// <para>
    /// Id <c>20270219090000</c> sorts after <c>20270218090000_AddReadingQuestionReasoning</c>.
    /// </para>
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270219090000_AddClaudeMaxFallbackAndReadingReasoningSettings")]
    public partial class AddClaudeMaxFallbackAndReadingReasoningSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(name: "AiProviderClaudeMaxFallbackEnabled", table: "RuntimeSettings", type: "boolean", nullable: true);
            migrationBuilder.AddColumn<string>(name: "AiProviderClaudeMaxFallbackModel", table: "RuntimeSettings", type: "character varying(128)", maxLength: 128, nullable: true);
            migrationBuilder.AddColumn<string>(name: "AiProviderClaudeMaxFallbackEffort", table: "RuntimeSettings", type: "character varying(16)", maxLength: 16, nullable: true);
            migrationBuilder.AddColumn<string>(name: "AiProviderClaudeMaxFallbackAccountsCsv", table: "RuntimeSettings", type: "character varying(256)", maxLength: 256, nullable: true);
            migrationBuilder.AddColumn<bool>(name: "ReadingReasoningEnabled", table: "RuntimeSettings", type: "boolean", nullable: true);
            migrationBuilder.AddColumn<string>(name: "ReadingReasoningProvidersCsv", table: "RuntimeSettings", type: "character varying(256)", maxLength: 256, nullable: true);
            migrationBuilder.AddColumn<string>(name: "ReadingReasoningModel", table: "RuntimeSettings", type: "character varying(128)", maxLength: 128, nullable: true);
            migrationBuilder.AddColumn<string>(name: "ReadingReasoningEffort", table: "RuntimeSettings", type: "character varying(16)", maxLength: 16, nullable: true);
            migrationBuilder.AddColumn<int>(name: "ReadingReasoningMaxParallel", table: "RuntimeSettings", type: "integer", nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "AiProviderClaudeMaxFallbackEnabled", table: "RuntimeSettings");
            migrationBuilder.DropColumn(name: "AiProviderClaudeMaxFallbackModel", table: "RuntimeSettings");
            migrationBuilder.DropColumn(name: "AiProviderClaudeMaxFallbackEffort", table: "RuntimeSettings");
            migrationBuilder.DropColumn(name: "AiProviderClaudeMaxFallbackAccountsCsv", table: "RuntimeSettings");
            migrationBuilder.DropColumn(name: "ReadingReasoningEnabled", table: "RuntimeSettings");
            migrationBuilder.DropColumn(name: "ReadingReasoningProvidersCsv", table: "RuntimeSettings");
            migrationBuilder.DropColumn(name: "ReadingReasoningModel", table: "RuntimeSettings");
            migrationBuilder.DropColumn(name: "ReadingReasoningEffort", table: "RuntimeSettings");
            migrationBuilder.DropColumn(name: "ReadingReasoningMaxParallel", table: "RuntimeSettings");
        }
    }
}
