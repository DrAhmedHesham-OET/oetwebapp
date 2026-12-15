using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Content;

/// <summary>
/// Canonical profession-first course map shared by admin projections and write validation.
/// Empty video targets mean shared across every profession.
/// </summary>
public static class CourseContentMatrix
{
    public sealed record Profession(string Id, string Label);

    public static readonly IReadOnlyList<Profession> Professions =
    [
        new("medicine", "Medicine"),
        new("nursing", "Nursing"),
        new("pharmacy", "Pharmacy"),
        new("physiotherapy", "Physiotherapy"),
        new("dentistry", "Dentistry"),
        new("radiography", "Radiography"),
    ];

    /// <summary>
    /// Course Materials profession scopes: all twelve OET professions (owner handoff 11 Dec 2026). The six course professions plus Veterinary
    /// Science and the other allied-health disciplines, which are sold under the other-allied-health umbrella but keep their own
    /// profession-scoped Writing and Speaking folders. This list is for MATERIALS folders only. The learner-side
    /// video course filter (<see cref="Professions"/>, <see cref="IsProfession"/>, <see cref="VideoAppearsFor"/>) is deliberately
    /// unchanged, so no learner's video access moves; video TAGS accept all twelve through <see cref="VideoTargetProfessions"/>. The id is the account / role-play-card vocabulary
    /// (<c>ApplicationUser.ActiveProfessionId</c> = "veterinary"), which the learner gate matches on.
    /// </summary>
    public static readonly IReadOnlyList<Profession> MaterialProfessions =
    [
        .. Professions,
        new("veterinary", "Veterinary Science"),
        new("dietetics", "Dietetics"),
        new("occupational-therapy", "Occupational Therapy"),
        new("optometry", "Optometry"),
        new("podiatry", "Podiatry"),
        new("speech-pathology", "Speech Pathology"),
    ];

    /// <summary>
    /// Professions a video may be TAGGED for: the six course professions plus the other six disciplines (15 Dec 2026, profession-level
    /// video access), so a native Dietetics, Veterinary ... library video can carry its own tag. <see cref="Professions"/> stays the
    /// six that the learner-side course filter (<see cref="IsProfession"/>, <see cref="VideoAppearsFor"/>) has always used, so no
    /// learner's existing video access moves. A library video's access is decided by its scope and by library membership.
    /// </summary>
    public static readonly IReadOnlyList<Profession> VideoTargetProfessions =
    [
        .. Professions,
        .. MaterialProfessions.Where(m => !Professions.Any(p => string.Equals(p.Id, m.Id, StringComparison.OrdinalIgnoreCase))),
    ];

    public static bool IsVideoTargetProfession(string? value) =>
        VideoTargetProfessions.Any(p => string.Equals(p.Id, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool IsMaterialProfession(string? value) =>
        MaterialProfessions.Any(p => string.Equals(p.Id, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static readonly IReadOnlyList<string> Subtests = ["listening", "reading", "writing", "speaking"];
    public const string BasicEnglishSubtest = "basic-english";
    private static readonly HashSet<string> BasicEnglishSubtestAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        BasicEnglishSubtest, "general", "general-english", "general_english",
    };
    private static readonly HashSet<string> GeneralEnglishFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Basic English Course", "Basic English", "General English", "Academic / General English",
    };

    public static bool IsBasicEnglishSubtest(string? value) =>
        BasicEnglishSubtestAliases.Contains(value?.Trim() ?? string.Empty);

    public static bool IsBasicEnglishCollectionName(string? name)
    {
        var value = name?.Trim() ?? string.Empty;
        if (value.Length == 0) return false;
        if (GeneralEnglishFolderNames.Contains(value)) return true;
        var first = value.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault() ?? string.Empty;
        if (GeneralEnglishFolderNames.Contains(first)) return true;
        return value.Contains("Basic English", StringComparison.OrdinalIgnoreCase)
            || value.Contains("General English", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsBasicEnglishVideo(LibraryVideo video) =>
        IsBasicEnglishSubtest(video.SubtestCode) || IsBasicEnglishCollectionName(video.Title);

    public static bool IsVisibleInBasicEnglishScope(LibraryVideo video, bool entitled, bool exclusive) =>
        IsBasicEnglishVideo(video) ? entitled : !exclusive;

    public static bool IsProfession(string? value) =>
        Professions.Any(p => string.Equals(p.Id, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string[] ExpectedVideoTargets(string language, string subtest, string sourceProfession)
    {
        language = language.Trim().ToLowerInvariant();
        subtest = subtest.Trim().ToLowerInvariant();
        sourceProfession = sourceProfession.Trim().ToLowerInvariant();

        if (IsBasicEnglishSubtest(subtest) || subtest is "listening" or "reading") return [];
        if (subtest is not ("writing" or "speaking"))
            throw new ArgumentException("Unsupported course-video language or subtest.");

        if (!IsVideoTargetProfession(sourceProfession))
            throw new ArgumentException("Unsupported profession for Writing/Speaking.");
        return [sourceProfession];
    }

    public static bool TryValidateVideo(string? language, string? subtest, IReadOnlyCollection<string> targets, out string message)
    {
        var lang = language?.Trim().ToLowerInvariant();
        var section = subtest?.Trim().ToLowerInvariant();
        var supplied = targets.Select(x => x.Trim().ToLowerInvariant()).Where(x => x.Length > 0).Distinct().ToArray();
        var normalized = supplied.Where(IsVideoTargetProfession).Order().ToArray();

        if (normalized.Length != supplied.Length)
        {
            message = "Video profession targets contain an unsupported profession id.";
            return false;
        }

        if (lang is not ("en" or "ar"))
        {
            message = "Course videos require English or Arabic and a Listening, Reading, Writing, Speaking, or Basic English Course subtest.";
            return false;
        }

        if (IsBasicEnglishSubtest(section))
        {
            message = normalized.Length == 0
                ? string.Empty
                : "Basic English Course videos are shared and must target all professions.";
            return normalized.Length == 0;
        }

        if (!Subtests.Contains(section ?? string.Empty))
        {
            message = "Course videos require English or Arabic and a Listening, Reading, Writing, Speaking, or Basic English Course subtest.";
            return false;
        }

        if (section is "listening" or "reading")
        {
            message = normalized.Length == 0
                ? string.Empty
                : "Listening and Reading videos are shared and must target all professions.";
            return normalized.Length == 0;
        }

        var valid = normalized.Length > 0;
        message = valid ? string.Empty : "Writing and Speaking videos must target at least one profession.";
        return valid;
    }

    public static bool VideoAppearsFor(string professionId, string? language, string? subtest, IReadOnlyCollection<string> targets)
    {
        professionId = professionId.Trim().ToLowerInvariant();
        var section = subtest?.Trim().ToLowerInvariant();
        if (!TryValidateVideo(language, subtest, targets, out _)) return false;
        return targets.Count == 0 || targets.Contains(professionId, StringComparer.OrdinalIgnoreCase);
    }

    public static string VideoSourceLabel(string? language, string? subtest, IReadOnlyCollection<string> targets)
    {
        if (IsBasicEnglishSubtest(subtest)) return "Basic English Course";
        var isEnglish = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
        var langName = isEnglish ? "English" : "Arabic";
        if (subtest?.Trim().ToLowerInvariant() is "listening" or "reading") return $"Shared {langName}";
        var labels = VideoTargetProfessions
            .Where(p => targets.Contains(p.Id, StringComparer.OrdinalIgnoreCase))
            .Select(p => p.Label)
            .ToArray();
        return labels.Length == 0 ? langName : $"{string.Join(" + ", labels)} {langName}";
    }

    public static string? ResolveCourseFolder(string? subtest, string? courseFolder, string? title)
    {
        if (subtest?.Trim().ToLowerInvariant() is not ("writing" or "speaking")) return null;
        var normalized = courseFolder?.Trim().ToLowerInvariant();
        if (normalized is "sessions" or "workshops") return normalized;
        return title?.Contains("workshop", StringComparison.OrdinalIgnoreCase) == true ? "workshops" : "sessions";
    }

    public static (string? Kind, string? ProfessionId) ResolveMaterialScope(
        MaterialFolder folder, IReadOnlyDictionary<string, MaterialFolder> allFolders)
    {
        var current = folder;
        var guard = 0;
        while (current is not null && guard++ < 64)
        {
            if (MaterialScopeKinds.IsValid(current.ScopeKind)) return (current.ScopeKind, current.ProfessionId);
            if (GeneralEnglishFolderNames.Contains(current.Name?.Trim() ?? string.Empty))
                return (MaterialScopeKinds.GeneralEnglish, null);
            var profession = MaterialProfessions.FirstOrDefault(p =>
                string.Equals(p.Id, current.Name?.Trim(), StringComparison.OrdinalIgnoreCase)
                || string.Equals(p.Label, current.Name?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (profession is not null) return (MaterialScopeKinds.Profession, profession.Id);
            if (current.ParentFolderId is null) break;
            allFolders.TryGetValue(current.ParentFolderId, out current);
        }
        var subtest = ResolveMaterialSubtest(folder, allFolders);
        return subtest is "listening" or "reading" ? (MaterialScopeKinds.Shared, null) : (null, null);
    }

    public static string? ResolveMaterialSubtest(
        MaterialFolder folder, IReadOnlyDictionary<string, MaterialFolder> allFolders)
    {
        var current = folder;
        var guard = 0;
        while (current is not null && guard++ < 64)
        {
            var explicitCode = current.SubtestCode?.Trim().ToLowerInvariant();
            if (Subtests.Contains(explicitCode ?? string.Empty)) return explicitCode;
            var byName = current.Name?.Trim().ToLowerInvariant();
            if (Subtests.Contains(byName ?? string.Empty)) return byName;
            if (current.ParentFolderId is null) break;
            allFolders.TryGetValue(current.ParentFolderId, out current);
        }
        return null;
    }
}

public static class MaterialScopeKinds
{
    public const string Shared = "shared";
    public const string Profession = "profession";
    public const string GeneralEnglish = "general_english";

    public static bool IsValid(string? value) => value is Shared or Profession or GeneralEnglish;
}
