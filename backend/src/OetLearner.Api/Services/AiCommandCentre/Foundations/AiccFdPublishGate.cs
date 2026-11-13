using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Foundations;

/// <summary>
/// Keeps Reading and Listening publication disabled until the owner activates the factory (AT-R0, AT-L0: "no unauthorised exam or audio publication").
/// Two refusals, both run at publish and at rollback by the asset service:
/// a neutral schema fixture is test data and can never be published; and nothing of skill reading or listening can be published while its factory agent
/// is not ACTIVE (it is seeded PLANNED, with the owner's missing dependencies named). Publication of a person-approved exact version still needs a Super
/// Admin, so this adds a refusal and removes no safeguard.
/// </summary>
public sealed class AiccFdPublishGate(LearnerDbContext db) : IAiccPublishGate
{
    public async Task<string?> CheckAsync(AiccAsset asset, AiccAssetVersion version, CancellationToken ct)
    {
        if (asset.AssetType == AiccFdConstants.FixtureAssetType)
            return "A neutral schema fixture is test data, not exam content. It can never be published.";

        if (asset.Skill is AiccSkills.Reading or AiccSkills.Listening)
        {
            var agentId = asset.Skill == AiccSkills.Reading ? AiccAgentTypes.ReadingFactory : AiccAgentTypes.ListeningFactory;
            var activation = await db.AiccAgents.AsNoTracking().Where(a => a.Id == agentId).Select(a => a.Activation).FirstOrDefaultAsync(ct);
            if (activation != AiccActivation.Active)
                return $"The {asset.Skill} factory is PLANNED, not activated, so {asset.Skill} content cannot be published yet. Publication stays disabled until the owner supplies and approves the rulebook, blueprint and source package and the agent is activated.";
        }

        return null;
    }
}
