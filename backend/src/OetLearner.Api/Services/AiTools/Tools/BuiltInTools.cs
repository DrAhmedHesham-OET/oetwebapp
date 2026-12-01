using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Data;
using OetLearner.Api.Services.Companion;
using OetLearner.Api.Services.Performance;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.AiTools.Tools;

// ─────────────────────────────────────────────────────────────────────────────
// Phase 5 v1 tool catalog. Seven implementations:
//   4 read    : LookupRulebookRule, LookupVocabularyTerm, GetUserRecentAttempts, SearchRecallSet
//   2 self-write: SaveUserNote, BookmarkRecallTerm
//   1 ext-net : FetchDictionaryDefinition  (api.dictionaryapi.dev)
// Catalog rows seeded by AiToolRegistry on first read; grants are deny-by-default.
// ─────────────────────────────────────────────────────────────────────────────

public sealed class LookupRulebookRuleTool : IAiToolExecutor
{
    public string Code => "lookup_rulebook_rule";
    public string Description => "Look up an official OET scoring or assessment rule by its kind and rule id.";
    public AiToolCategory Category => AiToolCategory.Read;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "kind":{"type":"string","enum":["writing","speaking","listening","grammar","pronunciation","conversation","vocabulary"]},
        "rule_id":{"type":"string","minLength":1,"maxLength":120},
        "profession":{"type":"string","maxLength":32}
      },
      "required":["kind","rule_id"],
      "additionalProperties":false
    }
    """;

    private readonly IRulebookLoader _loader;
    public LookupRulebookRuleTool(IRulebookLoader loader) { _loader = loader; }

    public Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        var kindStr = args.GetProperty("kind").GetString()!;
        var ruleId = args.GetProperty("rule_id").GetString()!;
        var prof = args.TryGetProperty("profession", out var p) ? p.GetString() : null;
        if (!Enum.TryParse<RuleKind>(kindStr, ignoreCase: true, out var kind))
        {
            return Task.FromResult(new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "kind_unknown", "kind not recognised"));
        }
        if (!OetLearner.Api.Services.Rulebook.RulebookProfessionParser.TryParse(prof, out var profession))
        {
            return Task.FromResult(new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "profession_required", "profession is missing or not recognised"));
        }

        var rule = _loader.FindRule(kind, profession, ruleId);
        if (rule is null)
        {
            return Task.FromResult(new AiToolExecutionResult(
                AiToolOutcome.Success,
                ToJson(new { found = false, rule_id = ruleId, kind = kindStr, profession = profession.ToString().ToLowerInvariant() })));
        }
        return Task.FromResult(new AiToolExecutionResult(
            AiToolOutcome.Success,
            ToJson(new
            {
                found = true,
                rule_id = rule.Id,
                section = rule.Section,
                title = rule.Title,
                body = rule.Body,
                severity = rule.Severity.ToString().ToLowerInvariant(),
                profession = profession.ToString().ToLowerInvariant(),
            })));
    }

    internal static JsonElement ToJson(object payload) =>
        JsonDocument.Parse(JsonSerializer.Serialize(payload)).RootElement.Clone();
}

public sealed class LookupVocabularyTermTool : IAiToolExecutor
{
    public string Code => "lookup_vocabulary_term";
    public string Description => "Look up an OET vocabulary term, its definition, pronunciation, and example usage.";
    public AiToolCategory Category => AiToolCategory.Read;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "lemma":{"type":"string","minLength":1,"maxLength":120},
        "profession":{"type":"string","maxLength":32}
      },
      "required":["lemma"],
      "additionalProperties":false
    }
    """;

    private readonly LearnerDbContext _db;
    public LookupVocabularyTermTool(LearnerDbContext db) { _db = db; }

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        var lemma = args.GetProperty("lemma").GetString()!;
        var prof = args.TryGetProperty("profession", out var p) ? p.GetString() : null;

        var q = _db.VocabularyTerms.AsNoTracking().Where(t => t.Term == lemma);
        if (!string.IsNullOrEmpty(prof)) q = q.Where(t => t.ProfessionId == prof || t.ProfessionId == null);
        var term = await q.OrderBy(t => t.ProfessionId == null ? 1 : 0).FirstOrDefaultAsync(ct);

        if (term is null)
        {
            return new AiToolExecutionResult(AiToolOutcome.Success,
                LookupRulebookRuleTool.ToJson(new { found = false, lemma }));
        }
        return new AiToolExecutionResult(AiToolOutcome.Success,
            LookupRulebookRuleTool.ToJson(new
            {
                found = true,
                lemma = term.Term,
                definition = term.Definition,
                example = term.ExampleSentence,
                ipa = term.IpaPronunciation,
                profession = term.ProfessionId,
            }));
    }
}

public sealed class GetUserRecentAttemptsTool : IAiToolExecutor
{
    public string Code => "get_user_recent_attempts";
    public string Description => "Get the learner's most recent practice attempts with subtest, score, and date.";
    public AiToolCategory Category => AiToolCategory.Read;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "skill":{"type":"string","enum":["writing","reading","listening","speaking","pronunciation"]},
        "limit":{"type":"integer","minimum":1,"maximum":10}
      },
      "required":["skill"],
      "additionalProperties":false
    }
    """;

    private readonly LearnerDbContext _db;
    private readonly ILearnerPerformanceService _performance;
    public GetUserRecentAttemptsTool(LearnerDbContext db, ILearnerPerformanceService performance)
    {
        _db = db;
        _performance = performance;
    }

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId))
        {
            return new AiToolExecutionResult(AiToolOutcome.Success,
                LookupRulebookRuleTool.ToJson(new { attempts = Array.Empty<object>() }));
        }
        var skill = args.GetProperty("skill").GetString()!;
        var limit = args.TryGetProperty("limit", out var l) ? l.GetInt32() : 5;
        if (limit < 1) limit = 1;
        if (limit > 10) limit = 10;

        // Reading and Listening papers are attempted in their own tables, not in Attempts, so a learner with graded
        // Reading attempts read as having none. Their paper attempts are listed first; the generic attempts below
        // stay the answer for every other skill, and for these two when no paper attempt exists.
        if (skill is "reading" or "listening")
        {
            var paper = await PaperAttemptsAsync(skill, ctx.UserId!, limit, ct);
            if (paper is not null)
            {
                return new AiToolExecutionResult(AiToolOutcome.Success, LookupRulebookRuleTool.ToJson(paper));
            }
        }

        var rows = await _db.Attempts.AsNoTracking()
            .Where(a => a.UserId == ctx.UserId && a.SubtestCode == skill)
            .OrderByDescending(a => a.SubmittedAt ?? a.StartedAt)
            .Take(limit)
            .Select(a => new { a.Id, a.State, a.StartedAt, a.SubmittedAt, a.ElapsedSeconds })
            .ToListAsync(ct);

        // The state is worded for the learner: the enum name ("inprogress") was being read back to them.
        var attempts = rows
            .Select(a => new
            {
                id = a.Id,
                state = PlainAttemptState(a.State.ToString()),
                started_at = a.StartedAt,
                submitted_at = a.SubmittedAt,
                elapsed_seconds = a.ElapsedSeconds,
            })
            .ToList();

        return new AiToolExecutionResult(AiToolOutcome.Success,
            LookupRulebookRuleTool.ToJson(new { attempts }));
    }

    /// <summary>
    /// The learner's own Reading or Listening paper attempts with their scores, newest first, plus how many are on
    /// record. Null when there are none, so the caller falls back to the generic attempts.
    /// </summary>
    private async Task<object?> PaperAttemptsAsync(string skill, string userId, int limit, CancellationToken ct)
    {
        // A paper submitted with nothing answered stays listed, but it is neither a submitted test nor a 0 score.
        var blank = await _performance.GetUncountedBlankAttemptIdsAsync(userId, skill, ct);
        const string blankState = "submitted with nothing answered, so it is not a test or a result";
        var countBasis = "Counts every paper attempt on record, drills and mini-tests included."
            + (blank.Count == 0 ? string.Empty : " A paper submitted with nothing answered has no score and is not counted as submitted.");

        if (skill == "reading")
        {
            var query = _db.ReadingAttempts.AsNoTracking().Where(a => a.UserId == userId);
            var total = await query.CountAsync(ct);
            if (total == 0) return null;

            var submitted = await query.CountAsync(a => a.Status == ReadingAttemptStatus.Submitted, ct);
            var rows = await query
                .OrderByDescending(a => a.SubmittedAt ?? a.StartedAt)
                .Take(limit)
                .Select(a => new { a.Id, a.Status, a.StartedAt, a.SubmittedAt, a.RawScore, a.MaxRawScore, a.ScaledScore })
                .ToListAsync(ct);

            return new
            {
                attempts = rows
                    .Select(a => new
                    {
                        id = a.Id,
                        state = blank.Contains(a.Id) ? blankState : PlainAttemptState(a.Status.ToString()),
                        started_at = a.StartedAt,
                        submitted_at = a.SubmittedAt,
                        raw_score = blank.Contains(a.Id) ? null : a.RawScore,
                        max_raw_score = a.MaxRawScore,
                        scaled_score_out_of_500 = blank.Contains(a.Id) ? null : a.ScaledScore,
                    })
                    .ToList(),
                reading_attempts_on_record = total,
                submitted_attempts_on_record = submitted - blank.Count,
                basis = countBasis,
            };
        }

        var listeningQuery = _db.ListeningAttempts.AsNoTracking().Where(a => a.UserId == userId);
        var listeningTotal = await listeningQuery.CountAsync(ct);
        if (listeningTotal == 0) return null;

        var listeningSubmitted = await listeningQuery.CountAsync(a => a.Status == ListeningAttemptStatus.Submitted, ct);
        var listeningRows = await listeningQuery
            .OrderByDescending(a => a.SubmittedAt ?? a.StartedAt)
            .Take(limit)
            .Select(a => new { a.Id, a.Status, a.StartedAt, a.SubmittedAt, a.RawScore, a.MaxRawScore, a.ScaledScore })
            .ToListAsync(ct);

        return new
        {
            attempts = listeningRows
                .Select(a => new
                {
                    id = a.Id,
                    state = blank.Contains(a.Id) ? blankState : PlainAttemptState(a.Status.ToString()),
                    started_at = a.StartedAt,
                    submitted_at = a.SubmittedAt,
                    raw_score = blank.Contains(a.Id) ? null : a.RawScore,
                    max_raw_score = a.MaxRawScore,
                    scaled_score_out_of_500 = blank.Contains(a.Id) ? null : a.ScaledScore,
                })
                .ToList(),
            listening_attempts_on_record = listeningTotal,
            submitted_attempts_on_record = listeningSubmitted - blank.Count,
            basis = countBasis,
        };
    }

    /// <summary>An attempt status in plain English for the learner (generic, Reading and Listening attempts).</summary>
    private static string PlainAttemptState(string status) => status switch
    {
        "NotStarted" => "not started",
        "InProgress" => "in progress, not submitted yet",
        "Paused" => "paused, not submitted yet",
        "Submitted" => "submitted",
        "Evaluating" => "submitted and being evaluated",
        "Completed" => "completed and graded",
        "Failed" => "could not be processed",
        "Abandoned" => "abandoned before submitting",
        "Expired" => "timed out before submitting",
        _ => "status not recorded",
    };
}

public sealed class SearchRecallSetTool : IAiToolExecutor
{
    public string Code => "search_recall_set";
    public string Description => "Search the learner's saved recall set for matching vocabulary or phrases.";
    public AiToolCategory Category => AiToolCategory.Read;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "q":{"type":"string","minLength":1,"maxLength":120},
        "profession":{"type":"string","maxLength":32},
        "limit":{"type":"integer","minimum":1,"maximum":20}
      },
      "required":["q"],
      "additionalProperties":false
    }
    """;

    private readonly LearnerDbContext _db;
    public SearchRecallSetTool(LearnerDbContext db) { _db = db; }

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        var q = args.GetProperty("q").GetString()!;
        var prof = args.TryGetProperty("profession", out var pp) ? pp.GetString() : null;
        var limit = args.TryGetProperty("limit", out var l) ? l.GetInt32() : 8;
        if (limit < 1) limit = 1;
        if (limit > 20) limit = 20;

        var pattern = $"%{q}%";
        var qry = _db.VocabularyTerms.AsNoTracking()
            .Where(t => EF.Functions.ILike(t.Term, pattern) || EF.Functions.ILike(t.Definition, pattern));
        if (!string.IsNullOrEmpty(prof)) qry = qry.Where(t => t.ProfessionId == prof || t.ProfessionId == null);

        List<object> items;
        try
        {
            items = (await qry.Take(limit).Select(t => new { id = t.Id, lemma = t.Term, definition = t.Definition }).ToListAsync(ct))
                .Cast<object>().ToList();
        }
        catch
        {
            // SQLite fallback (tests): ILike not supported.
            var lower = q.ToLowerInvariant();
            var qry2 = _db.VocabularyTerms.AsNoTracking()
                .Where(t => t.Term.ToLower().Contains(lower) || t.Definition.ToLower().Contains(lower));
            if (!string.IsNullOrEmpty(prof)) qry2 = qry2.Where(t => t.ProfessionId == prof || t.ProfessionId == null);
            items = (await qry2.Take(limit).Select(t => new { id = t.Id, lemma = t.Term, definition = t.Definition }).ToListAsync(ct))
                .Cast<object>().ToList();
        }

        return new AiToolExecutionResult(AiToolOutcome.Success,
            LookupRulebookRuleTool.ToJson(new { items }));
    }
}

public sealed class SaveUserNoteTool : IAiToolExecutor
{
    public string Code => "save_user_note";
    public string Description => "Save a private note on the learner's account so it can be reviewed later.";
    public AiToolCategory Category => AiToolCategory.Write;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "title":{"type":"string","minLength":1,"maxLength":120},
        "body_markdown":{"type":"string","minLength":1,"maxLength":2000}
      },
      "required":["title","body_markdown"],
      "additionalProperties":false
    }
    """;

    private readonly LearnerDbContext _db;
    public SaveUserNoteTool(LearnerDbContext db) { _db = db; }

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId))
        {
            return new AiToolExecutionResult(AiToolOutcome.RbacDenied, null, "no_user", "tool requires authenticated user");
        }
        var title = args.GetProperty("title").GetString()!;
        var body = args.GetProperty("body_markdown").GetString()!;

        // A note is durable: it outlives the conversation, is re-read into later
        // turns, and appears in a data export. The prompt already tells the
        // companion not to repeat real patient detail back, but guidance does not
        // stop a row being written — so identifying detail is refused here, at
        // the write, rather than trusted not to arrive.
        var identifying = CompanionPiiScreen.FindIdentifyingDetail(title)
                          ?? CompanionPiiScreen.FindIdentifyingDetail(body);
        if (identifying is not null)
        {
            return new AiToolExecutionResult(
                AiToolOutcome.ArgsInvalid,
                null,
                "pii_detected",
                $"This note looks like it contains {identifying}. Nothing was saved. " +
                "Remove the identifying detail and save an anonymised version instead.");
        }

        var now = DateTimeOffset.UtcNow;
        var note = new UserNote
        {
            Id = Guid.NewGuid().ToString("N"),
            UserId = ctx.UserId!,
            Title = title,
            BodyMarkdown = body,
            Source = "ai_tool",
            CreatedByFeatureCode = ctx.FeatureCode,
            CreatedAt = now,
            UpdatedAt = now,
        };
        _db.UserNotes.Add(note);
        await _db.SaveChangesAsync(ct);
        return new AiToolExecutionResult(AiToolOutcome.Success,
            LookupRulebookRuleTool.ToJson(new { note_id = note.Id, created_at = now }));
    }
}

public sealed class BookmarkRecallTermTool : IAiToolExecutor
{
    public string Code => "bookmark_recall_term";
    public string Description => "Bookmark a vocabulary term into the learner's recall set for later revision.";
    public AiToolCategory Category => AiToolCategory.Write;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "vocabulary_term_id":{"type":"string","minLength":1,"maxLength":64}
      },
      "required":["vocabulary_term_id"],
      "additionalProperties":false
    }
    """;

    private readonly LearnerDbContext _db;
    public BookmarkRecallTermTool(LearnerDbContext db) { _db = db; }

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId))
        {
            return new AiToolExecutionResult(AiToolOutcome.RbacDenied, null, "no_user", "tool requires authenticated user");
        }
        var vocabId = args.GetProperty("vocabulary_term_id").GetString()!;
        var exists = await _db.VocabularyTerms.AsNoTracking().AnyAsync(t => t.Id == vocabId, ct);
        if (!exists)
        {
            return new AiToolExecutionResult(AiToolOutcome.Success,
                LookupRulebookRuleTool.ToJson(new { bookmarked = false, reason = "term_not_found" }));
        }
        var prior = await _db.RecallBookmarks
            .FirstOrDefaultAsync(b => b.UserId == ctx.UserId && b.VocabularyTermId == vocabId, ct);
        if (prior is not null)
        {
            return new AiToolExecutionResult(AiToolOutcome.Success,
                LookupRulebookRuleTool.ToJson(new { bookmarked = true, bookmark_id = prior.Id, already = true }));
        }
        var b = new RecallBookmark
        {
            Id = Guid.NewGuid().ToString("N"),
            UserId = ctx.UserId!,
            VocabularyTermId = vocabId,
            Source = "ai_tool",
            CreatedByFeatureCode = ctx.FeatureCode,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        _db.RecallBookmarks.Add(b);
        await _db.SaveChangesAsync(ct);
        return new AiToolExecutionResult(AiToolOutcome.Success,
            LookupRulebookRuleTool.ToJson(new { bookmarked = true, bookmark_id = b.Id }));
    }
}

public sealed class FetchDictionaryDefinitionTool : IAiToolExecutor
{
    public string Code => "fetch_dictionary_definition";
    public string Description => "Fetch an English dictionary definition, pronunciation, and part of speech for a word.";
    public AiToolCategory Category => AiToolCategory.ExternalNetwork;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "word":{"type":"string","minLength":1,"maxLength":40}
      },
      "required":["word"],
      "additionalProperties":false
    }
    """;

    public const string HttpClientName = "AiTool.FetchDictionary";
    private const string AllowedHost = "api.dictionaryapi.dev";

    private readonly IHttpClientFactory _factory;
    private readonly IOptionsMonitor<AiToolOptions> _opts;
    private readonly ILogger<FetchDictionaryDefinitionTool> _logger;

    public FetchDictionaryDefinitionTool(
        IHttpClientFactory factory,
        IOptionsMonitor<AiToolOptions> opts,
        ILogger<FetchDictionaryDefinitionTool> logger)
    {
        _factory = factory;
        _opts = opts;
        _logger = logger;
    }

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        var word = args.GetProperty("word").GetString()!.Trim();
        // Word allowlist: ASCII letters + hyphen only.
        foreach (var ch in word)
        {
            if (!(char.IsLetter(ch) || ch == '-'))
            {
                return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null,
                    "word_invalid", "word must contain only letters and hyphens");
            }
        }

        // Hard host check (defence in depth).
        var allowed = _opts.CurrentValue.AllowedExternalHosts ?? Array.Empty<string>();
        if (!allowed.Contains(AllowedHost, StringComparer.OrdinalIgnoreCase))
        {
            return new AiToolExecutionResult(AiToolOutcome.BlockedHost, null,
                "host_not_allowed", $"host {AllowedHost} not in AllowedExternalHosts");
        }

        var url = $"https://{AllowedHost}/api/v2/entries/en/{Uri.EscapeDataString(word)}";
        var client = _factory.CreateClient(HttpClientName);
        client.Timeout = TimeSpan.FromMilliseconds(_opts.CurrentValue.ExternalNetworkTimeoutMilliseconds);

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Accept.Clear();
            req.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
            req.Headers.UserAgent.Clear();
            req.Headers.UserAgent.ParseAdd("OET-Tool/1");

            using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return new AiToolExecutionResult(AiToolOutcome.Success,
                    LookupRulebookRuleTool.ToJson(new { found = false, word }));
            }
            if (!resp.IsSuccessStatusCode)
            {
                return new AiToolExecutionResult(AiToolOutcome.ProviderError, null,
                    "http_status", $"upstream {(int)resp.StatusCode}");
            }

            var maxBytes = _opts.CurrentValue.ExternalNetworkMaxResponseBytes;
            await using var body = await resp.Content.ReadAsStreamAsync(ct);
            using var ms = new MemoryStream(capacity: 16 * 1024);
            var buf = new byte[8 * 1024];
            int read;
            int total = 0;
            while ((read = await body.ReadAsync(buf, 0, buf.Length, ct)) > 0)
            {
                total += read;
                if (total > maxBytes)
                {
                    return new AiToolExecutionResult(AiToolOutcome.ProviderError, null,
                        "body_too_large", "upstream response exceeded max-bytes");
                }
                await ms.WriteAsync(buf, 0, read, ct);
            }
            ms.Position = 0;
            using var doc = JsonDocument.Parse(ms);
            // Project to a flat shape; drop fields we don't need before they hit the model.
            var out0 = new List<object>();
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in doc.RootElement.EnumerateArray())
                {
                    var meanings = new List<object>();
                    if (entry.TryGetProperty("meanings", out var mElem) && mElem.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var m in mElem.EnumerateArray())
                        {
                            var defs = new List<string>();
                            if (m.TryGetProperty("definitions", out var dElem) && dElem.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var d in dElem.EnumerateArray())
                                {
                                    if (d.TryGetProperty("definition", out var defStr) && defStr.ValueKind == JsonValueKind.String)
                                    {
                                        var s = defStr.GetString();
                                        if (!string.IsNullOrEmpty(s)) defs.Add(s);
                                    }
                                }
                            }
                            var pos = m.TryGetProperty("partOfSpeech", out var posEl) ? posEl.GetString() : null;
                            meanings.Add(new { part_of_speech = pos, definitions = defs });
                        }
                    }
                    var phonetic = entry.TryGetProperty("phonetic", out var ph) && ph.ValueKind == JsonValueKind.String
                        ? ph.GetString() : null;
                    out0.Add(new
                    {
                        word = entry.TryGetProperty("word", out var w) ? w.GetString() : word,
                        phonetic,
                        meanings,
                    });
                }
            }
            return new AiToolExecutionResult(AiToolOutcome.Success,
                LookupRulebookRuleTool.ToJson(new { found = out0.Count > 0, entries = out0 }));
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new AiToolExecutionResult(AiToolOutcome.ProviderError, null, "timeout", "upstream timed out");
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "FetchDictionaryDefinitionTool HTTP error");
            return new AiToolExecutionResult(AiToolOutcome.ProviderError, null, "http", ex.Message);
        }
    }
}
