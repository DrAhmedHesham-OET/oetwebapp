using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// Package Copy Overhaul, fourth pass (12 Oct 2026): the wording of stored credit-history labels.
/// New ledger rows already use the new text (see the service changes in the same commit); this
/// rewrites the stored ones so a learner's history and the "source package" grant lines read the same.
///
/// <para>
/// Only <c>Description</c> text on <c>AiPackageCreditTransactions</c> and <c>AiCreditLedger</c> changes, by
/// fixed-phrase replacement. No delta, balance, reason, reference, expiry or package id is touched. The
/// subtest name that the activity history infers from the text is preserved in every phrase. All new
/// phrases are no longer than the old ones, so no column limit is at risk. Idempotent.
/// </para>
/// ⚠ Postgres-only SQL.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270129090000_CreditHistoryLabelsWording")]
public partial class CreditHistoryLabelsWording : Migration
{
    // Order matters: " bundled AI grading credits" must run before the generic " AI grading credits".
    private static readonly (string Old, string New)[] Replacements =
    {
        (" gifted Shared AI practice credits", " gifted Shared practice credits"),
        (" AI grading credits deducted (", " assessment credits deducted ("),
        (" Shared AI credit", " Shared credit"),
        ("Admin AI package credit adjustment", "Admin package credit adjustment"),
        ("AI package expired because candidate passed OET.", "Package expired because candidate passed OET."),
        ("AI package credits expired.", "Package credits expired."),
        (" bundled AI grading credits", " bundled practice credits"),
        (" AI grading credits", " assessment credits"),
        (" gifted AI credits", " gifted practice credits"),
        ("Refund reversal for AI package credits", "Refund reversal for package credits"),
    };

    private static readonly (string Table, string Column)[] Targets =
    {
        ("AiPackageCreditTransactions", "Description"),
        ("AiCreditLedger", "Description"),
    };

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var (table, column) in Targets)
        {
            var expression = $"\"{column}\"";
            foreach (var (oldText, newText) in Replacements)
            {
                expression = $"replace({expression}, '{Sql(oldText)}', '{Sql(newText)}')";
            }

            migrationBuilder.Sql($"""
UPDATE "{table}"
SET "{column}" = {expression}
WHERE "{column}" IS NOT NULL
  AND "{column}" <> {expression};
""");
        }
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Label migrations are deliberately not reversed: the previous wording is no longer canonical.
    }

    private static string Sql(string value) => value.Replace("'", "''", StringComparison.Ordinal);
}
