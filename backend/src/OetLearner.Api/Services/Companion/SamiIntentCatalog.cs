namespace OetLearner.Api.Services.Companion;

/// <summary>
/// The global Canonical Intent Registry: the owner's 200 candidate questions
/// (SAMI Candidate Query Bank, 13 Oct 2026), each with English, Arabic and mixed
/// variants, the resource it resolves, and its acceptance criterion.
///
/// <para>
/// <b>This is platform knowledge, not learner memory</b> (query bank section 2).
/// Nothing in it is about a person, it is never written to a learner's memory,
/// and it is read by the matcher on every turn without a model call. Adding a
/// wording is a data edit here (or an admin mapping row), never a prompt edit.
/// </para>
///
/// <para>
/// The rows live in two partial files so each stays reviewable:
/// <c>SamiIntentCatalog.GroupsAToD.cs</c> (001-100) and
/// <c>SamiIntentCatalog.GroupsEToJ.cs</c> (101-200).
/// </para>
/// </summary>
public static partial class SamiIntentCatalog
{
    /// <summary>The bank is exactly this long; the self-check fails when it is not.</summary>
    public const int ExpectedCount = 206;

    private sealed record State(IReadOnlyList<SamiIntent> Intents, IReadOnlyList<string> Problems);

    private static readonly Lazy<State> Cached = new(Build);

    /// <summary>Every intent, ordered by bank number.</summary>
    public static IReadOnlyList<SamiIntent> All => Cached.Value.Intents;

    /// <summary>Authoring problems (duplicate or missing numbers/ids). Empty when sound.</summary>
    public static IReadOnlyList<string> Problems => Cached.Value.Problems;

    public static SamiIntent? ByNumber(int number) => All.FirstOrDefault(i => i.Number == number);

    public static SamiIntent? ById(string? intentId) =>
        string.IsNullOrWhiteSpace(intentId)
            ? null
            : All.FirstOrDefault(i => string.Equals(i.IntentId, intentId.Trim(), StringComparison.OrdinalIgnoreCase));

    private static State Build()
    {
        var raw = new List<SamiIntent>(ExpectedCount);
        raw.AddRange(GroupsAToD());
        raw.AddRange(GroupsEToJ());
        raw.AddRange(GroupsAddendum());

        var problems = new List<string>();
        var byNumber = new Dictionary<int, SamiIntent>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var intent in raw.OrderBy(i => i.Number))
        {
            if (byNumber.ContainsKey(intent.Number))
            {
                problems.Add($"Duplicate bank number {intent.Number} ({intent.IntentId}).");
                continue;
            }

            if (!ids.Add(intent.IntentId))
            {
                problems.Add($"Duplicate intent id {intent.IntentId} (number {intent.Number}).");
                continue;
            }

            byNumber[intent.Number] = intent;
        }

        for (var n = 1; n <= ExpectedCount; n++)
        {
            if (!byNumber.ContainsKey(n)) problems.Add($"Bank number {n:000} is missing.");
        }

        return new State(byNumber.Values.OrderBy(i => i.Number).ToList(), problems);
    }

    private static string GroupOf(int number) => number switch
    {
        <= 25 => "A",
        <= 60 => "B",
        <= 80 => "C",
        <= 100 => "D",
        <= 120 => "E",
        <= 135 => "F",
        <= 160 => "G",
        <= 175 => "H",
        <= 190 => "I",
        _ => "J",
    };

    // ── Row builders ─────────────────────────────────────────────────────────
    // Positional on purpose: 200 rows read as a table, and a wrong argument is a
    // compile error rather than a silently missing property.

    /// <summary>Navigation to one resource; the generic <c>nav</c> template answers it.</summary>
    private static SamiIntent Nav(
        int no, string intentId, bool p0, string resourceId, string question, string behaviour,
        params string[] variants) =>
        Make(no, intentId, p0, SamiIntentKind.Navigation, resourceId, "nav", string.Empty, question, behaviour, variants);

    /// <summary>Navigation with a dedicated answer template (<paramref name="answerKey"/>).</summary>
    private static SamiIntent NavAs(
        int no, string intentId, bool p0, string resourceId, string answerKey, string question, string behaviour,
        params string[] variants) =>
        Make(no, intentId, p0, SamiIntentKind.Navigation, resourceId, answerKey, string.Empty, question, behaviour, variants);

    /// <summary>A live account fact (package, expiry, Sami access, device policy).</summary>
    private static SamiIntent Fact(
        int no, string intentId, bool p0, string answerKey, string? resourceId, string question, string behaviour,
        params string[] variants) =>
        Make(no, intentId, p0, SamiIntentKind.AccountFact, resourceId, answerKey, string.Empty, question, behaviour, variants);

    /// <summary>Verified account-support steps.</summary>
    private static SamiIntent Support(
        int no, string intentId, bool p0, string answerKey, string? resourceId, string question, string behaviour,
        params string[] variants) =>
        Make(no, intentId, p0, SamiIntentKind.Support, resourceId, answerKey, string.Empty, question, behaviour, variants);

    /// <summary>A scope boundary; <paramref name="resourceId"/> is the dedicated workflow to point to.</summary>
    private static SamiIntent Boundary(
        int no, string intentId, bool p0, string answerKey, string? resourceId, string question, string behaviour,
        params string[] variants) =>
        Make(no, intentId, p0, SamiIntentKind.Boundary, resourceId, answerKey, string.Empty, question, behaviour, variants);

    /// <summary>Trust behaviour: uncertainty, conflicts, stale links.</summary>
    private static SamiIntent Trust(
        int no, string intentId, bool p0, string answerKey, string? resourceId, string question, string behaviour,
        params string[] variants) =>
        Make(no, intentId, p0, SamiIntentKind.Trust, resourceId, answerKey, string.Empty, question, behaviour, variants);

    /// <summary>
    /// An intent the model answers. <paramref name="toolHints"/> is a comma-separated
    /// list of tool codes; <paramref name="resourceId"/> (optional) is a destination
    /// whose verified link is handed to the model.
    /// </summary>
    private static SamiIntent Assist(
        int no, string intentId, bool p0, SamiIntentKind kind, string? resourceId, string toolHints,
        string question, string behaviour, params string[] variants) =>
        Make(no, intentId, p0, kind, resourceId, "assist", toolHints, question, behaviour, variants);

    private static SamiIntent Make(
        int no, string intentId, bool p0, SamiIntentKind kind, string? resourceId, string answerKey,
        string toolHints, string question, string behaviour, string[] variants)
    {
        var tools = string.IsNullOrWhiteSpace(toolHints)
            ? Array.Empty<string>()
            : toolHints.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return new SamiIntent
        {
            Number = no,
            IntentId = intentId,
            Group = GroupOf(no),
            P0 = p0,
            Kind = kind,
            ResourceId = resourceId,
            AnswerKey = answerKey,
            Question = question,
            RequiredBehaviour = behaviour,
            Variants = variants,
            ToolHints = tools,
            SourceOfTruth = kind switch
            {
                SamiIntentKind.Navigation => "CompanionDestinationRegistry route table + live entitlement snapshot",
                SamiIntentKind.AccountFact => "EffectiveEntitlementSnapshot + CompanionAccessResolver (live)",
                SamiIntentKind.Support => "Platform support facts (TrustedDeviceService, runtime security settings)",
                SamiIntentKind.Boundary => "Sami scope boundaries (SamiBoundaryAnswers + CompanionPromptComposer)",
                SamiIntentKind.Trust => "Live platform configuration; never model memory",
                _ => "Companion memory, rulebooks and approved sources via tools",
            },
        };
    }
}
