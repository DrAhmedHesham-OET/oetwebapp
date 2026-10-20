using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Learner access-activation outbox (hand-authored): one row per "learner access became usable" event, written in the
    /// same transaction as the entitlement change and delivered after commit by <c>LearnerAccessActivationWorker</c>.
    /// Purely additive: one brand-new table, no backfill (a row only exists for a state change that happens after this
    /// release, so no existing learner is e-mailed retroactively) and no change to any existing object.
    ///
    /// <para>
    /// Id <c>20270215090000</c> sorts after <c>20270214090000_UltimateBasicEnglishGift</c>. The release script is
    /// generated idempotently, so ordering against sibling 20270215* migrations is harmless.
    /// </para>
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270215090000_AddLearnerAccessActivations")]
    public partial class AddLearnerAccessActivations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LearnerAccessActivations",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    EntityId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ActivationVersion = table.Column<int>(type: "integer", nullable: false),
                    DedupeKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    BatchId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Label = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Trigger = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    StatusReason = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    EffectiveAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ClaimedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    ProductCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ProductName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ProductCategory = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    ActionPath = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ActionLabel = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: true),
                    StartsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    NotificationEventId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    EmailEventId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    DeliveredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AcknowledgedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LearnerAccessActivations", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LearnerAccessActivations_DedupeKey",
                table: "LearnerAccessActivations",
                column: "DedupeKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LearnerAccessActivations_Status_EffectiveAt",
                table: "LearnerAccessActivations",
                columns: new[] { "Status", "EffectiveAt" });

            migrationBuilder.CreateIndex(
                name: "IX_LearnerAccessActivations_UserId_Status",
                table: "LearnerAccessActivations",
                columns: new[] { "UserId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "LearnerAccessActivations");
        }
    }
}
