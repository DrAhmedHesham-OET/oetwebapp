using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Foundations;

/// <summary>
/// Runs the generic Reading and Listening structure checks (20/6/16 and 24/6/12, unique ids, contiguous numbering, key format, evidence and audio
/// metadata) inside the code-validation stage (QA-02, role R6), next to the generic validators, so an exam asset with a wrong structure is blocked before
/// any paid review. It handles exam assets only: the neutral fixture and any asset type with "exam" in its name. It contains no content-specific rule
/// (those are PENDING SOURCE). Pure and fast: no I/O. An error becomes a HIGH issue (it blocks the version); a warning becomes a LOW one, except the
/// standing "no approved blueprint" notice, which would otherwise be added to every asset and is already shown as inactive in the Foundations panel.
/// </summary>
public sealed class AiccFdAssetValidator : IAiccAssetValidator
{
    public string Name => "reading_listening_structure";

    public bool Handles(string skill, string assetType)
        => skill is AiccSkills.Reading or AiccSkills.Listening
           && (string.Equals(assetType, AiccFdConstants.FixtureAssetType, StringComparison.Ordinal)
               || assetType.Contains("exam", StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<AiccValidationIssue> Validate(AiccAsset asset, string contentJson)
    {
        var report = asset.Skill == AiccSkills.Reading
            ? AiccFdValidators.ValidateReading(contentJson)
            : AiccFdValidators.ValidateListening(contentJson, null, Tunables.AiccFdTimestampToleranceMs.Value);

        var issues = new List<AiccValidationIssue>();
        foreach (var issue in report.Issues)
        {
            var isError = issue.Severity == AiccFdValidators.Error;
            if (!isError && issue.Code == "blueprint_unsupplied") continue;
            var category = issue.Code == "key_not_option" ? AiccFindingCategories.WrongAnswerKey : "other";
            issues.Add(new AiccValidationIssue(isError ? AiccSeverities.High : AiccSeverities.Low, category, issue.Path, "", issue.Message));
        }

        return issues;
    }
}
