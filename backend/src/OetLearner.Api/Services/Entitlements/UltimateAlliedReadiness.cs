using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.Entitlements;

/// <summary>One allied discipline's real inventory, found by its own profession key (never a generic allied bank).</summary>
public sealed record UltimateAlliedRow(
    string Id,
    string Label,
    int AccountsRegistered,
    bool CanRegister,
    int WritingPublished,
    int WritingReady,
    int WritingPacks,
    string WritingRuleSource,
    string StoredKeys,
    int SpeakingCards,
    string SpeakingRuleSource,
    int MaterialFolders,
    int MaterialFiles,
    bool MaterialsIsolated,
    string Status,
    IReadOnlyList<string> Missing);

/// <summary>
/// Modified Allied Health readiness (owner clarification 2026-10-16): the umbrella has no generic Writing or Speaking
/// bank. Each allied profession is inspected under its own key in the existing production inventory (Writing tasks,
/// approved grading packs, role-play cards, rulebooks, Materials folders), and only what is genuinely absent for that
/// profession is reported as missing. Read-only; invents and copies nothing.
/// </summary>
public static class UltimateAlliedReadiness
{
    private const int ReadyTarget = 10;
    private const int CardTarget = 10;

    public static async Task<(IReadOnlyList<UltimateAlliedRow> Rows, IReadOnlyList<UltimateReadinessItem> Checks)> RunAsync(
        LearnerDbContext db,
        IRulebookLoader rulebooks,
        WritingCatalogueCompatibilityReport catalogue,
        CancellationToken ct)
    {
        var key = (string? v) => AlliedUmbrellaPolicy.Find(v)?.Id;

        // Writing tasks: the catalogue rows already carry readiness and blocking codes.
        var writingByDiscipline = catalogue.Rows
            .Select(r => (Id: key(r.Profession), Row: r)).Where(x => x.Id is not null)
            .GroupBy(x => x.Id!).ToDictionary(g => g.Key, g => g.Select(x => x.Row).ToList());

        var packs = (await db.WritingAssessmentPackVersions.AsNoTracking()
                .Where(x => x.Status == WritingAssessmentReleaseStatus.Approved && x.CandidateFacing)
                .Select(x => x.Profession).ToListAsync(ct))
            .Select(key).Where(k => k is not null).GroupBy(k => k!).ToDictionary(g => g.Key, g => g.Count());

        var cardIds = await db.RolePlayCards.AsNoTracking()
            .Where(c => c.Status == ContentStatus.Published
                && db.InterlocutorScripts.Any(s => s.RolePlayCardId == c.Id && !s.NeedsOwnerInput))
            .Select(c => c.ProfessionId).ToListAsync(ct);
        var cards = cardIds
            .Select(key).Where(k => k is not null).GroupBy(k => k!).ToDictionary(g => g.Key, g => g.Count());
        var rawCardKeys = cardIds.Where(id => key(id) is not null).GroupBy(id => key(id)!)
            .ToDictionary(g => g.Key, g => g.Select(x => x ?? "").Distinct().ToList());

        var accounts = (await db.Users.AsNoTracking()
                .GroupBy(u => u.ActiveProfessionId).Select(g => new { Id = g.Key, N = g.Count() }).ToListAsync(ct))
            .GroupBy(x => key(x.Id) ?? AlliedUmbrellaPolicy.Normalize(x.Id))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.N));

        var signup = (await db.SignupProfessionCatalog.AsNoTracking().Where(p => p.IsActive).Select(p => p.Id).ToListAsync(ct))
            .Select(key).Where(k => k is not null).ToHashSet();

        var professionRefs = (await db.Professions.AsNoTracking().Select(p => p.Id).ToListAsync(ct))
            .Select(key).Where(k => k is not null).ToHashSet();

        // Materials: published folders tagged to the profession (structured ProfessionId, else folder name), with their subtree.
        var folders = await db.MaterialFolders.AsNoTracking()
            .Where(f => f.Status == ContentStatus.Published)
            .Select(f => new { f.Id, f.ParentFolderId, f.Name, f.ProfessionId }).ToListAsync(ct);
        var filesByFolder = (await db.MaterialFiles.AsNoTracking()
                .Where(f => f.Status == ContentStatus.Published && f.FolderId != null)
                .GroupBy(f => f.FolderId!).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct))
            .ToDictionary(x => x.Key, x => x.N);
        var parent = folders.ToDictionary(f => f.Id, f => f.ParentFolderId);
        string? OwnerDiscipline(string folderId)
        {
            for (var cur = folderId; cur is not null && parent.ContainsKey(cur); cur = parent[cur])
            {
                var f = folders.First(x => x.Id == cur);
                var k = key(f.ProfessionId) ?? key(f.Name);
                if (k is not null) return k;
            }
            return null;
        }
        var folderCount = new Dictionary<string, int>();
        var fileCount = new Dictionary<string, int>();
        foreach (var f in folders)
        {
            var k = OwnerDiscipline(f.Id);
            if (k is null) continue;
            folderCount[k] = folderCount.GetValueOrDefault(k) + 1;
            fileCount[k] = fileCount.GetValueOrDefault(k) + filesByFolder.GetValueOrDefault(f.Id);
        }

        var rows = new List<UltimateAlliedRow>();
        var checks = new List<UltimateReadinessItem>();
        foreach (var d in AlliedUmbrellaPolicy.Disciplines)
        {
            writingByDiscipline.TryGetValue(d.Id, out var wr);
            wr ??= [];
            var ready = wr.Count(r => r.PublishReady);
            var packCount = packs.GetValueOrDefault(d.Id);
            var cardCount = cards.GetValueOrDefault(d.Id);
            var folderN = folderCount.GetValueOrDefault(d.Id);
            var fileN = fileCount.GetValueOrDefault(d.Id);
            var isolated = professionRefs.Contains(d.Id);
            var rawWriting = wr.Select(r => r.Profession).Distinct().ToList();
            var storedKeys = $"Writing tasks stored as [{string.Join(", ", rawWriting)}]; Speaking cards stored as [{string.Join(", ", rawCardKeys.GetValueOrDefault(d.Id) ?? [])}]";
            var writingSource = RuleSource(rulebooks, RuleKind.Writing, d.Id);
            var speakingSource = RuleSource(rulebooks, RuleKind.Speaking, d.Id);

            var missing = new List<string>();
            var thin = new List<string>();
            if (ready == 0) missing.Add(wr.Count == 0 ? "no Writing tasks" : $"{wr.Count} Writing task(s) published but none ready to grade");
            else if (ready < ReadyTarget) thin.Add($"only {ready} Writing task(s) ready");
            if (packCount == 0) missing.Add("no approved Writing grading pack");
            if (cardCount < 2) missing.Add(cardCount == 0 ? "no Speaking role-play cards" : "fewer than 2 Speaking cards");
            else if (cardCount < CardTarget) thin.Add($"only {cardCount} Speaking card(s)");
            if (folderN == 0 || fileN == 0) thin.Add("no profession-specific Materials (shared materials only)");
            else if (!isolated) thin.Add("Materials folder exists but the profession is not in the profession table, so it is not isolated");
            if (!signup.Contains(d.Id)) thin.Add("cannot be chosen at signup");

            var status = missing.Count > 0 ? "FAIL" : thin.Count > 0 ? "WARN" : "PASS";
            rows.Add(new UltimateAlliedRow(
                d.Id, d.Label, accounts.GetValueOrDefault(d.Id), signup.Contains(d.Id),
                wr.Count, ready, packCount, writingSource, storedKeys, cardCount, speakingSource,
                folderN, fileN, isolated, status, [.. missing, .. thin]));

            checks.Add(new($"{d.Id}_writing", $"{d.Label} Writing",
                ready == 0 || packCount == 0 ? "FAIL" : ready < ReadyTarget ? "WARN" : "PASS",
                $"{wr.Count} published, {ready} ready to grade; approved grading packs: {packCount}; rule source: {writingSource}."));
            checks.Add(new($"{d.Id}_speaking", $"{d.Label} Speaking",
                cardCount < 2 ? "FAIL" : cardCount < CardTarget ? "WARN" : "PASS",
                $"{cardCount} published cards with a ready interlocutor script; rule source: {speakingSource}."));
            checks.Add(new($"{d.Id}_materials", $"{d.Label} materials",
                folderN > 0 && fileN > 0 && isolated ? "PASS" : "WARN",
                $"{folderN} profession folder(s), {fileN} published file(s); {(isolated ? "isolated by profession" : "profession not in the profession table")}."));
        }

        var umbrella = accounts.GetValueOrDefault("otheralliedhealth");
        checks.Add(new("umbrella_accounts", "Accounts registered only as the Modified Allied Health umbrella",
            umbrella == 0 ? "PASS" : "WARN",
            umbrella == 0
                ? "None: every allied account names its actual profession."
                : $"{umbrella} account(s) hold only the umbrella profession, so no Writing or Speaking content can route for them; they must confirm their actual profession (Sami asks; no Medicine fallback)."));

        var trackBad = AlliedUmbrellaPolicy.Disciplines
            .Where(d => !string.Equals(PrivateSpeakingService.ProfessionIdForTrack(d.Track), d.Id, StringComparison.Ordinal))
            .Select(d => d.Label).ToList();
        checks.Add(new("allied_tracks", "Private Speaking tracks show the actual allied profession",
            trackBad.Count == 0 ? "PASS" : "FAIL",
            trackBad.Count == 0
                ? $"{AlliedUmbrellaPolicy.Disciplines.Count} allied tracks, each mapped to its own card bank; the tutor sees the track."
                : $"No track mapping for: {string.Join(", ", trackBad)}."));

        return (rows, checks);
    }

    /// <summary>"own book (N rules, M profession-specific)" or "shared Modified Allied framework (N rules)" when the
    /// loader falls back to the umbrella book, or "none".</summary>
    private static string RuleSource(IRulebookLoader loader, RuleKind kind, string disciplineId)
    {
        if (!RulebookProfessionParser.TryParse(disciplineId, out var profession)) return "no rulebook profession";
        try
        {
            var book = loader.Load(kind, profession);
            var specific = book.Rules.Count(r => r.Section.Contains("-specific", StringComparison.OrdinalIgnoreCase));
            return book.Profession == profession
                ? $"own book ({book.Rules.Count} rules, {specific} profession-specific)"
                : $"shared Modified Allied framework ({book.Rules.Count} rules, no profession-specific rules)";
        }
        catch (RulebookNotFoundException)
        {
            return "none";
        }
    }
}
