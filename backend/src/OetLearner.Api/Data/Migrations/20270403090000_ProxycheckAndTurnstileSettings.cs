using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Hand-authored, purely additive (owner brief 10 Dec 2026, "600 Free Credits: Security integration"): encrypted ProxyCheck.io
    /// API key and the Cloudflare Turnstile site key + encrypted secret key on the runtime settings row. All nullable, no backfill.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270403090000_ProxycheckAndTurnstileSettings")]
    public partial class ProxycheckAndTurnstileSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "SecurityProxycheckApiKeyEncrypted", table: "RuntimeSettings",
                type: "text", nullable: true);
            migrationBuilder.AddColumn<string>(name: "SecurityTurnstileSiteKey", table: "RuntimeSettings",
                type: "character varying(128)", maxLength: 128, nullable: true);
            migrationBuilder.AddColumn<string>(name: "SecurityTurnstileSecretKeyEncrypted", table: "RuntimeSettings",
                type: "text", nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "SecurityTurnstileSecretKeyEncrypted", table: "RuntimeSettings");
            migrationBuilder.DropColumn(name: "SecurityTurnstileSiteKey", table: "RuntimeSettings");
            migrationBuilder.DropColumn(name: "SecurityProxycheckApiKeyEncrypted", table: "RuntimeSettings");
        }
    }
}
