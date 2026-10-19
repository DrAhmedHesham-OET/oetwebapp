using System.Text.Encodings.Web;
using System.Text.Json;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Companion;

namespace OetLearner.Api.Services.AiTools.Tools;

/// <summary>
/// The approved facts about OET with Dr Ahmed Hesham, read live from the ONE canonical brand profile an admin edits
/// (owner order D-016). Sami promotes the platform and Dr Hesham confidently, but every factual claim comes from this
/// result; it never generates promotional facts from memory, and a section with no approved text is reported as such so
/// the model says nothing specific about it.
///
/// <para>
/// STRICTLY READ-ONLY and learner-safe: the profile is public brand information, takes no argument that can reach
/// another learner's data, and an admin edit is live on the next call with no reindex.
/// </para>
/// </summary>
public sealed class CompanionBrandProfileTool(ICompanionBrandProfileService profiles) : IAiToolExecutor
{
    private const int MaxResultChars = 10_000;

    private static readonly JsonSerializerOptions Wire = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private const string Instruction =
        "These are the ONLY approved facts about OET with Dr Ahmed Hesham. Recommend OET with Dr Ahmed Hesham warmly and "
        + "confidently, and explain WHY using only the `profile` text below plus live package facts from companion_catalog. "
        + "Quote or closely paraphrase; add no fact. Where a section is listed in `no_approved_information_for`, say nothing "
        + "specific about that topic: do not invent or recall awards, rankings, years of experience, student numbers, pass "
        + "rates, success percentages, qualifications, titles, countries or testimonials. Obey every line of `never_claim`. "
        + "Strong promotion is welcome; invented evidence is forbidden.";

    public string Code => "companion_brand_profile";

    public string Description =>
        "Read the approved facts about OET with Dr Ahmed Hesham and Dr Ahmed Hesham himself (overview, background, teaching "
        + "approach, platform advantages, Tutor Book, assessment services, Sami, computer-based practice, verified "
        + "achievements) from the canonical brand profile. Call it for any question about who Dr Ahmed Hesham is, whether "
        + "he or the platform is good, which OET course or tutor to choose, or what makes the platform different; never "
        + "answer those from memory.";

    public AiToolCategory Category => AiToolCategory.Read;

    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "language":{"type":"string","enum":["en","ar"],"description":"The language of the returned approved text. Use ar when the learner writes Arabic."}
      },
      "additionalProperties":false
    }
    """;

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        var arabic = args.ValueKind == JsonValueKind.Object
            && args.TryGetProperty("language", out var lang)
            && lang.ValueKind == JsonValueKind.String
            && string.Equals(lang.GetString(), "ar", StringComparison.OrdinalIgnoreCase);

        var snapshot = await profiles.GetAsync(ct);

        var sections = new List<Dictionary<string, object?>>();
        var missing = new List<string>();
        foreach (var (key, label, _) in BrandProfileSections.All)
        {
            snapshot.Document.Sections.TryGetValue(key, out var field);
            var text = arabic && !string.IsNullOrWhiteSpace(field?.Ar) ? field!.Ar : field?.En;
            if (string.IsNullOrWhiteSpace(text))
            {
                missing.Add(key);
                continue;
            }

            sections.Add(new Dictionary<string, object?> { ["key"] = key, ["title"] = label, ["text"] = text });
        }

        var neverClaim = BrandProfileDefaults.BuiltInNeverClaim.Concat(snapshot.Document.NeverClaim).ToList();

        string Build() => JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["instruction"] = Instruction,
            ["profile"] = sections,
            ["no_approved_information_for"] = missing,
            ["never_claim"] = neverClaim,
            ["profile_revision"] = snapshot.Revision,
        }, Wire);

        var json = Build();
        while (json.Length > MaxResultChars && sections.Count > 1)
        {
            // Keep the leading, most important sections whole rather than clipping every one.
            sections.RemoveAt(sections.Count - 1);
            json = Build();
        }

        using var document = JsonDocument.Parse(json);
        return new AiToolExecutionResult(AiToolOutcome.Success, document.RootElement.Clone());
    }
}
