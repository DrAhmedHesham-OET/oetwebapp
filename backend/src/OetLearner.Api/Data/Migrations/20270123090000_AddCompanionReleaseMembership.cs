using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// F-027/F-130 correctness repair (completion plan P02, 12 Oct 2026): knowledge
    /// release membership becomes immutable. Adds the nullable
    /// <c>CompanionKnowledgeReleases.MemberSourceIdsJson</c> column holding the sorted
    /// member source ids as a JSON array, written once at publish.
    ///
    /// <para>
    /// Before this, publishing stamped every live chunk with the new release id,
    /// overwriting the previous release's stamps. Publish A, publish B over the same
    /// sources, roll back B: A's membership had been destroyed, so every shared source
    /// looked "newly introduced by B" and was demoted to PendingApproval — the rollback
    /// suppressed exactly the sources it was supposed to restore. Membership now lives
    /// on the release row and is never rewritten; the chunk stamp records only the
    /// first release that produced a chunk and is never overwritten either.
    /// </para>
    ///
    /// <para>
    /// <b>No backfill, on purpose.</b> The only candidate data is the chunk
    /// <c>ReleaseId</c> column, and that column is precisely what the old behaviour
    /// corrupted: for every release except the newest publish, its stamped membership
    /// no longer exists. Copying that into an "immutable" record would launder the
    /// defect into the source of truth. Pre-existing releases stay null and both
    /// rollback and retrieval treat null as UNKNOWN, never as "empty membership".
    /// </para>
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270123090000_AddCompanionReleaseMembership")]
    public partial class AddCompanionReleaseMembership : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MemberSourceIdsJson",
                table: "CompanionKnowledgeReleases",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MemberSourceIdsJson",
                table: "CompanionKnowledgeReleases");
        }
    }
}
