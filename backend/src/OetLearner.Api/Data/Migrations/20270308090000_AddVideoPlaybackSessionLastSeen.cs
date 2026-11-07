using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations
{
    /// <summary>
    /// Video playback liveness (hand-authored): one nullable column on <c>VideoPlaybackSessions</c>. A session is
    /// stamped on issue and on every renew; the concurrent-video cap counts only sessions seen recently, so an
    /// abandoned session no longer holds a slot for up to twice the video length. Purely additive: no backfill
    /// (null falls back to <c>IssuedAt</c>, which makes every pre-existing abandoned session stop counting at once).
    /// </summary>
    [DbContext(typeof(LearnerDbContext))]
    [Migration("20270308090000_AddVideoPlaybackSessionLastSeen")]
    public partial class AddVideoPlaybackSessionLastSeen : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastSeenAt",
                table: "VideoPlaybackSessions",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "LastSeenAt", table: "VideoPlaybackSessions");
        }
    }
}
