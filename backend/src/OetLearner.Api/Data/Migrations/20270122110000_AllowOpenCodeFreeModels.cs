using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Owner directive (12 Oct 2026): the OpenCode Go free preview models are always available to admin
    /// Sami. The registry enforces the OpenCode row's allow-list on every request, so a row whose list
    /// was widened before the free models were added would refuse them. This appends the two free ids to
    /// a NON-EMPTY allow-list that lacks them (an empty list already means "no restriction"). Data only,
    /// idempotent, no schema change.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270122110000_AllowOpenCodeFreeModels")]
    public partial class AllowOpenCodeFreeModels : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var id in new[] { "longcat-2.5-preview-free", "step-5-preview-free" })
            {
                migrationBuilder.Sql(
                    "UPDATE \"AiProviders\" SET \"AllowedModelsCsv\" = \"AllowedModelsCsv\" || ',' || '" + id + "' " +
                    "WHERE \"Code\" = 'opencode' AND \"AllowedModelsCsv\" <> '' " +
                    "AND position('" + id + "' in \"AllowedModelsCsv\") = 0 " +
                    "AND length(\"AllowedModelsCsv\") + " + (id.Length + 1) + " <= 4096;");
            }
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The ids are plain allow-list entries; nothing to restore.
        }
    }
}
