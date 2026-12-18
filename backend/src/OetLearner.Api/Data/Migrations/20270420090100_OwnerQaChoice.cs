using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OetLearner.Api.Data.Migrations;

[DbContext(typeof(LearnerDbContext))]
[Migration("20270420090100_OwnerQaChoice")]
public sealed class OwnerQaChoice : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE owner_qa_choice (
            singleton boolean PRIMARY KEY CHECK (singleton), model text NOT NULL,
            effort text NOT NULL, channel text NOT NULL, actor text, updated timestamptz DEFAULT now()
        );
        ALTER TABLE owner_qa ADD COLUMN channel text NOT NULL DEFAULT 'auto';
        """);
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("ALTER TABLE owner_qa DROP COLUMN channel; DROP TABLE owner_qa_choice");
}
