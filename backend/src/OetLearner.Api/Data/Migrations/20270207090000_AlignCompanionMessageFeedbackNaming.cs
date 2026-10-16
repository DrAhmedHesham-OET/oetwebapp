using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Aligns the production table name with the EF model. Live production has
    /// the legacy singular "CompanionMessageFeedback" table while the current
    /// model uses "CompanionMessageFeedbacks". Reconciliation is idempotent.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270207090000_AlignCompanionMessageFeedbackNaming")]
    public partial class AlignCompanionMessageFeedbackNaming : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "DO $$ " +
                "BEGIN " +
                "  IF to_regclass('public.\"CompanionMessageFeedback\"') IS NOT NULL " +
                "     AND to_regclass('public.\"CompanionMessageFeedbacks\"') IS NULL " +
                "  THEN " +
                "    ALTER TABLE \"CompanionMessageFeedback\" RENAME TO \"CompanionMessageFeedbacks\"; " +
                "  END IF; " +
                "END $$;");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // No-op: the rename is a repair and must not be undone.
        }
    }
}