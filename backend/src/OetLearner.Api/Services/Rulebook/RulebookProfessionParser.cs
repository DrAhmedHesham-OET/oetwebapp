using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;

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
        // The Writing profile wizard stores the umbrella "Modified Allied Health Profession" choice as "other".
        ["other"] = ExamProfession.OtherAlliedHealth,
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

    /// <summary>The requested profession, or (when none is sent) the signed-in learner's own; never Medicine by default.</summary>
    public static async Task<ExamProfession> ResolveForLearnerAsync(
        string? requested, string userId, LearnerDbContext db, CancellationToken ct)
        => Require(string.IsNullOrWhiteSpace(requested)
            ? await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.ActiveProfessionId).FirstOrDefaultAsync(ct)
            : requested);

    private static string Normalize(string? value)
        => new((value ?? string.Empty)
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray());
}