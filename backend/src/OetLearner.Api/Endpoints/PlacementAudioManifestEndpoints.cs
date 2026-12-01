using OetLearner.Api.Services.Placement.Engine;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin evidence for the placement test's heard audio (Free Placement Test specification of 1 Dec 2026, L-01):
/// the inventory of every Listening recording and heard Speaking prompt with its asset id, version, review state,
/// generation record and automatic checks. Read-only and admin click only: it reads the audio index and the stored
/// files, writes nothing and calls no voice provider.
/// </summary>
public static class PlacementAudioManifestEndpoints
{
    /// <summary>Maps <c>GET /v1/admin/placement/audio/manifest</c> onto the <c>/v1/admin/placement</c> group, next to
    /// the other audio routes (same "AdminReviewOps" permission as <c>GET /audio</c>). Query: <c>verify</c> (default
    /// true: re-read each stored file to prove its size and SHA-256) and <c>voiceNames</c> (default false: look the
    /// voice names up at the provider).</summary>
    public static RouteGroupBuilder MapPlacementAudioManifest(this RouteGroupBuilder adminPlacement)
    {
        adminPlacement.MapGet("/audio/manifest", async (
            PlacementAudioStudioService studio, bool? verify, bool? voiceNames, CancellationToken ct) =>
            Results.Ok(await studio.BuildManifestAsync(verify ?? true, voiceNames ?? false, ct)))
            .WithAdminRead("AdminReviewOps");

        return adminPlacement;
    }
}
