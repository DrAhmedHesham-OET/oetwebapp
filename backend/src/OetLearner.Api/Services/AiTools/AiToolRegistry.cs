using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiTools;

/// <summary>
/// Resolves the set of tools a feature is allowed to call. Deny-by-default:
/// the absence of an active <see cref="AiFeatureToolGrant"/> row + active
/// <see cref="AiTool"/> row means the feature gets an empty list, and the
/// model is never informed the tool exists.
///
/// The catalog is also seeded by the registry on first read (idempotent —
/// inserts only missing rows from the static <c>BuiltInToolDefinitions</c>
/// produced by the registered <c>IAiToolExecutor</c> instances).
/// </summary>
public interface IAiToolRegistry
{
    Task<IReadOnlyList<AiToolDefinition>> ResolveForFeatureAsync(string featureCode, CancellationToken ct);

    bool IsKnownToolCode(string toolCode);

    /// <summary>Drops the cached grant lookup for a feature. Called by the
    /// admin endpoints after a grant mutation.</summary>
    void InvalidateFeature(string featureCode);

    /// <summary>Idempotent seed: inserts a row for every registered
    /// <see cref="IAiToolExecutor"/> if not already present, and updates
    /// the description/schema/category of existing rows.</summary>
    Task SeedCatalogAsync(CancellationToken ct);
}

public sealed class AiToolRegistry : IAiToolRegistry
{
    private readonly IServiceProvider _sp;
    private readonly IMemoryCache _cache;
    private readonly IOptionsMonitor<AiToolOptions> _options;
    private readonly ILogger<AiToolRegistry> _logger;
    private readonly IReadOnlyDictionary<string, IAiToolExecutor> _executors;

    public AiToolRegistry(
        IServiceProvider sp,
        IMemoryCache cache,
        IOptionsMonitor<AiToolOptions> options,
        ILogger<AiToolRegistry> logger,
        IEnumerable<IAiToolExecutor> executors)
    {
        _sp = sp;
        _cache = cache;
        _options = options;
        _logger = logger;
        _executors = executors.ToDictionary(e => e.Code, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Feature codes that a learner can reach. Grants for these are additionally
    /// filtered through <see cref="LearnerSafeToolCodes"/> in code, so a stray or
    /// mistaken <c>AiFeatureToolGrant</c> row cannot hand a learner a privileged
    /// developer tool (<c>run_command</c>, <c>deploy</c>, <c>write_file</c>, ...).
    ///
    /// The tool categories (Read / Write / ExternalNetwork) deliberately do not
    /// encode privilege: <c>save_user_note</c> and <c>write_file</c> are both
    /// Write. So the boundary has to be an explicit allowlist, not a category test.
    /// </summary>
    private static readonly HashSet<string> LearnerFacingFeatureCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        AiFeatureCodes.AiAssistantLearner,
        AiFeatureCodes.CompanionChat,
        AiFeatureCodes.CompanionRetrieval,
        AiFeatureCodes.CompanionAction,
    };

    /// <summary>
    /// The only tools a learner-facing feature may ever call. Adding to this set
    /// is a deliberate security decision, and is locked by
    /// <c>CompanionLearnerToolBoundaryTests</c>.
    /// </summary>
    private static readonly HashSet<string> LearnerSafeToolCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "lookup_rulebook_rule",
        "lookup_vocabulary_term",
        "get_user_recent_attempts",
        "search_recall_set",
        "save_user_note",
        "bookmark_recall_term",
        "fetch_dictionary_definition",

        // AI Learning Companion action layer (S1.5). Every one of these resolves
        // its target server-side and re-checks entitlement at execution time.
        "companion_find_destination",
        "companion_open_destination",
        "companion_continue_last_activity",
        "companion_show_allowance",
        "companion_add_plan_item",

        // Study-plan tools (WU10): read, preview, and create from chat.
        "companion_get_study_plan",
        "companion_preview_study_plan",
        "companion_create_study_plan",

        // SAMI Wave 1 memory/planning tools: confirm-gated score import, availability,
        // journeys, next-best-action, evidence-only mistake drills, score-change explanation.
        "companion_record_scores",
        "companion_confirm_scores",
        "companion_set_availability",
        "companion_start_journey",
        "companion_next_best_action",
        "companion_train_mistakes",
        "companion_request_handoff",
        "companion_upgrade",
        "companion_why_score_change",
        "companion_weekly_report",

        // Live package catalogue (names, section headings, prices, validity, what is included).
        // Strictly read-only over public catalogue data: ACTIVE, VISIBLE, non-draft plans and ACTIVE
        // ai_package add-ons, with the admin copy overlay. It reads only the caller's own parent-course
        // eligibility, to decide whether the discounted TutorBook add-on may be listed.
        "companion_catalog",

        // The canonical brand profile (D-016): the approved facts about OET with Dr Ahmed Hesham, read-only public
        // brand information with no argument that can reach another learner's data.
        "companion_brand_profile",

        // F-045/F-070 Learning Fingerprint: read-only analysis of the learner's OWN
        // graded Reading answers (confidence vs accuracy, answer changing, pace against
        // their own median, distractor pattern). It resolves nothing outside the
        // caller's own rows and reveals no question content.
        "companion_learning_fingerprint",

        // F-088 pronunciation evidence: read-only over the learner's OWN per-phoneme scores as
        // measured by the dedicated pronunciation service, plus the route into that service. It
        // analyses no audio and derives nothing from a transcript — the G02 boundary.
        "companion_pronunciation_evidence",

        // F-030 companion-led diagnostic intake: read-only over the learner's OWN
        // recorded diagnostic sessions; resolves links through the destination registry.
        "companion_diagnostic_status",
        "companion_set_reminder",
        "companion_report_answer",

        // SAMI query bank 158/159/173: durable teaching-preference save and reset from
        // chat. Touches only the learner's own CompanionPreference row.
        "companion_set_preference",
    };

    /// <summary>
    /// Owner directive 2026-09-10: the admin AI Assistant carries no
    /// project-write capability of any kind -- it may inspect the codebase
    /// (read_file, search_codebase, retrieve_codebase, list_directory,
    /// query_database, web_search) but never write files, run commands,
    /// touch git, or deploy. Mirrors SafetyGuard.MutationToolCodes, which
    /// already hard-denies these four tool codes at execution time for this
    /// feature (including git_operations' read subcommands -- git_operations
    /// is gated on toolCode alone, before the operation arg is even parsed,
    /// so status/diff/log/branch are blocked too, not just commit). This
    /// registry-level filter additionally keeps them out of the tool list
    /// the model is even offered, so a call is never attempted only to be
    /// refused a turn later. Enforced here (whatever AiFeatureToolGrant rows
    /// say) exactly like <see cref="LearnerSafeToolCodes"/> is enforced for
    /// learner features.
    /// </summary>
    private static readonly HashSet<string> AdminAssistantDeniedToolCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "write_file",
        "run_command",
        "git_operations",
        "deploy",
    };

    /// <summary>True when the feature code is reachable by a learner.</summary>
    public static bool IsLearnerFacingFeature(string featureCode) =>
        LearnerFacingFeatureCodes.Contains(featureCode);

    /// <summary>True when the tool is safe to expose to a learner-facing feature.</summary>
    public static bool IsLearnerSafeTool(string toolCode) =>
        LearnerSafeToolCodes.Contains(toolCode);

    public bool IsKnownToolCode(string toolCode) =>
        _executors.ContainsKey(toolCode);

    public void InvalidateFeature(string featureCode) =>
        _cache.Remove(GrantCacheKey(featureCode));

    public async Task<IReadOnlyList<AiToolDefinition>> ResolveForFeatureAsync(string featureCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(featureCode)) return Array.Empty<AiToolDefinition>();

        var key = GrantCacheKey(featureCode);
        if (_cache.TryGetValue<IReadOnlyList<AiToolDefinition>>(key, out var cached) && cached is not null)
            return cached;

        await using var scope = _sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var rows = await (from g in db.AiFeatureToolGrants
                          join t in db.AiTools on g.ToolCode equals t.Code
                          where g.FeatureCode == featureCode
                                && g.IsActive
                                && t.IsActive
                          select new { t.Code, t.Name, t.Description, t.Category, t.JsonSchemaArgs })
                  .AsNoTracking()
                  .ToListAsync(ct);

        var permitted = rows.Where(r => _executors.ContainsKey(r.Code)); // tool must still be in the assembly

        // Defence in depth: a learner-facing feature may only ever resolve tools on
        // the static allowlist, whatever the grant table says. Deny-by-default in
        // the data model is necessary but not sufficient — one mistaken admin grant
        // row would otherwise expose a developer tool to every learner.
        if (LearnerFacingFeatureCodes.Contains(featureCode))
        {
            var blocked = rows
                .Where(r => !LearnerSafeToolCodes.Contains(r.Code))
                .Select(r => r.Code)
                .ToList();

            if (blocked.Count > 0)
            {
                _logger.LogError(
                    "Blocked {Count} non-learner-safe tool grant(s) for learner-facing feature {FeatureCode}: {Tools}. " +
                    "This indicates a misconfigured AiFeatureToolGrant row and should be investigated.",
                    blocked.Count, featureCode, string.Join(", ", blocked));
            }

            permitted = permitted.Where(r => LearnerSafeToolCodes.Contains(r.Code));
        }

        if (string.Equals(featureCode, AiFeatureCodes.AiAssistantAdmin, StringComparison.OrdinalIgnoreCase))
        {
            permitted = permitted.Where(r => !AdminAssistantDeniedToolCodes.Contains(r.Code));
        }

        // The query has no ORDER BY, and the tools block opens every tool-using prompt prefix: a stable order keeps it byte-identical across processes and reloads.
        var defs = permitted
            .OrderBy(r => r.Code, StringComparer.Ordinal)
            .Select(r => new AiToolDefinition(r.Code, r.Name, r.Description, r.Category, r.JsonSchemaArgs))
            .ToList()
            .AsReadOnly();

        var ttl = TimeSpan.FromSeconds(Math.Max(1, _options.CurrentValue.FeatureGrantCacheSeconds));
        _cache.Set(key, (IReadOnlyList<AiToolDefinition>)defs, ttl);
        return defs;
    }

    public async Task SeedCatalogAsync(CancellationToken ct)
    {
        await using var scope = _sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var existing = await db.AiTools.AsNoTracking().ToDictionaryAsync(t => t.Code, ct);
        var now = DateTimeOffset.UtcNow;

        foreach (var exec in _executors.Values)
        {
            if (!existing.TryGetValue(exec.Code, out var prior))
            {
                db.AiTools.Add(new AiTool
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Code = exec.Code,
                    Name = HumanizeCode(exec.Code),
                    Description = TruncateDescription(exec.Description),
                    Category = exec.Category,
                    JsonSchemaArgs = exec.JsonSchemaArgs,
                    IsActive = true,
                    CreatedAt = now,
                    UpdatedAt = now,
                });
            }
            else
            {
                // Keep schema + category in sync with code-defined source of truth.
                var dirty = false;
                var tracked = await db.AiTools.FirstAsync(t => t.Code == exec.Code, ct);
                if (tracked.JsonSchemaArgs != exec.JsonSchemaArgs)
                {
                    tracked.JsonSchemaArgs = exec.JsonSchemaArgs;
                    dirty = true;
                }
                if (tracked.Category != exec.Category)
                {
                    tracked.Category = exec.Category;
                    dirty = true;
                }
                var expectedDescription = TruncateDescription(exec.Description);
                if (!string.Equals(tracked.Description, expectedDescription, StringComparison.Ordinal))
                {
                    tracked.Description = expectedDescription;
                    dirty = true;
                }
                if (dirty)
                {
                    tracked.UpdatedAt = now;
                }
            }
        }
        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(ct);
            _logger.LogInformation("AiToolRegistry seeded {Count} tool catalog rows.", _executors.Count);
        }
    }

    private static string TruncateDescription(string s) =>
        string.IsNullOrEmpty(s) ? s : s.Length <= 512 ? s : s[..512];

    private static string GrantCacheKey(string featureCode) =>
        $"AiTool.GrantsForFeature::{featureCode}";

    private static string HumanizeCode(string code) =>
        string.Join(' ', code.Split('_', '.', '-')
            .Select(s => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..]));
}
