using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Owner directive (12 Oct 2026): admin Sami uses the OpenCode Go subscription with all of its
    /// chat-completions models. The provider registry enforces the row's allow-list at request time, so
    /// a row still holding the original three-model default would refuse every new model. This widens
    /// the OpenCode row's <c>AllowedModelsCsv</c> to the full Go list ONLY when the current value is a
    /// non-empty subset of that list (an untouched default); an empty list already means "no
    /// restriction" and a list an admin deliberately set to other values is left alone. Data only,
    /// idempotent, no schema change.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270122100000_WidenOpenCodeAllowedModels")]
    public partial class WidenOpenCodeAllowedModels : Migration
    {
        private const string GoModelsCsv =
            "deepseek-v4.1-flash,deepseek-v4-pro,deepseek-v4-flash,deepseek-v4-flash-vision-exp," +
            "glm-5.3-flash,glm-5.3,glm-5.2,kimi-k3,kimi-k2.7-code,kimi-k2.6,longcat-2.0," +
            "mimo-v2.6-flash,mimo-v2.6-pro,mimo-v2.5,mimo-v2.5-pro,hy4-preview,hy3,space-bunny";

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "UPDATE \"AiProviders\" SET \"AllowedModelsCsv\" = '" + GoModelsCsv + "' " +
                "WHERE \"Code\" = 'opencode' " +
                "AND \"AllowedModelsCsv\" <> '' AND \"AllowedModelsCsv\" <> '" + GoModelsCsv + "' " +
                "AND string_to_array(replace(\"AllowedModelsCsv\", ' ', ''), ',') <@ string_to_array('" + GoModelsCsv + "', ',');");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The previous default list is a subset of the new one; nothing to restore.
        }
    }
}
