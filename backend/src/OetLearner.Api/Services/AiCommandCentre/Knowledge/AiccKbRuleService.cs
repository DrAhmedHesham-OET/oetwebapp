using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Knowledge;

/// <summary>
/// Rule class register (spec section 06): every rule is OFFICIAL_CRITERION, HOUSE_STYLE or UNVERIFIED. A new classification is a DRAFT; only a Super
/// Admin activates it, with a recorded golden-set run reference. Only an ACTIVE official or house-style rule can govern production; an UNVERIFIED
/// rule never does. House style is a model-answer preference and never a candidate penalty. Suggestions read the existing rulebook rows read-only and are
/// never activated automatically.
/// </summary>
public interface IAiccKbRuleService
{
    Task<IReadOnlyList<AiccKbRuleView>> ListAsync(AiccKbRuleQuery query, CancellationToken ct);
    Task<AiccKbRuleView> GetAsync(string id, CancellationToken ct);
    Task<AiccKbRuleView> CreateAsync(AiccKbRuleInput input, AiccActor actor, CancellationToken ct);
    Task<AiccKbRuleView> UpdateAsync(string id, AiccKbRuleInput input, AiccActor actor, CancellationToken ct);
    Task<AiccKbRuleView> DiscardAsync(string id, string reason, AiccActor actor, CancellationToken ct);
    Task<AiccKbRuleDiff> DiffAsync(string id, CancellationToken ct);
    Task<AiccKbRuleView> ActivateAsync(string id, string goldenSetRunRef, string reason, AiccActor actor, CancellationToken ct);
    Task<AiccKbGoverningReport> ProductionGoverningAsync(string? skill, string? profession, CancellationToken ct);
    Task<AiccKbRuleImportResult> ImportSuggestionsAsync(string skill, string? profession, bool dryRun, AiccActor actor, CancellationToken ct);
}

public sealed class AiccKbRuleService(LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit, IRulebookLoader rulebooks) : IAiccKbRuleService
{
    private const string EntityKind = "rule_classification";
    private const int MaxKeyChars = 64;

    private sealed record Clean(string RuleId, string Skill, string? Profession, string Class, string? Title, string Rationale, string? SourceReference);

    // ── Reading ─────────────────────────────────────────────────────────────

    private static AiccKbRuleBody? ReadBody(string json) => JsonSupport.Deserialize<AiccKbRuleBody?>(json, null);

    private static string ProfessionKey(string? profession)
        => string.IsNullOrWhiteSpace(profession) ? "all" : profession.Trim().ToLowerInvariant().Replace(" ", "").Replace("-", "");

    private static string RuleKey(string skill, string? profession, string ruleId) => $"{skill}.{ProfessionKey(profession)}.{ruleId}";

    private static AiccKbRuleView ToView(AiccDocument row, AiccKbRuleBody b)
    {
        var status = row.Status ?? AiccKbRuleStatuses.Draft;
        return new AiccKbRuleView(row.Id, row.RefId ?? "", b.RuleId, b.Skill, b.Profession, b.Class, b.Title, b.Rationale, b.SourceReference, status, b.Origin,
            b.SuggestedAuthority, b.GoldenSetRunRef, b.ActivatedByName ?? b.ActivatedBy, b.ActivatedAt, AiccKbRuleClasses.IsGoverning(b.Class, status),
            AiccKbRuleClasses.CandidateEffect(b.Class), row.CreatedBy, row.CreatedAt, row.UpdatedAt);
    }

    private async Task<List<(AiccDocument Row, AiccKbRuleBody Body)>> LoadAllAsync(CancellationToken ct)
    {
        var rows = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccDocumentKinds.RuleClassification).ToListAsync(ct);
        var list = new List<(AiccDocument Row, AiccKbRuleBody Body)>();
        foreach (var row in rows)
        {
            var body = ReadBody(row.BodyJson);
            if (body is not null) list.Add((row, body));
        }

        return list;
    }

    private static bool Matches(AiccKbRuleBody b, string? skill, string? profession)
    {
        if (!string.IsNullOrWhiteSpace(skill) && !string.Equals(b.Skill, skill.Trim(), StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrWhiteSpace(profession))
        {
            var wanted = profession.Trim();
            var mine = string.IsNullOrWhiteSpace(b.Profession) ? "all" : b.Profession;
            if (!string.Equals(mine, wanted, StringComparison.OrdinalIgnoreCase)) return false;
        }

        return true;
    }

    public async Task<IReadOnlyList<AiccKbRuleView>> ListAsync(AiccKbRuleQuery query, CancellationToken ct)
    {
        var all = await LoadAllAsync(ct);
        var search = query.Search?.Trim();
        var result = new List<(AiccDocument Row, AiccKbRuleBody Body)>();
        foreach (var item in all)
        {
            if (!Matches(item.Body, query.Skill, query.Profession)) continue;
            if (!string.IsNullOrWhiteSpace(query.Class) && !string.Equals(item.Body.Class, query.Class.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrWhiteSpace(query.Status) && !string.Equals(item.Row.Status, query.Status.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrEmpty(search)
                && !item.Body.RuleId.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !(item.Body.Title ?? "").Contains(search, StringComparison.OrdinalIgnoreCase)
                && !item.Body.Rationale.Contains(search, StringComparison.OrdinalIgnoreCase)) continue;
            result.Add(item);
        }

        var take = Math.Clamp(query.Take <= 0 ? 100 : query.Take, 1, Tunables.AiccKbSearchMaxResults.Value);
        return result.OrderBy(x => x.Body.Skill).ThenBy(x => x.Body.Profession).ThenBy(x => x.Body.RuleId, StringComparer.OrdinalIgnoreCase)
            .Take(take).Select(x => ToView(x.Row, x.Body)).ToList();
    }

    public async Task<AiccKbRuleView> GetAsync(string id, CancellationToken ct)
    {
        var row = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccDocumentKinds.RuleClassification, ct)
                  ?? throw ApiException.NotFound("aicc_kb_rule_not_found", "That rule classification does not exist.");
        var body = ReadBody(row.BodyJson) ?? throw ApiException.Conflict("aicc_kb_rule_unreadable", "That rule classification could not be read.");
        return ToView(row, body);
    }

    // ── Draft, edit, discard ────────────────────────────────────────────────

    private static void RequireEdit(AiccActor actor)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Changing rule classifications needs the Content Editor role.");
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Clean Validate(AiccKbRuleInput input)
    {
        var ruleId = Blank(input.RuleId);
        var skill = Blank(input.Skill)?.ToLowerInvariant();
        var profession = Blank(input.Profession);
        var ruleClass = Blank(input.Class)?.ToUpperInvariant();
        var title = Blank(input.Title);
        var rationale = Blank(input.Rationale);
        var source = Blank(input.SourceReference);

        var problems = new List<ApiFieldError>();
        if (ruleId is null || ruleId.Length > 40) problems.Add(new ApiFieldError("ruleId", "invalid", "A rule id of 1 to 40 characters is required."));
        if (skill is null || !AiccKbSkills.All.Contains(skill, StringComparer.Ordinal))
            problems.Add(new ApiFieldError("skill", "invalid", $"The skill must be one of: {string.Join(", ", AiccKbSkills.All)}."));
        if ((profession?.Length ?? 0) > 32) problems.Add(new ApiFieldError("profession", "too_long", "At most 32 characters."));
        if (!AiccKbRuleClasses.IsKnown(ruleClass)) problems.Add(new ApiFieldError("class", "invalid", $"The class must be one of: {string.Join(", ", AiccKbRuleClasses.All)}."));
        if ((title?.Length ?? 0) > 200) problems.Add(new ApiFieldError("title", "too_long", "At most 200 characters."));
        if (rationale is null || rationale.Length < 3 || rationale.Length > 2000) problems.Add(new ApiFieldError("rationale", "invalid", "A rationale of 3 to 2000 characters is required."));
        if ((source?.Length ?? 0) > 512) problems.Add(new ApiFieldError("sourceReference", "too_long", "At most 512 characters."));
        if (problems.Count == 0 && RuleKey(skill!, profession, ruleId!).Length > MaxKeyChars)
            problems.Add(new ApiFieldError("ruleId", "too_long", "The skill, profession and rule id together are too long (64 characters in all)."));
        if (problems.Count > 0) throw ApiException.Validation("aicc_kb_rule_invalid", "The rule classification is not valid.", problems);
        return new Clean(ruleId!, skill!, profession, ruleClass!, title, rationale!, source);
    }

    private static AiccKbRuleBody NewBody(Clean c, string origin, string? suggestedAuthority)
        => new(c.RuleId, c.Skill, c.Profession, c.Class, c.Title, c.Rationale, c.SourceReference, origin, suggestedAuthority, null, null, null, null, null, null);

    public async Task<AiccKbRuleView> CreateAsync(AiccKbRuleInput input, AiccActor actor, CancellationToken ct)
    {
        RequireEdit(actor);
        var clean = Validate(input);
        var key = RuleKey(clean.Skill, clean.Profession, clean.RuleId);

        return await tx.RunAsync(async () =>
        {
            var open = await db.AiccDocuments.AsNoTracking()
                .AnyAsync(d => d.Kind == AiccDocumentKinds.RuleClassification && d.RefId == key && d.Status == AiccKbRuleStatuses.Draft, ct);
            if (open) throw ApiException.Conflict("aicc_kb_rule_draft_exists", "A draft classification for this rule already exists. Edit it, or discard it first.");

            var now = AiccHash.NowMicros();
            var row = new AiccDocument
            {
                Id = Guid.NewGuid().ToString("N"), Kind = AiccDocumentKinds.RuleClassification, RefId = key, Status = AiccKbRuleStatuses.Draft,
                BodyJson = JsonSupport.Serialize(NewBody(clean, "manual", null)), CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
            };
            db.AiccDocuments.Add(row);
            await audit.AppendAsync(actor, "knowledge.rule_drafted", EntityKind, row.Id, null, new { key, clean.Class, status = AiccKbRuleStatuses.Draft }, null, ct);
            await db.SaveChangesAsync(ct);
            return ToView(row, NewBody(clean, "manual", null));
        }, ct);
    }

    public async Task<AiccKbRuleView> UpdateAsync(string id, AiccKbRuleInput input, AiccActor actor, CancellationToken ct)
    {
        RequireEdit(actor);
        var clean = Validate(input);

        return await tx.RunAsync(async () =>
        {
            var row = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccDocumentKinds.RuleClassification, ct)
                      ?? throw ApiException.NotFound("aicc_kb_rule_not_found", "That rule classification does not exist.");
            var body = ReadBody(row.BodyJson) ?? throw ApiException.Conflict("aicc_kb_rule_unreadable", "That rule classification could not be read.");
            if (row.Status != AiccKbRuleStatuses.Draft)
                throw ApiException.Conflict("aicc_kb_rule_not_draft", $"Only a draft can be edited; this one is {row.Status}. Create a new draft to change an active classification.");
            if (RuleKey(clean.Skill, clean.Profession, clean.RuleId) != row.RefId)
                throw ApiException.Validation("aicc_kb_rule_key_fixed", "The rule id, skill and profession of a draft cannot change. Discard it and create a new draft.");

            var updated = body with { Class = clean.Class, Title = clean.Title, Rationale = clean.Rationale, SourceReference = clean.SourceReference };
            row.BodyJson = JsonSupport.Serialize(updated);
            row.UpdatedAt = AiccHash.NowMicros();
            await audit.AppendAsync(actor, "knowledge.rule_revised", EntityKind, row.Id, new { body.Class }, new { updated.Class }, null, ct);
            await db.SaveChangesAsync(ct);
            return ToView(row, updated);
        }, ct);
    }

    public async Task<AiccKbRuleView> DiscardAsync(string id, string reason, AiccActor actor, CancellationToken ct)
    {
        RequireEdit(actor);
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3 || reason.Length > 1000)
            throw ApiException.Validation("aicc_reason_required", "A reason of 3 to 1000 characters is required to discard a draft.");

        return await tx.RunAsync(async () =>
        {
            var row = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccDocumentKinds.RuleClassification, ct)
                      ?? throw ApiException.NotFound("aicc_kb_rule_not_found", "That rule classification does not exist.");
            var body = ReadBody(row.BodyJson) ?? throw ApiException.Conflict("aicc_kb_rule_unreadable", "That rule classification could not be read.");
            if (row.Status != AiccKbRuleStatuses.Draft)
                throw ApiException.Conflict("aicc_kb_rule_not_draft", $"Only a draft can be discarded; this one is {row.Status}.");

            var updated = body with { DiscardedReason = reason.Trim() };
            row.Status = AiccKbRuleStatuses.Discarded;
            row.BodyJson = JsonSupport.Serialize(updated);
            row.UpdatedAt = AiccHash.NowMicros();
            await audit.AppendAsync(actor, "knowledge.rule_discarded", EntityKind, row.Id, new { status = AiccKbRuleStatuses.Draft }, new { status = AiccKbRuleStatuses.Discarded }, reason.Trim(), ct);
            await db.SaveChangesAsync(ct);
            return ToView(row, updated);
        }, ct);
    }

    // ── Diff and activation ─────────────────────────────────────────────────

    private static List<AiccKbRuleFieldChange> Changes(AiccKbRuleBody? current, AiccKbRuleBody proposed)
    {
        var changes = new List<AiccKbRuleFieldChange>();
        void Add(string field, string? before, string? after)
        {
            if (!string.Equals(before ?? "", after ?? "", StringComparison.Ordinal)) changes.Add(new AiccKbRuleFieldChange(field, before, after));
        }

        Add("Class", current?.Class, proposed.Class);
        Add("Title", current?.Title, proposed.Title);
        Add("Rationale", current?.Rationale, proposed.Rationale);
        Add("Source reference", current?.SourceReference, proposed.SourceReference);
        return changes;
    }

    public async Task<AiccKbRuleDiff> DiffAsync(string id, CancellationToken ct)
    {
        var row = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccDocumentKinds.RuleClassification, ct)
                  ?? throw ApiException.NotFound("aicc_kb_rule_not_found", "That rule classification does not exist.");
        var body = ReadBody(row.BodyJson) ?? throw ApiException.Conflict("aicc_kb_rule_unreadable", "That rule classification could not be read.");
        var activeRow = await db.AiccDocuments.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Kind == AiccDocumentKinds.RuleClassification && d.RefId == row.RefId && d.Status == AiccKbRuleStatuses.Active && d.Id != row.Id, ct);
        var activeBody = activeRow is null ? null : ReadBody(activeRow.BodyJson);
        return new AiccKbRuleDiff(ToView(row, body), activeRow is null || activeBody is null ? null : ToView(activeRow, activeBody), Changes(activeBody, body));
    }

    public async Task<AiccKbRuleView> ActivateAsync(string id, string goldenSetRunRef, string reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can activate a rule classification.");
        var golden = Blank(goldenSetRunRef);
        if (golden is null || golden.Length < 3 || golden.Length > 128)
            throw ApiException.Validation("aicc_kb_golden_run_required", "Activation needs the reference of a golden-set evaluation run (3 to 128 characters), recorded so the change is traceable to a test.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3 || reason.Length > 1000)
            throw ApiException.Validation("aicc_reason_required", "A reason of 3 to 1000 characters is required to activate a classification.");

        return await tx.RunAsync(async () =>
        {
            var row = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccDocumentKinds.RuleClassification, ct)
                      ?? throw ApiException.NotFound("aicc_kb_rule_not_found", "That rule classification does not exist.");
            var body = ReadBody(row.BodyJson) ?? throw ApiException.Conflict("aicc_kb_rule_unreadable", "That rule classification could not be read.");
            if (row.Status != AiccKbRuleStatuses.Draft)
                throw ApiException.Conflict("aicc_kb_rule_not_draft", $"Only a draft can be activated; this one is {row.Status}.");
            if (body.Class == AiccKbRuleClasses.OfficialCriterion && string.IsNullOrWhiteSpace(body.SourceReference))
                throw ApiException.Conflict("aicc_kb_official_source_required", "An OFFICIAL_CRITERION rule needs a documented source reference before it can be activated.");

            var now = AiccHash.NowMicros();
            var currentlyActive = await db.AiccDocuments.Where(d => d.Kind == AiccDocumentKinds.RuleClassification && d.RefId == row.RefId && d.Status == AiccKbRuleStatuses.Active).ToListAsync(ct);
            string? previousClass = null;
            foreach (var old in currentlyActive)
            {
                var oldBody = ReadBody(old.BodyJson);
                previousClass = oldBody?.Class;
                old.Status = AiccKbRuleStatuses.Superseded;
                if (oldBody is not null) old.BodyJson = JsonSupport.Serialize(oldBody with { SupersededAt = now });
                old.UpdatedAt = now;
            }

            var updated = body with { GoldenSetRunRef = golden, ActivatedBy = actor.Id, ActivatedByName = actor.Name, ActivatedAt = now };
            row.Status = AiccKbRuleStatuses.Active;
            row.BodyJson = JsonSupport.Serialize(updated);
            row.UpdatedAt = now;
            await audit.AppendAsync(actor, "knowledge.rule_activated", EntityKind, row.Id, new { previousClass, superseded = currentlyActive.Count },
                new { key = row.RefId, body.Class, goldenSetRunRef = golden, governing = AiccKbRuleClasses.IsGoverning(body.Class, AiccKbRuleStatuses.Active) }, reason.Trim(), ct);
            await db.SaveChangesAsync(ct);
            return ToView(row, updated);
        }, ct);
    }

    // ── What governs production ─────────────────────────────────────────────

    public async Task<AiccKbGoverningReport> ProductionGoverningAsync(string? skill, string? profession, CancellationToken ct)
    {
        var all = (await LoadAllAsync(ct)).Where(x => Matches(x.Body, skill, profession)).ToList();
        var governing = all.Where(x => AiccKbRuleClasses.IsGoverning(x.Body.Class, x.Row.Status ?? "")).ToList();
        var unverified = all.Count(x => x.Row.Status == AiccKbRuleStatuses.Active && x.Body.Class == AiccKbRuleClasses.Unverified);
        var drafts = all.Count(x => x.Row.Status == AiccKbRuleStatuses.Draft);
        var views = governing.OrderBy(x => x.Body.Skill).ThenBy(x => x.Body.Profession).ThenBy(x => x.Body.RuleId, StringComparer.OrdinalIgnoreCase)
            .Select(x => ToView(x.Row, x.Body)).ToList();
        return new AiccKbGoverningReport(views, unverified, drafts,
            "Only active OFFICIAL_CRITERION and HOUSE_STYLE classifications are listed. UNVERIFIED rules and drafts never govern production. HOUSE_STYLE is a model-answer generation preference: it never becomes a candidate penalty by itself.");
    }

    // ── Suggestions from the existing rulebooks (read-only) ─────────────────

    private static string? AuthorityOf(OetRule rule, RuleKind kind)
    {
        if (rule.Params is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty("authority", out var a) && a.ValueKind == JsonValueKind.String)
            return a.GetString();
        if (kind == RuleKind.Writing && WritingRuleProvenance.TryGet(rule.CheckId, out var provenance)) return provenance.Tag;
        return null;
    }

    private static string? SourceOf(OetRule rule)
    {
        if (rule.Params is not { ValueKind: JsonValueKind.Object } p) return null;
        if (p.TryGetProperty("sourceRefs", out var refs) && refs.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in refs.EnumerateArray())
                if (r.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(r.GetString())) return r.GetString();
        }

        return p.TryGetProperty("evidence", out var ev) && ev.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(ev.GetString()) ? ev.GetString() : null;
    }

    public async Task<AiccKbRuleImportResult> ImportSuggestionsAsync(string skill, string? profession, bool dryRun, AiccActor actor, CancellationToken ct)
    {
        RequireEdit(actor);
        var normalisedSkill = (skill ?? "").Trim().ToLowerInvariant();
        if (!AiccSkills.All.Contains(normalisedSkill, StringComparer.Ordinal))
            throw ApiException.Validation("aicc_kb_rule_skill", "Choose writing, speaking, reading or listening: those are the skills that have a rulebook.");
        if (string.IsNullOrWhiteSpace(profession))
            throw ApiException.Validation("aicc_kb_rule_profession", "Choose the profession whose rulebook should be read (for example Medicine).");

        var (kind, parsedProfession) = AiccGrounding.For(normalisedSkill, profession);
        OetRulebook book;
        try
        {
            book = rulebooks.Load(kind, parsedProfession);
        }
        catch (RulebookNotFoundException)
        {
            throw ApiException.Conflict("aicc_kb_no_rulebook", $"There is no {normalisedSkill} rulebook for {parsedProfession}, so nothing can be suggested.");
        }

        var professionText = parsedProfession.ToString();
        var prefix = $"{normalisedSkill}.{ProfessionKey(professionText)}.";
        var existing = (await db.AiccDocuments.AsNoTracking()
                .Where(d => d.Kind == AiccDocumentKinds.RuleClassification && d.RefId != null && d.RefId.StartsWith(prefix) && d.Status != AiccKbRuleStatuses.Discarded)
                .Select(d => d.RefId!).ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);

        var limit = Tunables.AiccKbRuleImportMaxRows.Value;
        var byClass = new Dictionary<string, int> { [AiccKbRuleClasses.OfficialCriterion] = 0, [AiccKbRuleClasses.HouseStyle] = 0, [AiccKbRuleClasses.Unverified] = 0 };
        var planned = new List<(string Key, AiccKbRuleBody Body)>();
        var already = 0;
        var skippedByLimit = 0;
        foreach (var rule in book.Rules)
        {
            if (string.IsNullOrWhiteSpace(rule.Id) || rule.Id.Length > 40) continue;
            var key = RuleKey(normalisedSkill, professionText, rule.Id);
            if (key.Length > MaxKeyChars) continue;
            if (existing.Contains(key))
            {
                already++;
                continue;
            }

            if (planned.Count >= limit)
            {
                skippedByLimit++;
                continue;
            }

            var authority = AuthorityOf(rule, kind);
            var suggested = AiccKbRuleClasses.FromAuthority(authority);
            byClass[suggested]++;
            var rationale = $"Suggested from the {normalisedSkill} rulebook {book.Version} ({professionText}). Authority tag in the rulebook: {authority ?? "none"}. A person must confirm the class before it is activated.";
            var title = string.IsNullOrWhiteSpace(rule.Title) ? null : (rule.Title.Length <= 200 ? rule.Title : rule.Title[..200]);
            var source = SourceOf(rule);
            planned.Add((key, new AiccKbRuleBody(rule.Id, normalisedSkill, professionText, suggested, title, rationale, source is { Length: > 512 } ? source[..512] : source,
                "suggested_from_rulebook", authority, null, null, null, null, null, null)));
        }

        var created = 0;
        var sample = new List<AiccKbRuleView>();
        if (!dryRun && planned.Count > 0)
        {
            await tx.RunAsync(async () =>
            {
                var now = AiccHash.NowMicros();
                foreach (var (key, body) in planned)
                {
                    var row = new AiccDocument
                    {
                        Id = Guid.NewGuid().ToString("N"), Kind = AiccDocumentKinds.RuleClassification, RefId = key, Status = AiccKbRuleStatuses.Draft,
                        BodyJson = JsonSupport.Serialize(body), CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
                    };
                    db.AiccDocuments.Add(row);
                    if (sample.Count < 10) sample.Add(ToView(row, body));
                    created++;
                }

                await audit.AppendAsync(actor, "knowledge.rules_imported", EntityKind, prefix.TrimEnd('.'), null,
                    new { skill = normalisedSkill, profession = professionText, rulebook = book.Version, created, byClass, status = AiccKbRuleStatuses.Draft }, "Suggestions only: every row is a draft and nothing was activated.", ct);
                await db.SaveChangesAsync(ct);
            }, ct);
        }
        else
        {
            // A dry run builds throw-away views so the screen can show what would be created; nothing is written.
            var preview = DateTimeOffset.UtcNow;
            foreach (var (key, body) in planned.Take(10))
            {
                var ghost = new AiccDocument { Id = "preview", Kind = AiccDocumentKinds.RuleClassification, RefId = key, Status = AiccKbRuleStatuses.Draft, BodyJson = "{}", CreatedBy = actor.Id, CreatedAt = preview, UpdatedAt = preview };
                sample.Add(ToView(ghost, body));
            }
        }

        return new AiccKbRuleImportResult(dryRun, normalisedSkill, professionText, book.Version, book.Rules.Count, dryRun ? planned.Count : created, already, skippedByLimit, byClass, sample);
    }
}
