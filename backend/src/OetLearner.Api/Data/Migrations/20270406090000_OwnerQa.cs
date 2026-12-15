using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OetLearner.Api.Data.Migrations;

// SQL-only queue. Keep the immutable source and the outcome of each rerun separately.
[DbContext(typeof(LearnerDbContext))]
[Migration("20270406090000_OwnerQa")]
public sealed class OwnerQa : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE owner_qa (
            id uuid PRIMARY KEY, source text UNIQUE, change_sha text, parent uuid REFERENCES owner_qa,
            title text NOT NULL, instructions text NOT NULL, area text NOT NULL, author text NOT NULL,
            created timestamptz NOT NULL DEFAULT now(), state text NOT NULL DEFAULT 'pending',
            decided timestamptz, actor text, started timestamptz, ended timestamptz, release text,
            lease uuid, expires timestamptz, ready timestamptz NOT NULL DEFAULT now(),
            attempts int NOT NULL DEFAULT 0, progress text NOT NULL DEFAULT '', model text, effort text,
            checks jsonb NOT NULL DEFAULT '[]', fix text, session_id text, origin_fix uuid,
            CONSTRAINT owner_qa_state CHECK (state IN ('pending','queued','running','passed','failed','blocked','cancelled'))
        );
        CREATE INDEX owner_qa_queue ON owner_qa(state,created);
        CREATE UNIQUE INDEX owner_qa_single_runner ON owner_qa(state) WHERE state='running';
        CREATE TABLE owner_qa_images (
            id uuid PRIMARY KEY, request_id uuid NOT NULL REFERENCES owner_qa ON DELETE CASCADE,
            created timestamptz NOT NULL DEFAULT now(), jpeg bytea NOT NULL
        );
        CREATE INDEX owner_qa_images_by_request ON owner_qa_images(request_id);
        CREATE TABLE owner_qa_releases (sha text PRIMARY KEY, ancestors text[] NOT NULL, recorded timestamptz NOT NULL DEFAULT now());
        CREATE TABLE owner_qa_health (singleton boolean PRIMARY KEY CHECK (singleton), seen timestamptz NOT NULL, detail text NOT NULL);
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TABLE owner_qa_images, owner_qa, owner_qa_releases, owner_qa_health");
}
