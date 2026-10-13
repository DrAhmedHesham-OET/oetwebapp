using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Embedding provenance for the admin assistant's codebase index (14 Oct 2026): which model
    /// produced a chunk's vector. Existing rows stay NULL, which the repair pass reads as
    /// "vector of unknown origin, re-embed". Additive and nullable: nothing existing is altered.
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270201100000_AddCodebaseChunkEmbeddingModel")]
    public partial class AddCodebaseChunkEmbeddingModel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EmbeddingModelId",
                table: "AiCodebaseChunks",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EmbeddingModelId",
                table: "AiCodebaseChunks");
        }
    }
}
