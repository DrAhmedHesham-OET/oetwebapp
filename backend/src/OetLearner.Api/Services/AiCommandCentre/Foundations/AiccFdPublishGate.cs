using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Foundations;

/// <summary>
/// Keeps Reading publication disabled (not built) and Listening publication disabled until the owner activates the factory (AT-R0, AT-L0: "no
/// unauthorised exam or audio publication"). The refusals run at publish and at rollback by the asset service: a neutral schema fixture is test data and
/// can never be published; nothing of skill reading can be published at all; and nothing of skill listening can be published while its factory agent is
/// not ACTIVE. Publication of a person-approved exact version still needs a Super Admin, so this adds a refusal and removes no safeguard.
/// </summary>
public sealed class AiccFdPublishGate(LearnerDbContext db) : IAiccPublishGate
{
    public async Task<string?> CheckAsync(AiccAsset asset, AiccAssetVersion version, CancellationToken ct)
    {
        if (asset.AssetType == AiccFdConstants.FixtureAssetType)
            return "A neutral schema fixture is test data, not exam content. It can never be published.";

        // The Reading factory can be activated to make drafts, so activation must not open publication: publishing Reading is not built.
        if (asset.Skill == AiccSkills.Reading)
            return "Reading publication is not built: the Reading factory makes supervised drafts only and nothing is published or imported into the learner Reading platform.";

        // The Listening factory can likewise be activated to make drafts; publishing them is not built either.
        if (asset.AssetType.StartsWith(ReadingFactory.AiccRd.ListeningAssetTypePrefix, StringComparison.Ordinal))
            return "Listening publication of factory drafts is not built: nothing is published or imported into the learner Listening platform.";

        if (asset.Skill == AiccSkills.Listening)
        {
            var activation = await db.AiccAgents.AsNoTracking().Where(a => a.Id == AiccAgentTypes.ListeningFactory).Select(a => a.Activation).FirstOrDefaultAsync(ct);
            if (activation != AiccActivation.Active)
                return "The listening factory is PLANNED, not activated, so listening content cannot be published yet. Publication stays disabled until the owner supplies and approves the rulebook, blueprint and source package and the agent is activated.";
        }

        return null;
    }
}
