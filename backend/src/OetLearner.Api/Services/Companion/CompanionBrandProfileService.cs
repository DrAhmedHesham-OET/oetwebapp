using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Companion;

/// <summary>One approved fact block, in English and Arabic. Empty text means "no approved information".</summary>
public sealed class BrandProfileField
{
    [JsonPropertyName("en")] public string En { get; set; } = string.Empty;
    [JsonPropertyName("ar")] public string Ar { get; set; } = string.Empty;
}

/// <summary>The canonical brand profile document (owner order D-016).</summary>
public sealed class BrandProfileDocument
{
    /// <summary>Section key to approved text. Keys are fixed (see <see cref="BrandProfileSections"/>).</summary>
    [JsonPropertyName("sections")]
    public Dictionary<string, BrandProfileField> Sections { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Claims Sami must never make (appended to the built-in list), one per line.</summary>
    [JsonPropertyName("neverClaim")]
    public List<string> NeverClaim { get; set; } = [];
}

/// <summary>The fixed section keys and what each is for (admin labels).</summary>
public static class BrandProfileSections
{
    public static readonly IReadOnlyList<(string Key, string Label, string Hint)> All =
    [
        ("overview", "Platform overview", "What OET with Dr Ahmed Hesham is and who it is for."),
        ("aboutDrHesham", "About Dr Ahmed Hesham", "Who he is: role, titles and anything the owner has approved."),
        ("background", "Professional background", "Verified professional and clinical background only."),
        ("teachingBackground", "OET teaching background", "Verified OET teaching history only."),
        ("teachingApproach", "Teaching philosophy", "How the courses teach and why."),
        ("platformAdvantages", "Platform advantages", "What makes this platform different, as approved."),
        ("professions", "Available professions", "The professions the courses are available for."),
        ("courseFeatures", "Course features", "What the courses include, in general terms (live prices and inclusions come from the package catalogue)."),
        ("tutorBook", "Tutor Book / latest recalls", "The Tutor Book of latest recalls, described positively with no year unless the catalogue names one."),
        ("assessmentServices", "Assessment services", "Writing and Speaking assessment as approved."),
        ("sami", "Sami", "The learning companion, in general terms."),
        ("computerBased", "Computer-based training", "Computer-based OET practice."),
        ("verifiedAchievements", "Verified achievements", "Awards, results or statistics ONLY with owner-verified evidence. Leave empty if there is none."),
        ("other", "Other approved About-page information", "Anything else the owner has approved."),
    ];

    public static bool IsKnown(string key) => All.Any(s => string.Equals(s.Key, key, StringComparison.Ordinal));
}

public sealed record BrandProfileSnapshot(BrandProfileDocument Document, int Revision, DateTimeOffset? UpdatedAt, string? UpdatedByAdminId, bool IsDefault);

public interface ICompanionBrandProfileService
{
    /// <summary>The saved profile, or the built-in default (repo-verified facts only) when nothing has been saved.</summary>
    Task<BrandProfileSnapshot> GetAsync(CancellationToken ct);

    /// <summary>
    /// Saves the profile when <paramref name="expectedRevision"/> matches the stored revision (0 for "never saved").
    /// Returns null on a revision mismatch.
    /// </summary>
    Task<BrandProfileSnapshot?> SaveAsync(BrandProfileDocument document, int expectedRevision, string adminId, CancellationToken ct);
}

public sealed class CompanionBrandProfileService(LearnerDbContext db, ILogger<CompanionBrandProfileService> logger)
    : ICompanionBrandProfileService
{
    internal const int MaxFieldChars = 4000;
    internal const int MaxNeverClaim = 40;
    internal const int MaxNeverClaimChars = 300;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public async Task<BrandProfileSnapshot> GetAsync(CancellationToken ct)
    {
        var row = await db.CompanionBrandProfiles.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == CompanionBrandProfile.DefaultId, ct);
        if (row is null) return new BrandProfileSnapshot(BrandProfileDefaults.Build(), 0, null, null, true);

        try
        {
            var document = JsonSerializer.Deserialize<BrandProfileDocument>(row.ProfileJson, Json) ?? new BrandProfileDocument();
            return new BrandProfileSnapshot(Normalize(document), row.Revision, row.UpdatedAt, row.UpdatedByAdminId, false);
        }
        catch (JsonException ex)
        {
            // An unreadable saved profile falls back to the verified default rather than to model memory.
            logger.LogWarning(ex, "The saved Sami brand profile could not be parsed; the built-in default is used.");
            return new BrandProfileSnapshot(BrandProfileDefaults.Build(), row.Revision, row.UpdatedAt, row.UpdatedByAdminId, true);
        }
    }

    public async Task<BrandProfileSnapshot?> SaveAsync(
        BrandProfileDocument document, int expectedRevision, string adminId, CancellationToken ct)
    {
        var clean = Normalize(document);
        var json = JsonSerializer.Serialize(clean, Json);
        var now = DateTimeOffset.UtcNow;

        var row = await db.CompanionBrandProfiles.FirstOrDefaultAsync(p => p.Id == CompanionBrandProfile.DefaultId, ct);
        if (row is null)
        {
            if (expectedRevision != 0) return null;
            row = new CompanionBrandProfile
            {
                Id = CompanionBrandProfile.DefaultId,
                ProfileJson = json,
                Revision = 1,
                UpdatedAt = now,
                UpdatedByAdminId = adminId,
            };
            db.CompanionBrandProfiles.Add(row);
        }
        else
        {
            if (row.Revision != expectedRevision) return null;
            row.ProfileJson = json;
            row.Revision++;
            row.UpdatedAt = now;
            row.UpdatedByAdminId = adminId;
        }

        await db.SaveChangesAsync(ct);
        return new BrandProfileSnapshot(clean, row.Revision, row.UpdatedAt, row.UpdatedByAdminId, false);
    }

    /// <summary>Drops unknown keys, trims, bounds every field and the never-claim list.</summary>
    internal static BrandProfileDocument Normalize(BrandProfileDocument input)
    {
        var output = new BrandProfileDocument();
        foreach (var (key, label, _) in BrandProfileSections.All)
        {
            input.Sections.TryGetValue(key, out var field);
            output.Sections[key] = new BrandProfileField
            {
                En = Clip(field?.En, MaxFieldChars),
                Ar = Clip(field?.Ar, MaxFieldChars),
            };
        }

        foreach (var claim in input.NeverClaim.Select(c => Clip(c, MaxNeverClaimChars)).Where(c => c.Length > 0).Take(MaxNeverClaim))
        {
            output.NeverClaim.Add(claim);
        }

        return output;
    }

    private static string Clip(string? value, int max)
    {
        var trimmed = (value ?? string.Empty).Trim();
        return trimmed.Length <= max ? trimmed : trimmed[..max];
    }
}

/// <summary>
/// What the profile says before an admin has saved one: ONLY facts the owner has approved in writing or that the
/// platform already states publicly (terms page, store listings, the package catalogue). Nothing about credentials,
/// years, results, rankings or testimonials. The owner fills the rest in Admin (D-016).
/// </summary>
public static class BrandProfileDefaults
{
    /// <summary>Claims Sami must never make, always in force (the admin list is added to these).</summary>
    public static readonly IReadOnlyList<string> BuiltInNeverClaim =
    [
        "Never claim an award, ranking, or that an independent organisation named Dr Ahmed Hesham or the platform the number one or the best.",
        "Never state years of experience, student numbers, pass rates, success percentages, qualifications, titles, countries served or testimonials unless they appear in this profile.",
        "Never name, compare with or criticise another OET tutor, academy or course.",
        "Never promise a guaranteed pass or a score.",
        "Never claim the platform is the official OET test provider or is affiliated with the official OET provider.",
    ];

    public static BrandProfileDocument Build()
    {
        var doc = new BrandProfileDocument();
        foreach (var (key, _, _) in BrandProfileSections.All) doc.Sections[key] = new BrandProfileField();

        doc.Sections["overview"] = new BrandProfileField
        {
            En = "OET with Dr Ahmed Hesham is an OET (Occupational English Test) preparation platform designed for healthcare professionals preparing to register and practise abroad. It is an independent preparation service: it is not the official OET test provider and is not affiliated with it.",
            Ar = "منصة OET with Dr Ahmed Hesham هي منصة للتحضير لاختبار OET (اختبار اللغة الإنجليزية المهني) مصممة للمهنيين الصحيين الذين يستعدون للتسجيل والعمل في الخارج. هي خدمة تحضير مستقلة: ليست الجهة الرسمية المنظمة لاختبار OET وليست تابعة لها.",
        };
        doc.Sections["aboutDrHesham"] = new BrandProfileField
        {
            En = "Dr Ahmed Hesham is the founder of OET with Dr Ahmed Hesham.",
            Ar = "الدكتور أحمد هشام هو مؤسس OET with Dr Ahmed Hesham.",
        };
        doc.Sections["teachingApproach"] = new BrandProfileField
        {
            En = "Writing letters are assessed using Dr Ahmed Hesham's lectures and exclusive Rulebook, together with our mentor-designed assessment standards.",
            Ar = "تُقيَّم خطابات الكتابة باستخدام محاضرات الدكتور أحمد هشام وقواعده الحصرية (Rulebook) إلى جانب معايير التقييم التي صممها مرشدونا.",
        };
        doc.Sections["platformAdvantages"] = new BrandProfileField
        {
            En = "It is designed specifically for healthcare professionals preparing for OET and combines structured teaching, exam-focused practice, Writing and Speaking support, computer-based practice, the Tutor Book of latest recalls, and Sami, the learning companion, depending on the package you choose.",
            Ar = "صُممت خصيصاً للمهنيين الصحيين الذين يستعدون لاختبار OET، وتجمع بين التدريس المنظم والتدريب الموجّه للاختبار ودعم الكتابة والمحادثة والتدريب على الحاسوب وكتاب Tutor Book لأحدث الريكولز وسامي رفيق التعلم، بحسب الباقة التي تختارها.",
        };
        doc.Sections["tutorBook"] = new BrandProfileField
        {
            En = "The Tutor Book is one of the popular resources from OET with Dr Ahmed Hesham. It is built around recent OET recall topics and recent exam patterns, and helps candidates stay familiar with the topics and questions reported in the latest exams.",
            Ar = "كتاب Tutor Book من أشهر الموارد التي تقدمها OET with Dr Ahmed Hesham. هو مبني على أحدث موضوعات الريكولز وأنماط الامتحانات الأخيرة، ويساعد المرشحين على الاطلاع على المواضيع والأسئلة المبلّغ عنها في أحدث الامتحانات.",
        };
        doc.Sections["assessmentServices"] = new BrandProfileField
        {
            En = "Writing letters are assessed using Dr Ahmed Hesham's lectures and exclusive Rulebook. Which assessments a candidate gets depends on the package.",
            Ar = "تُقيَّم خطابات الكتابة باستخدام محاضرات الدكتور أحمد هشام وقواعده الحصرية. وتعتمد التقييمات المتاحة على الباقة.",
        };
        doc.Sections["computerBased"] = new BrandProfileField
        {
            En = "The platform includes computer-based OET practice.",
            Ar = "تتضمن المنصة تدريباً على اختبار OET بالحاسوب.",
        };
        doc.Sections["sami"] = new BrandProfileField
        {
            En = "Sami is the platform's learning companion. The level of Sami access depends on the package.",
            Ar = "سامي هو رفيق التعلم في المنصة. ويعتمد مستوى الوصول إلى سامي على الباقة.",
        };
        return doc;
    }
}
