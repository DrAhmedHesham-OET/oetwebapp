using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// The placement second rater became a Placement tunable (owner directive 2026-10-23: every backend tunable is
    /// edited on Admin &gt; Settings &gt; All backend tunables). A value an admin had already stored in the legacy
    /// <c>RuntimeSettings</c> columns is copied to <c>AdminTunables</c> before those columns stop being read, so the
    /// conversion never silently drops a production value. No schema change and no model change.
    ///
    /// <para>Id <c>20270223090000</c> sorts after <c>20270222090000_AddAdminTunables</c>.</para>
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270223090000_CarrySecondRaterToTunables")]
    public partial class CarrySecondRaterToTunables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO "AdminTunables" ("Key", "ValueJson", "UpdatedBy", "UpdatedAt")
                SELECT 'placement.second_rater_enabled',
                       CASE WHEN "PlacementSecondRaterEnabled" THEN 'true' ELSE 'false' END,
                       'migration:20270223090000', now()
                FROM "RuntimeSettings"
                WHERE "PlacementSecondRaterEnabled" IS NOT NULL
                ORDER BY "Id"
                LIMIT 1
                ON CONFLICT ("Key") DO NOTHING;
                """);

            migrationBuilder.Sql(
                """
                INSERT INTO "AdminTunables" ("Key", "ValueJson", "UpdatedBy", "UpdatedAt")
                SELECT 'placement.second_rater_model', btrim("PlacementSecondRaterModel"),
                       'migration:20270223090000', now()
                FROM "RuntimeSettings"
                WHERE "PlacementSecondRaterModel" IS NOT NULL AND btrim("PlacementSecondRaterModel") <> ''
                ORDER BY "Id"
                LIMIT 1
                ON CONFLICT ("Key") DO NOTHING;
                """);

            migrationBuilder.Sql(
                """
                INSERT INTO "AdminTunables" ("Key", "ValueJson", "UpdatedBy", "UpdatedAt")
                SELECT 'placement.second_rater_effort', lower(btrim("PlacementSecondRaterEffort")),
                       'migration:20270223090000', now()
                FROM "RuntimeSettings"
                WHERE lower(btrim(coalesce("PlacementSecondRaterEffort", ''))) IN ('low', 'high', 'max')
                ORDER BY "Id"
                LIMIT 1
                ON CONFLICT ("Key") DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The AdminTunables rows are ordinary admin settings after this migration; deleting them on a rollback
            // would remove a legitimate admin decision. The legacy RuntimeSettings columns are untouched, so a
            // rollback keeps serving the value they hold.
        }
    }
}
