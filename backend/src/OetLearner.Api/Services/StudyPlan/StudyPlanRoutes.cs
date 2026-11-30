using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Content;

namespace OetLearner.Api.Services.Planner;

/// <summary>Where a plan task opens. <paramref name="Dead"/>: the stored content cannot be opened, so the hub is shown.</summary>
public sealed record StudyPlanLink(string Route, bool Dead);

public sealed record OpenableRoleCard(
    string Id,
    string ContentItemId,
    string Title,
    string PrimaryCategory,
    string SecondaryTagsJson,
    int Minutes);

/// <summary>
/// The one place a study-plan link is built, and the one definition of which ids each learner page opens: the Reading
/// and Listening pages open <see cref="ContentPaper"/> ids, the Speaking page opens <see cref="RolePlayCard"/> ids. A
/// <c>ContentItems</c> id opens none of them (30 Nov 2026 incident: plan tasks ended in "HTTP 404").
/// <c>scripts/deploy/verify-pipeline-contract.mjs</c> checks that every route written here exists in the web app.
/// </summary>
public static class StudyPlanRoutes
{
    public const string Recalls = "/recalls";
    public const string RecallWords = "/recalls/words";
    public const string Pronunciation = "/pronunciation";
    private const string Mocks = "/mocks";

    private static readonly Regex ContentLink = new(
        @"^/(reading/paper|listening/paper|listening/player|speaking/roleplay)/([^/]+)$", RegexOptions.Compiled);

    private static string Code(string? subtest) => (subtest ?? string.Empty).Trim().ToLowerInvariant();

    public static string Hub(string? subtest) => Code(subtest) switch
    {
        "reading" => "/reading",
        "listening" => "/listening",
        "writing" => "/writing/practice/library",
        "speaking" => "/speaking",
        "vocabulary" => RecallWords,
        "pronunciation" => Pronunciation,
        "mock" => Mocks,
        _ => "/study-plan",
    };

    public static string Mock(string? subtest) => Code(subtest) switch
    {
        "reading" => "/reading/mocks",
        "listening" => "/listening/mocks",
        "speaking" => "/speaking/mocks",
        "writing" => "/writing/mocks",
        _ => Mocks,
    };

    /// <summary>Only Writing and Speaking have a tutor service; Reading and Listening are marked automatically.</summary>
    public static string ExpertReview(string? subtest) => Code(subtest) switch
    {
        "writing" => "/writing/expert-request",
        "speaking" => "/private-speaking",
        _ => Hub(subtest),
    };

    /// <summary>The page for one piece of content. The id must come from the sub-test's own table (see the class remarks).</summary>
    public static string ContentPage(string? subtest, string contentId) => Code(subtest) switch
    {
        "reading" => $"/reading/paper/{Uri.EscapeDataString(contentId)}",
        "listening" => $"/listening/paper/{Uri.EscapeDataString(contentId)}",
        "speaking" => $"/speaking/roleplay/{Uri.EscapeDataString(contentId)}",
        _ => Hub(subtest),
    };

    /// <summary>Reading / Listening papers this profession is shown and can open: published, visible, own profession.</summary>
    public static IQueryable<ContentPaper> OpenablePapers(LearnerDbContext db, string? professionId)
    {
        var profession = Code(professionId);
        return db.ContentPapers.AsNoTracking()
            .WhereCandidateVisible()
            .Where(p => p.AppliesToAllProfessions || (p.ProfessionId != null && p.ProfessionId.ToLower() == profession));
    }

    /// <summary>Published role-play cards this profession can open (the same rule as the role-play page).</summary>
    public static async Task<List<OpenableRoleCard>> OpenableRoleCardsAsync(
        LearnerDbContext db, string? professionId, CancellationToken ct)
    {
        var rows = await (
                from card in db.RolePlayCards.AsNoTracking()
                join item in db.ContentItems.AsNoTracking() on card.ContentItemId equals item.Id into joined
                from item in joined.DefaultIfEmpty()
                where card.Status == ContentStatus.Published
                orderby card.ScenarioTitle, card.Id
                select new
                {
                    card.Id,
                    card.ContentItemId,
                    card.ScenarioTitle,
                    card.PrimaryCategory,
                    card.SecondaryTagsJson,
                    card.PrepTimeSeconds,
                    card.RolePlayTimeSeconds,
                    card.ProfessionId,
                    HasItem = item != null,
                    ItemProfessionId = item != null ? item.ProfessionId : null,
                })
            .ToListAsync(ct);

        return rows
            .Where(r => LearnerProfessionGuard.CanAccessRolePlayCard(professionId, r.ProfessionId, r.HasItem, r.ItemProfessionId))
            .Select(r => new OpenableRoleCard(
                r.Id,
                r.ContentItemId,
                r.ScenarioTitle,
                r.PrimaryCategory,
                r.SecondaryTagsJson,
                (r.PrepTimeSeconds + r.RolePlayTimeSeconds + 59) / 60))
            .ToList();
    }

    /// <summary>
    /// The link to show for each stored plan item, keyed by item id. Computed on every read and never written back, so a
    /// plan saved with a wrong id (or whose paper was later hidden) always opens a real page.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, StudyPlanLink>> ResolveAsync(
        LearnerDbContext db,
        IReadOnlyCollection<StudyPlanItem> items,
        string? professionId,
        CancellationToken ct)
    {
        var rows = items.Select(item =>
        {
            var stored = !string.IsNullOrWhiteSpace(item.ContentRoute);
            var route = stored ? item.ContentRoute! : DefaultRoute(item);
            var match = ContentLink.Match(route.Split('?', '#')[0]);
            return (item.Id, Stored: stored, Route: route,
                Page: match.Success ? match.Groups[1].Value : null,
                ContentId: match.Success ? Uri.UnescapeDataString(match.Groups[2].Value) : null);
        }).ToList();

        var paperIds = rows.Where(r => r.Page is not null && r.Page != "speaking/roleplay").Select(r => r.ContentId!).Distinct().ToList();
        var papers = paperIds.Count == 0
            ? new HashSet<string>(StringComparer.Ordinal)
            : (await OpenablePapers(db, professionId)
                    .Where(p => paperIds.Contains(p.Id))
                    .Select(p => new { p.Id, p.SubtestCode })
                    .ToListAsync(ct))
                .Select(p => $"{p.SubtestCode}/{p.Id}")
                .ToHashSet(StringComparer.Ordinal);
        // The Listening pages also still serve published legacy ContentItem tasks (ListeningLearnerService).
        var legacyIds = rows
            .Where(r => r.Page is "listening/paper" or "listening/player" && !papers.Contains($"listening/{r.ContentId}"))
            .Select(r => r.ContentId!)
            .Distinct()
            .ToList();
        if (legacyIds.Count > 0)
        {
            var legacy = await db.ContentItems.AsNoTracking()
                .Where(c => legacyIds.Contains(c.Id) && c.SubtestCode == "listening" && c.Status == ContentStatus.Published)
                .Select(c => c.Id)
                .ToListAsync(ct);
            papers.UnionWith(legacy.Select(id => $"listening/{id}"));
        }

        var cards = rows.Any(r => r.Page == "speaking/roleplay")
            ? await OpenableRoleCardsAsync(db, professionId, ct)
            : new List<OpenableRoleCard>();

        return rows.ToDictionary(r => r.Id, r =>
        {
            var retired = Retired(r.Route.Split('?', '#')[0]);
            if (retired is not null) return new StudyPlanLink(retired, false);
            if (r.Page is null) return new StudyPlanLink(r.Route, false);

            var subtest = r.Page.Split('/')[0];
            if (subtest != "speaking")
            {
                return papers.Contains($"{subtest}/{r.ContentId}")
                    ? new StudyPlanLink(r.Route, false)
                    : new StudyPlanLink(Hub(subtest), r.Stored);
            }

            if (cards.Any(c => c.Id == r.ContentId)) return new StudyPlanLink(r.Route, false);
            // Plans built before 30 Nov 2026 stored the card's ContentItem id: the card itself is still the right task.
            var card = cards.FirstOrDefault(c => c.ContentItemId == r.ContentId);
            return card is not null
                ? new StudyPlanLink(ContentPage(subtest, card.Id), false)
                : new StudyPlanLink(Hub(subtest), r.Stored);
        });
    }

    private static string DefaultRoute(StudyPlanItem item)
    {
        if (string.Equals(item.ItemType, "mock", StringComparison.OrdinalIgnoreCase)) return Mocks;
        return string.IsNullOrWhiteSpace(item.ContentId) ? Hub(item.SubtestCode) : ContentPage(item.SubtestCode, item.ContentId);
    }

    /// <summary>Links stored on older plans for pages that never existed.</summary>
    private static string? Retired(string path) => path switch
    {
        "/reading/expert-request" => ExpertReview("reading"),
        "/listening/expert-request" => ExpertReview("listening"),
        "/speaking/expert-request" => ExpertReview("speaking"),
        "/speaking/pronunciation" => Pronunciation,
        "/listening/practice" => Hub("listening"),
        "/mock" => Mocks,
        _ => null,
    };
}
