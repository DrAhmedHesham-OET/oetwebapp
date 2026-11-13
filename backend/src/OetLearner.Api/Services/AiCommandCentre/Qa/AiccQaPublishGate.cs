using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Qa;

/// <summary>A QA Lab case is a test fixture with planted defects (or a clean control). Whatever its review result, it can never be published to a candidate-facing
/// destination: the publish and rollback transactions run every registered gate, and this one always refuses an asset of the lab's own type.</summary>
public sealed class AiccQaPublishGate : IAiccPublishGate
{
    public Task<string?> CheckAsync(AiccAsset asset, AiccAssetVersion version, CancellationToken ct)
        => Task.FromResult<string?>(asset.AssetType == AiccQaConstants.QaAssetType
            ? "A QA Lab case is a test fixture with planted defects. It can never be published."
            : null);
}
