using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Hand-authored, purely additive (owner hand-off 11 Dec 2026, section 07, Fawaterk API v3): OAuth client id, encrypted client
    /// secret and an optional v3 base URL (sandbox or live) on the runtime settings row. All nullable, no backfill.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270404090000_FawaterakV3Credentials")]
    public partial class FawaterakV3Credentials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "FawaterakV3ApiBaseUrl", table: "RuntimeSettings", type: "character varying(512)", maxLength: 512, nullable: true);
            migrationBuilder.AddColumn<string>(name: "FawaterakV3ClientId", table: "RuntimeSettings", type: "character varying(256)", maxLength: 256, nullable: true);
            migrationBuilder.AddColumn<string>(name: "FawaterakV3ClientSecretEncrypted", table: "RuntimeSettings", type: "text", nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "FawaterakV3ApiBaseUrl", table: "RuntimeSettings");
            migrationBuilder.DropColumn(name: "FawaterakV3ClientId", table: "RuntimeSettings");
            migrationBuilder.DropColumn(name: "FawaterakV3ClientSecretEncrypted", table: "RuntimeSettings");
        }
    }
}
