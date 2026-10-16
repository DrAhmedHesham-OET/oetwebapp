namespace OetLearner.Api.Services.Rulebook;

public static class RulebookProfessionParser
{
    public static bool TryParse(string? value, out ExamProfession profession)
    {
        var normalized = Normalize(value);
        foreach (var candidate in Enum.GetValues<ExamProfession>())
        {
            if (Normalize(candidate.ToString()) == normalized)
            {
                profession = candidate;
                return true;
            }
        }

        // Spellings the account, card and material data use for the same profession. Without these a
        // learner stored as "veterinary-science" parsed as nothing and callers fell back to Medicine.
        if (Aliases.TryGetValue(normalized, out var aliased))
        {
            profession = aliased;
            return true;
        }

        profession = default;
        return false;
    }

    private static readonly Dictionary<string, ExamProfession> Aliases = new(StringComparer.Ordinal)
    {
        ["veterinaryscience"] = ExamProfession.Veterinary,
        ["dental"] = ExamProfession.Dentistry,
        ["dietitian"] = ExamProfession.Dietetics,
        ["ot"] = ExamProfession.OccupationalTherapy,
        ["radiographer"] = ExamProfession.Radiography,
        ["speechlanguagepathology"] = ExamProfession.SpeechPathology,
        ["alliedhealth"] = ExamProfession.OtherAlliedHealth,
        ["modifiedalliedhealth"] = ExamProfession.OtherAlliedHealth,
        ["modifiedalliedhealthprofession"] = ExamProfession.OtherAlliedHealth,
    };

    /// <summary>The profession, or a stop: a blank or unrecognised value never becomes Medicine.</summary>
    public static ExamProfession Require(string? value)
        => TryParse(value, out var parsed)
            ? parsed
            : throw ApiException.Conflict(
                "profession_not_recognised",
                "This item has no recognised profession, so it cannot be assessed against a rulebook. Please contact support.");

    private static string Normalize(string? value)
        => new((value ?? string.Empty)
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray());
}