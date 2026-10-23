using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Companion;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Learner-facing AI Learning Companion endpoints.
///
/// <para>
/// Two jobs, both of which the chat stream itself cannot do:
/// </para>
///
/// <list type="number">
///   <item><b>Session capability</b> — what this learner may do <i>before</i> they
///   type. The SignalR turn can only report a quota refusal after a message has
///   been sent, as a sentence in the transcript. That is the wrong shape for a
///   paywall: the surface needs capability, reason and the upgrade route up
///   front, so it can show an upgrade card instead of an unusable input box
///   (F-135, F-139…F-142).</item>
///   <item><b>Memory controls</b> — the companion's <c>save_user_note</c> and
///   <c>bookmark_recall_term</c> tools write rows on the learner's behalf, and
///   until now nothing let the learner see or delete them. A companion that can
///   remember things about you and never show you what it remembered is not
///   acceptable (F-047).</item>
/// </list>
///
/// <para>
/// UserId always comes from the JWT and is never accepted from input.
/// </para>
/// </summary>
public static class CompanionLearnerEndpoints
{
    /// <summary>
    /// Feature codes whose written rows count as companion memory. A note the
    /// learner wrote themselves, or one authored by a different AI feature (the
    /// Writing coach, say), is not the companion's to delete. The same three codes
    /// are what the quota plan's allow-list must contain for the companion to be
    /// usable, so they are defined once — on
    /// <see cref="CompanionAccessResolver"/> — and aliased here as a static field so
    /// the EF-translated <c>Contains</c> filters in the memory queries keep their
    /// existing shape.
    /// </summary>
    private static readonly string[] CompanionFeatureCodes = CompanionAccessResolver.CompanionFeatureCodes;

    public static IEndpointRouteBuilder MapCompanionLearnerEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/companion")
            .RequireAuthorization("LearnerOnly")
            .RequireRateLimiting("PerUser");

        group.MapGet("/session", GetSessionAsync);
        group.MapGet("/memory", GetMemoryAsync);
        group.MapGet("/memory/errors", GetMemoryErrorsAsync);
        // Score evidence surfaces (F-007/F-008/F-090). The panel reads the same
        // confirmed records the chat tool reads; the two write paths (a proposal the
        // server is holding, and values the learner typed) share one save rule set.
        group.MapGet("/scores", GetScoresAsync);
        group.MapGet("/scores/pending", GetPendingScoreProposalAsync);
        group.MapPost("/scores", SaveScoresAsync);
        group.MapPost("/scores/confirm", ConfirmPendingScoresAsync);
        group.MapGet("/handoffs", async (HttpContext http,
            LearnerDbContext db,
            OetLearner.Api.Services.Companion.ICompanionHandoffService handoffs,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();
            var rows = await handoffs.ListForUserAsync(userId, 20, ct);

            // F-107 — tracking: a SUPPORT handoff carries its deterministic
            // support-case ticket (companion-{handoffId}), so the learner can
            // follow the same case the support team works. Tutor handoffs have
            // no case and report null.
            var ticketIds = rows
                .Where(h => h.Route == "support")
                .Select(h => $"companion-{h.Id}")
                .ToList();
            var cases = ticketIds.Count == 0
                ? new Dictionary<string, OetLearner.Api.Domain.CustomerSupportCase>()
                : await db.CustomerSupportCases.AsNoTracking()
                    .Where(c => ticketIds.Contains(c.ExternalTicketId) && c.CandidateUserId == userId)
                    .ToDictionaryAsync(c => c.ExternalTicketId, ct);

            return Results.Ok(new
            {
                handoffs = rows.Select(h =>
                {
                    cases.TryGetValue($"companion-{h.Id}", out var supportCase);
                    return new
                    {
                        id = h.Id,
                        route = h.Route,
                        status = h.Status,
                        issue = h.Issue,
                        createdAt = h.CreatedAt,
                        supportCase = supportCase is null
                            ? null
                            : new
                            {
                                ticketId = supportCase.ExternalTicketId,
                                status = supportCase.Status,
                                expiresAt = supportCase.ExpiresAt,
                                closedAt = supportCase.ClosedAt,
                            },
                    };
                }),
            });
        });
        group.MapDelete("/memory/entries/{entryId}", DeleteMemoryEntryAsync);
        group.MapDelete("/memory/notes/{noteId}", DeleteNoteAsync);
        group.MapDelete("/memory/bookmarks/{bookmarkId}", DeleteBookmarkAsync);
        group.MapDelete("/memory", ResetMemoryAsync);
        group.MapGet("/memory/export", ExportMemoryAsync);
        group.MapGet("/preferences", GetPreferencesAsync);
        group.MapPut("/preferences", SavePreferencesAsync);
        group.MapDelete("/preferences", ResetPreferencesAsync);
        group.MapGet("/analytics/timing", GetTimingAnalyticsAsync);
        group.MapGet("/test-day-checklist", GetTestDayChecklistAsync);
        group.MapPut("/test-day-checklist", SaveTestDayChecklistAsync);
        group.MapGet("/checkout-return/{ref:guid}", GetCheckoutReturnAsync);
        group.MapPost("/feedback", PostFeedbackAsync);
        group.MapGet("/feedback/mine", GetMyFeedbackAsync);

        return app;
    }

    private static async Task<IResult> GetSessionAsync(
        HttpContext http,
        ICompanionFeatureFlags flags,
        ICompanionContextResolver contexts,
        ICompanionDestinationRegistry destinations,
        ICompanionAccessResolver access,
        OetLearner.Api.Services.IExamVersionResolver examVersions,
        IConfiguration configuration,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        var enabled = await flags.IsEnabledAsync(ct);
        var context = await contexts.ResolveAsync(userId, null, ct);

        // THE access gate, resolved by the one shared resolver (also used by the
        // operator read and by the chat turn itself). The master flag stays a
        // caller-side concern — as it always was — so "platform switched off" is
        // never confused with an entitlement denial, and its source stays null
        // rather than claiming an entitlement nobody evaluated.
        var decision = enabled
            ? await access.ResolveAsync(userId, ct)
            : new CompanionAccessDecision(
                false,
                CompanionAccessReasons.CompanionDisabled,
                null,
                null,
                null);

        // The upgrade route is resolved through the registry like every other
        // link, so the paywall cannot point somewhere the learner cannot open.
        // A learner on the Free Sami Trial is sent to Subscription & Packages (D-016), whether they can still
        // chat (the "Unlock Full Sami" strip) or have used their free messages.
        var onFreeTrial = decision.FreeTrial is { TextOnly: true };
        var upgrade = decision.CanChat && !onFreeTrial
            ? null
            : await destinations.ResolveAsync(onFreeTrial ? "subscriptions" : "pricing", context, ct);
        var topUp = await destinations.ResolveAsync("ai.packages", context, ct);

        // F-004 — which approved exam version is in force on the learner's exam
        // date. Null (unknown) is reported as null, never as a guessed version.
        OetLearner.Api.Services.ResolvedExamVersion? examVersion = null;
        if (!string.IsNullOrWhiteSpace(context.ExamTypeCode))
        {
            var onDate = context.ExamDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
            examVersion = await examVersions.ResolveAsync(context.ExamTypeCode, onDate, ct);
        }

        return Results.Ok(new
        {
            enabled,
            persona = ResolvePersona(configuration),
            retrievalEnabled = context.RetrievalEnabled,
            actionsEnabled = context.ActionsEnabled,
            creditConsumptionEnabled = context.CreditConsumptionEnabled,
            // TV-006 / TV-007. The client must not render a numeric band while
            // this is false, and the prompt independently forbids producing one.
            scoreDisplayEnabled = context.ScoreDisplayEnabled,
            tier = context.Tier,
            hasSubscription = context.HasEligibleSubscription,
            professionId = context.ProfessionId,
            examTypeCode = context.ExamTypeCode,
            examDate = context.ExamDate?.ToString("yyyy-MM-dd"),
            daysUntilExam = context.DaysUntilExam,
            examVersion = examVersion is null
                ? null
                : new
                {
                    versionCode = examVersion.VersionCode,
                    effectiveFrom = examVersion.EffectiveFrom.ToString("yyyy-MM-dd"),
                    effectiveTo = examVersion.EffectiveTo?.ToString("yyyy-MM-dd"),
                    sourceUrl = examVersion.SourceUrl,
                },
            locale = context.Locale,
            aiCreditsRemaining = context.AiCreditsRemaining,
            access = new
            {
                canChat = decision.CanChat,
                reason = decision.Reason,
                // Provenance (SAMI §9 per-user layer): package_included /
                // admin_enabled / promotional / manually_disabled / expired /
                // none. `reason` remains the coarse block code the paywall has
                // always consumed, so an existing client keeps working.
                source = decision.Source,
                planCode = decision.PlanCode,
                planName = decision.PlanName,
                upgradeUrl = upgrade?.Allowed == true ? upgrade.Url : null,
                // The Free Sami Trial (D-016). Null for everyone not on it, so a paid learner sees no counter.
                freeTrial = decision.FreeTrial is { TextOnly: true } trialInfo
                    ? new
                    {
                        state = trialInfo.State,
                        used = trialInfo.Used,
                        limit = trialInfo.Limit,
                        remaining = trialInfo.Remaining,
                        textOnly = trialInfo.TextOnly,
                    }
                    : null,
            },
            topUpUrl = topUp.Allowed ? topUp.Url : null,
        });
    }

    /// <summary>
    /// How this learner wants to be taught (F-011, F-050, F-052, F-055).
    /// Returns defaults rather than 404 when no row exists — "I have not chosen"
    /// and "the defaults apply" are the same state, and a 404 would make every
    /// caller special-case it.
    /// </summary>
    private static async Task<IResult> GetPreferencesAsync(
        HttpContext http,
        LearnerDbContext db,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        var row = await db.CompanionPreferences.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == userId, ct)
            ?? new CompanionPreference { UserId = userId };

        return Results.Ok(Project(row));
    }

    private static async Task<IResult> SavePreferencesAsync(
        CompanionPreferenceRequest request,
        HttpContext http,
        LearnerDbContext db,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        if (!Enum.TryParse<CompanionTeachingStyle>(request.TeachingStyle, ignoreCase: true, out var style))
        {
            return Results.BadRequest(new { code = "unknown_teaching_style", message = "Teaching style is not recognised.", value = request.TeachingStyle });
        }

        if (!Enum.TryParse<CompanionExplanationDepth>(request.Depth, ignoreCase: true, out var depth))
        {
            return Results.BadRequest(new { code = "unknown_depth", message = "Explanation depth is not recognised.", value = request.Depth });
        }

        var row = await db.CompanionPreferences.FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (row is null)
        {
            row = new CompanionPreference { UserId = userId };
            db.CompanionPreferences.Add(row);
        }

        row.TeachingStyle = style;
        row.Depth = depth;
        row.EnglishOnly = request.EnglishOnly;
        row.PreferWorkedExamples = request.PreferWorkedExamples;
        // F-051/F-053 — tutoring modes. Null = "not sent this save", so an older
        // client (or a teaching-style-only save) never silently flips them.
        if (request.ExaminerMode is not null) row.ExaminerMode = request.ExaminerMode.Value;
        if (request.MethodologyEmphasis is not null) row.MethodologyEmphasis = request.MethodologyEmphasis.Value;
        if (request.ProgressNotificationsEnabled is not null) row.ProgressNotificationsEnabled = request.ProgressNotificationsEnabled.Value;
        // F-010 — the explicit mode wins when present; the legacy bool maps onto it
        // otherwise. Both columns stay in sync either way, so the composer and the
        // older wire field can never disagree.
        if (!string.IsNullOrWhiteSpace(request.LanguageMode))
        {
            if (!Enum.TryParse<CompanionLanguageMode>(request.LanguageMode, ignoreCase: true, out var mode))
            {
                return Results.BadRequest(new { code = "unknown_language_mode", message = "Language mode is not recognised (use mixed, english or arabic).", value = request.LanguageMode });
            }
            row.LanguageMode = mode;
            row.EnglishOnly = mode == CompanionLanguageMode.English;
        }
        else
        {
            row.LanguageMode = request.EnglishOnly ? CompanionLanguageMode.English : CompanionLanguageMode.Mixed;
        }
        row.UpdatedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);
        return Results.Ok(Project(row));
    }

    /// <summary>Resets THIS learner's companion teaching preferences to the defaults.
    /// Separate from the memory reset: preferences are choices, not learned facts.</summary>
    private static async Task<IResult> ResetPreferencesAsync(
        HttpContext http,
        LearnerDbContext db,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        var row = await db.CompanionPreferences.FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (row is null)
        {
            row = new CompanionPreference { UserId = userId };
            db.CompanionPreferences.Add(row);
        }

        row.TeachingStyle = CompanionTeachingStyle.Direct;
        row.Depth = CompanionExplanationDepth.Standard;
        row.EnglishOnly = false;
        row.LanguageMode = CompanionLanguageMode.Mixed;
        row.ExaminerMode = false;
        row.MethodologyEmphasis = false;
        row.ProgressNotificationsEnabled = false;
        row.PreferWorkedExamples = true;
        row.UpdatedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);
        return Results.Ok(Project(row));
    }

    private static object Project(CompanionPreference row) => new
    {
        teachingStyle = row.TeachingStyle.ToString(),
        depth = row.Depth.ToString(),
        englishOnly = row.EnglishOnly,
        // F-010 — explicit mode alongside the legacy bool; the two always agree.
        languageMode = row.LanguageMode.ToString().ToLowerInvariant(),
        // F-051/F-053 — bounded tutoring modes.
        examinerMode = row.ExaminerMode,
        methodologyEmphasis = row.MethodologyEmphasis,
        progressNotificationsEnabled = row.ProgressNotificationsEnabled,
        preferWorkedExamples = row.PreferWorkedExamples,
        updatedAt = row.UpdatedAt,
    };

    private static async Task<IResult> GetMemoryAsync(
        HttpContext http,
        LearnerDbContext db,
        OetLearner.Api.Services.Companion.ICompanionMemoryService memory,
        OetLearner.Api.Services.Companion.ICompanionJourneyService journeys,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        var memoryEntries = await memory.GetCurrentAsync(userId, OetLearner.Api.Domain.CompanionMemoryLayers.Learning, ct);
        var journeyEntries = await memory.GetCurrentAsync(userId, OetLearner.Api.Domain.CompanionMemoryLayers.Journey, ct);
        var currentJourney = await journeys.GetCurrentAsync(userId, ct);

        // F-042 — confidence is DERIVED from stored state, never invented:
        // confirmed vs pending from ConfirmedAt, support from provenance, and the
        // correction count from how many superseded entries this fact has replaced.
        var correctionCounts = await db.CompanionMemoryEntries
            .AsNoTracking()
            .Where(m => m.UserId == userId && m.SupersededAt != null)
            .GroupBy(m => new { m.Layer, m.Kind, m.Subtest })
            .Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync(ct);
        var correctionsByKey = correctionCounts.ToDictionary(
            x => (x.Key.Layer, x.Key.Kind, x.Key.Subtest), x => x.Count);

        var notes = await db.UserNotes
            .AsNoTracking()
            .Where(n => n.UserId == userId
                        && n.CreatedByFeatureCode != null
                        && CompanionFeatureCodes.Contains(n.CreatedByFeatureCode))
            .OrderByDescending(n => n.CreatedAt)
            .Take(200)
            .Select(n => new
            {
                id = n.Id,
                title = n.Title,
                body = n.BodyMarkdown,
                createdAt = n.CreatedAt,
            })
            .ToListAsync(ct);

        var bookmarks = await (
            from b in db.RecallBookmarks.AsNoTracking()
            join t in db.VocabularyTerms.AsNoTracking() on b.VocabularyTermId equals t.Id into tj
            from t in tj.DefaultIfEmpty()
            where b.UserId == userId
                  && b.CreatedByFeatureCode != null
                  && CompanionFeatureCodes.Contains(b.CreatedByFeatureCode)
            orderby b.CreatedAt descending
            select new
            {
                id = b.Id,
                term = t != null ? t.Term : b.VocabularyTermId,
                createdAt = b.CreatedAt,
            })
            .Take(200)
            .ToListAsync(ct);

        return Results.Ok(new
        {
            notes,
            bookmarks,
            memories = memoryEntries.Select(m => new
            {
                id = m.Id,
                layer = m.Layer,
                kind = m.Kind,
                subtest = m.Subtest,
                content = m.Content,
                confirmedAt = m.ConfirmedAt,
                recordedAt = m.RecordedAt,
                provenanceType = m.ProvenanceType,
                // F-042 — derived transparency: whether the learner confirmed this
                // fact, where it came from, and how many times it has been corrected.
                state = m.ConfirmedAt != null ? "confirmed" : "pending",
                support = SupportLabel(m.ProvenanceType),
                corrections = correctionsByKey.GetValueOrDefault((m.Layer, m.Kind, m.Subtest)),
            }),
            journeyMemories = journeyEntries.Select(m => new
            {
                id = m.Id,
                kind = m.Kind,
                content = m.Content,
                recordedAt = m.RecordedAt,
            }),
            currentJourney = new { id = currentJourney.Id, label = currentJourney.Label, startedAt = currentJourney.StartedAt },
        });
    }

    /// <summary>The learner’s evidenced recurring errors (Error DNA), for the
    /// transparent weakness view. Evidence counts, mastery and the F-080 named
    /// state are shown so a learner can see WHY something is listed and how
    /// current it is.</summary>
    ///
    /// <para>F-044 mark-impact provenance: each weakness also carries the individual
    /// graded results behind it — which writing grade, which reading attempt, when —
    /// because "seen 4x" is a number, whereas "your 9 Oct and 12 Oct writing grades"
    /// is the evidence a learner can actually recognise and check.</para>
    private static async Task<IResult> GetMemoryErrorsAsync(
        HttpContext http,
        OetLearner.Api.Services.Companion.IErrorDnaService errorDna,
        TimeProvider clock,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();
        var weaknesses = await errorDna.TopWeaknessesAsync(userId, 30, ct);

        // Occurrence provenance is a second, bounded read per pattern: counts from the
        // store, the newest few rows for display. A pattern with no recorded occurrence
        // (older entries predating the occurrence log) simply reports zero — never a
        // fabricated source.
        var patternKeys = weaknesses.Select(w => w.PatternKey).ToList();
        var occurrenceCounts = patternKeys.Count == 0
            ? new Dictionary<string, int>(StringComparer.Ordinal)
            : await errorDna.OccurrenceCountsAsync(userId, patternKeys, ct);
        var recentOccurrences = patternKeys.Count == 0
            ? Array.Empty<OetLearner.Api.Domain.ErrorDnaOccurrence>()
            : await errorDna.RecentOccurrencesAsync(userId, patternKeys, 5, ct);
        var occurrencesByKey = recentOccurrences
            .GroupBy(o => o.PatternKey)
            .ToDictionary(g => g.Key, g => g.ToList());

        var now = clock.GetUtcNow();
        return Results.Ok(new
        {
            errors = weaknesses.Select(w =>
            {
                var (state, effectiveScore, decayBands) = OetLearner.Api.Services.Companion.ErrorDnaMasteryStates
                    .Effective(w.MasteryScore, w.NextReviewAt, now);
                return new
                {
                    id = w.Id,
                    category = w.Category,
                    subtest = w.Subtest,
                    pattern = w.Pattern,
                    evidenceCount = w.EvidenceCount,
                    mastery = w.MasteryScore,
                    lastSeenAt = w.LastSeenAt,
                    nextReviewAt = w.NextReviewAt,
                    // F-080 — named state over the stored score, with read-time decay
                    // for overdue reviews (the stored score is never rewritten here).
                    state,
                    effectiveMastery = effectiveScore,
                    decayBands,
                    // F-044 — the graded results behind this pattern.
                    occurrenceCount = occurrenceCounts.GetValueOrDefault(w.PatternKey),
                    occurrences = occurrencesByKey.GetValueOrDefault(w.PatternKey, new List<OetLearner.Api.Domain.ErrorDnaOccurrence>())
                        .Select(o => new
                        {
                            sourceKind = o.SourceKind,
                            sourceId = o.SourceId,
                            subtestCode = o.SubtestCode,
                            occurredAt = o.OccurredAt,
                        })
                        .ToList(),
                };
            }),
        });
    }

    /// <summary>
    /// The learner's confirmed sub-test scores as a baseline record (F-007/F-090).
    ///
    /// <para>Reads the same confirmed memory entries the chat tool reads, through the
    /// shared projection, so "my current standing" can never be ranked differently in
    /// the panel than it is in the conversation. Per sub-test: the current entry (an
    /// official result outranks a mock), a bounded history, the personal best, and the
    /// learner's OWN target from their goal — never a pass mark invented here.</para>
    ///
    /// <para>Nothing is estimated. An entry whose payload no longer parses is rendered
    /// with its extras null rather than dropped or guessed.</para>
    /// </summary>
    private static async Task<IResult> GetScoresAsync(
        HttpContext http,
        ICompanionMemoryService memory,
        ICompanionContextResolver contexts,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        var context = await contexts.ResolveAsync(userId, new CompanionContextEnvelope(), ct);
        var entries = await memory.GetCurrentAsync(userId, CompanionMemoryLayers.Learning, ct);
        var bySubtest = CompanionScoreProjection.GroupCurrentBySubtest(entries);

        var scores = CompanionScoreProjection.Subtests.Select(subtest =>
        {
            var list = bySubtest.GetValueOrDefault(subtest) ?? new List<CompanionMemoryEntry>();
            var numeric = list
                .Select(m => new { m, score = CompanionScoreProjection.ReadScore(m.DataJson) })
                .Where(x => x.score is not null)
                .ToList();
            var best = numeric.Count == 0 ? null : numeric.OrderByDescending(x => x.score!.Value).First();
            return new
            {
                subtest,
                // The learner's own stated target (F-005); null means "never set", which
                // the client must render as unknown rather than as zero.
                target = TargetFor(context, subtest),
                current = list.Count > 0 ? ProjectScoreEntry(list[0]) : null,
                history = list.Take(6).Select(ProjectScoreEntry).ToList(),
                best = best is null
                    ? null
                    : new
                    {
                        score = best.score,
                        on = best.m.RecordedAt.ToString("yyyy-MM-dd"),
                        wasOfficial = best.m.Kind == "official_result",
                        attemptsRecorded = numeric.Count,
                        // F-083 — one result is not yet a best to beat; the surface says so.
                        basis = numeric.Count >= 2 ? "multiple_results" : "single_result",
                    },
            };
        }).ToList();

        var updatedAt = bySubtest.Values
            .SelectMany(v => v)
            .Select(m => (DateTimeOffset?)m.RecordedAt)
            .Max();

        return Results.Ok(new { scores, updatedAt });
    }

    private static int? TargetFor(CompanionTurnContext context, string subtest) => subtest switch
    {
        "listening" => context.TargetListeningScore,
        "reading" => context.TargetReadingScore,
        "writing" => context.TargetWritingScore,
        "speaking" => context.TargetSpeakingScore,
        _ => null,
    };

    /// <summary>
    /// One confirmed score entry as the panel shows it. Official is the entry KIND
    /// (F-077), not a payload field — the kind is what the save path itself decided, so
    /// the two can never disagree. Every payload field is defensive: an entry written
    /// by an older shape yields nulls, never a fabricated value.
    /// </summary>
    private static object ProjectScoreEntry(CompanionMemoryEntry m)
    {
        string? testDate = null, source = null, evidence = null;
        if (!string.IsNullOrWhiteSpace(m.DataJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(m.DataJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (doc.RootElement.TryGetProperty("testDate", out var d) && d.ValueKind == JsonValueKind.String)
                        testDate = d.GetString();
                    if (doc.RootElement.TryGetProperty("source", out var s) && s.ValueKind == JsonValueKind.String)
                        source = s.GetString();
                    if (doc.RootElement.TryGetProperty("evidence", out var e) && e.ValueKind == JsonValueKind.String)
                        evidence = e.GetString();
                }
            }
            catch (JsonException)
            {
                // An unreadable payload leaves the extras null — never invents them.
            }
        }

        return new
        {
            score = CompanionScoreProjection.ReadScore(m.DataJson),
            official = m.Kind == "official_result",
            testDate,
            source,
            evidence,
            recordedAt = m.RecordedAt,
        };
    }

    /// <summary>
    /// The score preview the server is holding for this learner (F-008/F-090), across
    /// all their threads. Cross-thread on purpose: a learner who uploaded a score
    /// report in one conversation must not have to remember which thread it was to act
    /// on it. Values are rendered verbatim from the stored proposal — the panel cannot
    /// alter them — and an expired or unreadable proposal reads as none at all.
    /// </summary>
    private static async Task<IResult> GetPendingScoreProposalAsync(
        HttpContext http,
        OetLearner.Api.Services.AiTools.Tools.CompanionScoreProposalStore proposals,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        var (proposal, threadId) = await proposals.GetLatestForUserAsync(userId, ct);
        return Results.Ok(new
        {
            pending = proposal is null ? null : new
            {
                threadId,
                listening = proposal.Listening,
                reading = proposal.Reading,
                writing = proposal.Writing,
                speaking = proposal.Speaking,
                testDate = proposal.TestDate?.ToString("yyyy-MM-dd"),
                source = proposal.Source,
                evidence = proposal.Evidence,
                isOfficial = proposal.IsOfficial,
                // Fields the file did not yield confidently: shown as "could not read",
                // never as values (the proposal already dropped them at record time).
                needsTyping = proposal.UnconfirmedFields ?? Array.Empty<string>(),
                createdAt = proposal.CreatedAt,
            },
        });
    }

    /// <summary>
    /// Scores the learner typed themselves (F-007 baseline record).
    ///
    /// <para>These save directly because the learner is the author of the exact values
    /// — the confirm-before-save contract exists so a MODEL-proposed value never
    /// persists without a later explicit yes, and it is enforced for that path by
    /// <c>companion_confirm_scores</c>. The shared save path (memory kinds, provenance,
    /// official-result comparison) is identical either way.</para>
    /// </summary>
    private static async Task<IResult> SaveScoresAsync(
        CompanionScoresRequest request,
        HttpContext http,
        ICompanionContextResolver contexts,
        CompanionScoreConfirmationService scoreSaver,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        var invalid = ValidateScoresRequest(request);
        if (invalid is not null) return Results.BadRequest(invalid);

        var context = await contexts.ResolveAsync(userId, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled)
        {
            return Results.Json(new
            {
                code = "actions_disabled",
                message = "Companion actions are switched off for this account, so scores cannot be saved right now.",
            }, statusCode: 403);
        }

        var outcome = await scoreSaver.ApplyAsync(userId, request.ThreadId, new CompanionScoreSaveRequest(
            request.Listening, request.Reading, request.Writing, request.Speaking,
            ParseTestDate(request.TestDate), "learner_reported", request.IsOfficial, null), context, ct);

        return Results.Ok(new
        {
            saved = outcome.Saved,
            isOfficial = outcome.IsOfficial,
            result = outcome.Result,
        });
    }

    /// <summary>
    /// Applies the pending preview the panel is rendering (F-008/F-090 confirmation
    /// surface).
    ///
    /// <para>The proposal is re-read from the server at confirm time — the request
    /// carries only the thread id — so the values saved are the ones the server is
    /// holding, never whatever a client claims was shown. The Save click is the
    /// learner's explicit yes on exactly those values, and the proposal is consumed
    /// afterwards so it can never be applied twice.</para>
    /// </summary>
    private static async Task<IResult> ConfirmPendingScoresAsync(
        CompanionConfirmScoresRequest request,
        HttpContext http,
        ICompanionContextResolver contexts,
        OetLearner.Api.Services.AiTools.Tools.CompanionScoreProposalStore proposals,
        CompanionScoreConfirmationService scoreSaver,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        if (string.IsNullOrWhiteSpace(request.ThreadId))
        {
            return Results.BadRequest(new { code = "thread_required", message = "threadId is required." });
        }

        var context = await contexts.ResolveAsync(userId, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled)
        {
            return Results.Json(new
            {
                code = "actions_disabled",
                message = "Companion actions are switched off for this account, so scores cannot be saved right now.",
            }, statusCode: 403);
        }

        var proposal = await proposals.GetAsync(userId, request.ThreadId, ct);
        if (proposal is null)
        {
            return Results.NotFound(new
            {
                code = "no_proposal",
                message = "There is no pending score preview for this conversation — it may have expired or already been saved.",
            });
        }

        var outcome = await scoreSaver.ApplyAsync(userId, request.ThreadId, new CompanionScoreSaveRequest(
            proposal.Listening, proposal.Reading, proposal.Writing, proposal.Speaking,
            proposal.TestDate, proposal.Source, proposal.IsOfficial, proposal.Evidence), context, ct);

        await proposals.ConsumeAsync(userId, request.ThreadId, ct);

        return Results.Ok(new
        {
            saved = outcome.Saved,
            isOfficial = outcome.IsOfficial,
            journey = new { id = outcome.JourneyId, label = outcome.JourneyLabel },
            result = outcome.Result,
        });
    }

    /// <summary>
    /// Bounds identical to the chat tool's schema: OET sub-test scores run 100–500.
    /// At least one score or a test date is required, so an empty submission never
    /// writes a row that says nothing.
    /// </summary>
    private static object? ValidateScoresRequest(CompanionScoresRequest request)
    {
        foreach (var (name, value) in new (string, int?)[]
        {
            ("listening", request.Listening),
            ("reading", request.Reading),
            ("writing", request.Writing),
            ("speaking", request.Speaking),
        })
        {
            if (value is { } score && score is < 100 or > 500)
            {
                return new { code = "invalid_score", message = $"{name} must be between 100 and 500.", value = score };
            }
        }

        if (request.Listening is null && request.Reading is null && request.Writing is null
            && request.Speaking is null && string.IsNullOrWhiteSpace(request.TestDate))
        {
            return new { code = "no_scores", message = "Provide at least one sub-test score or a test date." };
        }

        if (!string.IsNullOrWhiteSpace(request.TestDate) && !DateOnly.TryParse(request.TestDate, out _))
        {
            return new { code = "invalid_test_date", message = "testDate must be a date (yyyy-MM-dd).", value = request.TestDate };
        }

        if (request.ThreadId is { Length: > 64 })
        {
            return new { code = "invalid_thread", message = "threadId is too long.", value = request.ThreadId };
        }

        return null;
    }

    private static DateOnly? ParseTestDate(string? value)
        => !string.IsNullOrWhiteSpace(value) && DateOnly.TryParse(value, out var parsed) ? parsed : null;

    /// <summary>
    /// POST /v1/companion/scores — values the learner typed themselves (F-007). Saving
    /// typed values immediately IS explicit confirmation: the learner authored the
    /// exact values, unlike a model-proposed preview which needs a later turn.
    /// </summary>
    public sealed record CompanionScoresRequest(
        int? Listening,
        int? Reading,
        int? Writing,
        int? Speaking,
        string? TestDate,
        bool IsOfficial,
        string? ThreadId);

    /// <summary>
    /// POST /v1/companion/scores/confirm — act on the server-held preview. Only the
    /// thread id crosses the wire; the values are re-read server-side at confirm time.
    /// </summary>
    public sealed record CompanionConfirmScoresRequest(string ThreadId);

    /// <summary>Deletes ONE memory entry (scoped memory control, F-047). Nothing
    /// else is touched — scores, exam dates and history in other entries stay.</summary>
    private static async Task<IResult> DeleteMemoryEntryAsync(
        HttpContext http,
        string entryId,
        OetLearner.Api.Services.Companion.ICompanionMemoryService memory,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();
        var deleted = await memory.DeleteAsync(userId, entryId, ct);
        return deleted ? Results.Ok(new { deleted = true }) : Results.NotFound();
    }

    /// <summary>
    /// The same rows as <c>GET /memory</c>, as a downloadable JSON file.
    /// Separate from the listing endpoint because "show me" and "give me a copy
    /// I can keep" are different acts: this one is what a learner exercising a
    /// data-portability request actually needs, and it is served as an
    /// attachment so it lands as a file rather than a wall of text.
    /// </summary>
    private static async Task<IResult> ExportMemoryAsync(
        HttpContext http,
        LearnerDbContext db,
        OetLearner.Api.Services.Companion.ICompanionMemoryService memory,
        OetLearner.Api.Services.Companion.IErrorDnaService errorDna,
        OetLearner.Api.Services.Companion.ICompanionJourneyService journeys,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        var allMemories = await memory.ExportAsync(userId, ct);
        var errorEntries = await errorDna.TopWeaknessesAsync(userId, 200, ct);
        var journeyRows = await journeys.GetHistoryAsync(userId, ct);

        var notes = await db.UserNotes
            .AsNoTracking()
            .Where(n => n.UserId == userId
                        && n.CreatedByFeatureCode != null
                        && CompanionFeatureCodes.Contains(n.CreatedByFeatureCode))
            .OrderBy(n => n.CreatedAt)
            .Select(n => new
            {
                id = n.Id,
                title = n.Title,
                body = n.BodyMarkdown,
                createdByFeatureCode = n.CreatedByFeatureCode,
                createdAt = n.CreatedAt,
                updatedAt = n.UpdatedAt,
            })
            .ToListAsync(ct);

        var bookmarks = await (
            from b in db.RecallBookmarks.AsNoTracking()
            join t in db.VocabularyTerms.AsNoTracking() on b.VocabularyTermId equals t.Id into tj
            from t in tj.DefaultIfEmpty()
            where b.UserId == userId
                  && b.CreatedByFeatureCode != null
                  && CompanionFeatureCodes.Contains(b.CreatedByFeatureCode)
            orderby b.CreatedAt
            select new
            {
                id = b.Id,
                term = t != null ? t.Term : b.VocabularyTermId,
                definition = t != null ? t.Definition : null,
                createdByFeatureCode = b.CreatedByFeatureCode,
                createdAt = b.CreatedAt,
            })
            .ToListAsync(ct);

        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            exportedAt = DateTimeOffset.UtcNow,
            // No user id, email or name: the learner already knows who they are,
            // and a file that identifies them is a file that leaks if forwarded.
            notes,
            bookmarks,
            memories = allMemories.Select(m => new
            {
                layer = m.Layer,
                kind = m.Kind,
                subtest = m.Subtest,
                content = m.Content,
                confirmedAt = m.ConfirmedAt,
                supersededAt = m.SupersededAt,
                recordedAt = m.RecordedAt,
                provenanceType = m.ProvenanceType,
            }),
            errorDna = errorEntries.Select(w => new
            {
                category = w.Category,
                subtest = w.Subtest,
                pattern = w.Pattern,
                evidenceCount = w.EvidenceCount,
                mastery = w.MasteryScore,
                firstSeenAt = w.FirstSeenAt,
                lastSeenAt = w.LastSeenAt,
            }),
            journeys = journeyRows.Select(j => new
            {
                label = j.Label,
                startedAt = j.StartedAt,
                endedAt = j.EndedAt,
                outcome = j.Outcome,
                isActive = j.IsActive,
            }),
            // ── The rest of the P03 inventory: what else the companion holds ──
            availability = await db.CompanionAvailabilities.AsNoTracking()
                .Where(a => a.UserId == userId)
                .Select(a => new
                {
                    a.DailyMinutesJson,
                    a.NightShiftDaysJson,
                    a.LongDayShiftDaysJson,
                    a.TravelMode,
                    a.TravelModeMinutesPerDay,
                    a.TravelUntil,
                    a.PreferredStudyTime,
                })
                .FirstOrDefaultAsync(ct),
            preferences = await db.CompanionPreferences.AsNoTracking()
                .Where(p => p.UserId == userId)
                .Select(p => new
                {
                    teachingStyle = p.TeachingStyle.ToString(),
                    depth = p.Depth.ToString(),
                    englishOnly = p.EnglishOnly,
                    languageMode = p.LanguageMode.ToString().ToLowerInvariant(),
                    preferWorkedExamples = p.PreferWorkedExamples,
                    p.UpdatedAt,
                })
                .FirstOrDefaultAsync(ct),
            handoffSummaries = await db.CompanionHandoffs.AsNoTracking()
                .Where(h => h.UserId == userId)
                .OrderBy(h => h.CreatedAt)
                .Select(h => new
                {
                    h.Route,
                    h.Status,
                    h.Summary,
                    h.CreatedAt,
                })
                .ToListAsync(ct),
            pendingProposals = await db.CompanionPendingProposals.AsNoTracking()
                .CountAsync(p => p.UserId == userId, ct),
            inventory = new
            {
                includes = new[] { "notes", "bookmarks", "memories", "errorDna", "journeys", "availability", "preferences", "handoffSummaries", "pendingProposals" },
                excluded = "original graded attempts, payments and audit records live in their own systems and are never companion data; chat transcripts export from the conversation itself",
            },
        }, new JsonSerializerOptions { WriteIndented = true });

        return Results.File(payload, "application/json", "companion-memory.json");
    }

    private static async Task<IResult> DeleteNoteAsync(
        string noteId,
        HttpContext http,
        LearnerDbContext db,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        // Scoped by UserId as well as id: an id from another learner must read as
        // "not found", never as a successful delete.
        var deleted = await db.UserNotes
            .Where(n => n.Id == noteId
                        && n.UserId == userId
                        && n.CreatedByFeatureCode != null
                        && CompanionFeatureCodes.Contains(n.CreatedByFeatureCode))
            .ExecuteDeleteAsync(ct);

        return deleted == 0 ? Results.NotFound() : Results.NoContent();
    }

    private static async Task<IResult> DeleteBookmarkAsync(
        string bookmarkId,
        HttpContext http,
        LearnerDbContext db,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        var deleted = await db.RecallBookmarks
            .Where(b => b.Id == bookmarkId
                        && b.UserId == userId
                        && b.CreatedByFeatureCode != null
                        && CompanionFeatureCodes.Contains(b.CreatedByFeatureCode))
            .ExecuteDeleteAsync(ct);

        return deleted == 0 ? Results.NotFound() : Results.NoContent();
    }

    private static async Task<IResult> ResetMemoryAsync(
        HttpContext http,
        LearnerDbContext db,
        OetLearner.Api.Services.Companion.ICompanionCalendarService calendar,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        // scope=learned (default) clears what the companion LEARNED. scope=all also
        // clears learner-authored planning data (journeys, availability). Preferences
        // have their own reset (DELETE /preferences); handoff summaries and original
        // graded attempts / payment & audit records are deliberately RETAINED — the
        // response says so, so the visible description can never drift from the code.
        var scope = http.Request.Query["scope"].FirstOrDefault()?.Trim().ToLowerInvariant();
        if (scope is not (null or "" or "learned" or "all"))
        {
            return Results.BadRequest(new { code = "unknown_scope", message = "scope must be 'learned' or 'all'.", value = scope });
        }
        var includePlanning = scope == "all";

        var notes = await db.UserNotes
            .Where(n => n.UserId == userId
                        && n.CreatedByFeatureCode != null
                        && CompanionFeatureCodes.Contains(n.CreatedByFeatureCode))
            .ExecuteDeleteAsync(ct);

        var bookmarks = await db.RecallBookmarks
            .Where(b => b.UserId == userId
                        && b.CreatedByFeatureCode != null
                        && CompanionFeatureCodes.Contains(b.CreatedByFeatureCode))
            .ExecuteDeleteAsync(ct);

        // ── Derived companion data (owner-visible defect, 2026-10-09) ──
        //
        // This endpoint previously deleted only notes and bookmarks and then reported success,
        // which was wrong in two ways. It left the two stores that actually hold what the
        // companion has learned about a person — structured learning memory and Error DNA —
        // completely untouched, and the Documentation Center claimed the endpoint "resets all
        // of it". A learner exercising their deletion right was told their companion memory had
        // been reset while the derived profile survived.
        //
        // Both are user-scoped rows with no shared dependents, so a direct scoped delete is the
        // honest implementation. Error DNA previously had no delete path anywhere, which is why
        // this is not merely a partial-cleanup bug: there was no other way to remove it.
        var memories = await db.CompanionMemoryEntries
            .Where(m => m.UserId == userId)
            .ExecuteDeleteAsync(ct);

        var errorDna = await db.ErrorDnaEntries
            .Where(e => e.UserId == userId)
            .ExecuteDeleteAsync(ct);

        // Occurrence provenance is part of the Error DNA record: leaving it behind
        // would make a future same-pattern submission read as "already fed" and
        // silently not count after a reset.
        var errorDnaOccurrences = await db.ErrorDnaOccurrences
            .Where(o => o.UserId == userId)
            .ExecuteDeleteAsync(ct);

        // Pending consequential proposals are exactly what a reset must clear: an
        // unconfirmed preview surviving a "delete everything about me" would let a
        // later confirm save data the learner believed was gone.
        var pendingProposals = await db.CompanionPendingProposals
            .Where(p => p.UserId == userId)
            .ExecuteDeleteAsync(ct);

        var journeys = 0;
        var availability = 0;
        var calendarConnections = 0;
        if (includePlanning)
        {
            journeys = await db.CompanionJourneys
                .Where(j => j.UserId == userId)
                .ExecuteDeleteAsync(ct);

            availability = await db.CompanionAvailabilities
                .Where(a => a.UserId == userId)
                .ExecuteDeleteAsync(ct);

            // A connected Google Calendar is planning data too (F-117): revoke the token at Google
            // and delete the connection row (which holds the connected e-mail address).
            await calendar.DisconnectAsync(userId, ct);
            calendarConnections = await db.CompanionCalendarConnections
                .Where(c => c.UserId == userId)
                .ExecuteDeleteAsync(ct);
        }

        return Results.Ok(new
        {
            scope = includePlanning ? "all" : "learned",
            notesDeleted = notes,
            bookmarksDeleted = bookmarks,
            memoriesDeleted = memories,
            errorDnaDeleted = errorDna,
            errorDnaOccurrencesDeleted = errorDnaOccurrences,
            pendingProposalsDeleted = pendingProposals,
            journeysDeleted = journeys,
            availabilityDeleted = availability,
            calendarConnectionsDeleted = calendarConnections,
            retained = new
            {
                preferences = "kept — reset separately with DELETE /v1/companion/preferences",
                handoffSummaries = "kept — staff-facing records of real requests",
                gradedAttemptsAndPayments = "always kept — assessment history and payment/audit obligations are never companion data",
            },
        });
    }

    private static string ResolvePersona(IConfiguration configuration)
    {
        // The persona name is the admin tunable sami.persona_name; the parameter is kept so callers stay unchanged.
        var configured = OetLearner.Api.Services.TunableConfig.Tunables.SamiPersonaName.Value;
        return string.IsNullOrWhiteSpace(configured)
            ? CompanionPromptComposer.DefaultPersona
            : configured.Trim();
    }

    /// <summary>
    /// F-112 — checkout-return resolution. The ref is server-owned: it resolves
    /// ONLY with the caller's user id in the filter, so a foreign, cancelled or
    /// invented reference reads as 404 and executes nothing. The access decision
    /// is polled from the AUTHORITATIVE resolver (never from the checkout), the
    /// same thread id is restored for the client, and a pending manual approval
    /// stays pending — the response reports the live decision, it never grants
    /// one. Marking returned is idempotent: a duplicate call answers identically.
    /// </summary>
    private static async Task<IResult> GetCheckoutReturnAsync(
        HttpContext http,
        Guid @ref,
        LearnerDbContext db,
        ICompanionFeatureFlags flags,
        ICompanionAccessResolver access,
        TimeProvider clock,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        // Ownership in the filter: another learner's continuation is
        // indistinguishable from one that does not exist.
        var continuation = await db.CompanionCheckoutContinuations
            .FirstOrDefaultAsync(c => c.Id == @ref && c.UserId == userId, ct);
        if (continuation is null)
        {
            return Results.NotFound(new
            {
                code = "continuation_not_found",
                message = "No checkout return reference found for this account. Nothing was executed.",
            });
        }

        // The AUTHORITATIVE decision — the same master flag and access resolver
        // the session gate uses, reading live fulfilment; never the checkout's
        // own word.
        var enabled = await flags.IsEnabledAsync(ct);
        var decision = enabled
            ? await access.ResolveAsync(userId, ct)
            : new CompanionAccessDecision(
                false,
                CompanionAccessReasons.CompanionDisabled,
                null,
                null,
                null);

        if (continuation.State != "returned")
        {
            continuation.State = "returned";
            continuation.ReturnedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }

        return Results.Ok(new
        {
            continuationRef = @ref,
            threadId = continuation.ThreadId,
            blockedNeed = continuation.BlockedNeed,
            // The free trial can chat but is not the purchase being returned from: full Sami is not restored.
            restored = decision.CanChat && decision.FreeTrial is not { TextOnly: true },
            access = new
            {
                canChat = decision.CanChat,
                reason = decision.Reason,
                source = decision.Source,
                planCode = decision.PlanCode,
                planName = decision.PlanName,
            },
            pendingApproval = !decision.CanChat || decision.FreeTrial is { TextOnly: true },
            instruction = decision.CanChat && decision.FreeTrial is not { TextOnly: true }
                ? "The purchase grants access — the same conversation continues where it stopped."
                : "Access is not granted yet (the reason field says why — e.g. a manual approval still pending). The conversation stays open, but nothing is unlocked.",
        });
    }

    /// <summary>
    /// P11 — the learner's verdict on one companion message: thumbs up/down or a
    /// report. PII-minimal (ids only, no message text). A report opens the triage
    /// path; the learner's own history is readable at GET /feedback/mine.
    /// </summary>
    private static async Task<IResult> PostFeedbackAsync(
        HttpContext http,
        CompanionFeedbackRequest request,
        LearnerDbContext db,
        ISamiWordingCache wordings,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        var verdict = request.Verdict?.Trim().ToLowerInvariant();
        if (verdict is not ("up" or "down" or "report"))
            return Results.BadRequest(new { code = "unknown_verdict", message = "verdict must be up, down or report." });

        var threadId = request.ThreadId?.Trim() ?? string.Empty;
        var messageId = request.MessageId?.Trim() ?? string.Empty;
        if (threadId.Length == 0 || threadId.Length > 64 || messageId.Length == 0 || messageId.Length > 64)
            return Results.BadRequest(new { code = "ids_invalid", message = "threadId and messageId are required (64 characters at most)." });

        // A learner can only comment on their own conversation: the feedback queue is
        // read by admins and joined to navigation telemetry, so ids must be real.
        var ownsThread = await db.AiAssistantThreads
            .AsNoTracking()
            .AnyAsync(t => t.Id == threadId && t.UserId == userId, ct);
        if (!ownsThread)
            return Results.NotFound(new { code = "thread_not_found", message = "That conversation could not be found." });

        var comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
        if (comment is { Length: > 1024 }) comment = comment[..1024];

        var row = new CompanionMessageFeedback
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ThreadId = threadId,
            MessageId = messageId,
            Verdict = verdict,
            Comment = comment,
            TriageStatus = "open",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.CompanionMessageFeedbacks.Add(row);
        await db.SaveChangesAsync(ct);

        // A wrong-link report stops the wording that produced the link from serving anyone
        // else (hybrid matching remembers resolved wordings; a reported one must not repeat).
        // Best effort: the report itself is already saved and must never fail on this.
        if (verdict == "report"
            && comment is not null
            && comment.StartsWith("wrong_link", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                await wordings.RejectForReportAsync(threadId, messageId, ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Swallowed on purpose; see above.
            }
        }

        return Results.Ok(new
        {
            feedbackId = row.Id,
            verdict = row.Verdict,
            triageStatus = row.TriageStatus,
            triagePath = verdict == "report"
                ? "A report opens a review ticket; escalate by asking Sami for a tutor/support handoff if you want a human reply."
                : null,
        });
    }

    private static async Task<IResult> GetMyFeedbackAsync(
        HttpContext http,
        LearnerDbContext db,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        var rows = await db.CompanionMessageFeedbacks.AsNoTracking()
            .Where(f => f.UserId == userId)
            .OrderByDescending(f => f.CreatedAt)
            .Take(50)
            .Select(f => new
            {
                f.Id,
                f.ThreadId,
                f.MessageId,
                f.Verdict,
                f.TriageStatus,
                f.CreatedAt,
            })
            .ToListAsync(ct);
        return Results.Ok(new { rows });
    }

    /// <summary>F-042 — what the provenance column means, in one word a learner can
    /// read. Unknown provenance stays "recorded" rather than guessing a source.</summary>
    private static string SupportLabel(string? provenanceType) => provenanceType?.Trim().ToLowerInvariant() switch
    {
        "chat" => "told in chat",
        "result" or "upload" => "from a document you shared",
        "attempt" => "from your completed work",
        "tutor_note" => "from your tutor",
        "system_event" => "from platform activity",
        _ => "recorded",
    };

    /// <summary>
    /// F-082 — consolidated cross-subtest timing from the learner's OWN completed
    /// attempts. Raw seconds are comparable only within a subtest (papers differ in
    /// length), so per-question figures are shown only for the fixed 42-question
    /// Listening/Reading formats and everything else reports durations with
    /// <c>comparable: false</c>. A sub-test with no completed attempts reports an
    /// explicit "no data" — never a fabricated pace.
    /// </summary>
    private static async Task<IResult> GetTimingAnalyticsAsync(
        HttpContext http,
        LearnerDbContext db,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        var since = DateTimeOffset.UtcNow.AddDays(-180);
        var rows = await db.Attempts.AsNoTracking()
            .Where(a => a.UserId == userId
                        && a.State == AttemptState.Completed
                        && a.CompletedAt != null
                        && a.CompletedAt >= since
                        && a.ElapsedSeconds > 0)
            .OrderBy(a => a.CompletedAt)
            .Select(a => new { a.SubtestCode, a.ElapsedSeconds, a.CompletedAt })
            .ToListAsync(ct);

        static int? Median(IReadOnlyList<int> values)
        {
            if (values.Count == 0) return null;
            var sorted = values.OrderBy(v => v).ToList();
            return sorted[sorted.Count / 2];
        }

        var subtests = rows
            .GroupBy(r => r.SubtestCode.ToLowerInvariant())
            .Select(g =>
            {
                var elapsed = g.Select(r => r.ElapsedSeconds).ToList();
                var fixedFormat = g.Key is "listening" or "reading";
                return new
                {
                    subtest = g.Key,
                    attempts = g.Count(),
                    latestElapsedSeconds = g.Last().ElapsedSeconds,
                    medianElapsedSeconds = Median(elapsed),
                    fastestElapsedSeconds = elapsed.Min(),
                    slowestElapsedSeconds = elapsed.Max(),
                    // 42 questions is the fixed official paper length, so seconds per
                    // question is a like-for-like figure here and nowhere else.
                    medianSecondsPerQuestion = fixedFormat ? Median(elapsed) / 42m : (decimal?)null,
                    comparablePerQuestion = fixedFormat,
                };
            })
            .OrderBy(x => x.subtest)
            .ToList();

        return Results.Ok(new
        {
            windowDays = 180,
            subtests,
            missing = new[] { "listening", "reading", "writing", "speaking" }
                .Where(s => !subtests.Any(x => x.subtest == s))
                .Select(s => new { subtest = s, reason = "no completed attempts with recorded timing in the window" }),
            note = "Seconds are comparable within a subtest across attempts, not between sub-tests: papers differ in length and nature. Writing and Speaking report durations only.",
        });
    }

    /// <summary>
    /// F-075 — the learner's test-day checklist: the platform's canonical items plus
    /// the learner's own done flags, persisted as companion memory so it survives
    /// devices and follows the normal reset/export rules. The items are generic
    /// preparation prompts (ID documents, route, timings, rest) — no official rule
    /// is claimed that the platform cannot cite.
    /// </summary>
    private static readonly (string Id, string Label)[] TestDayChecklistItems =
    [
        ("id_documents", "ID documents and admission details ready"),
        ("travel_route", "Travel route and journey time planned"),
        ("test_time", "Test date, arrival time and room confirmed"),
        ("alarms", "Alarms set for the morning"),
        ("materials", "Allowed materials checked and packed"),
        ("rest", "An early night the day before"),
    ];

    private static async Task<IResult> GetTestDayChecklistAsync(
        HttpContext http,
        OetLearner.Api.Services.Companion.ICompanionMemoryService memory,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        var done = await LoadChecklistDoneAsync(memory, userId, ct);
        return Results.Ok(new
        {
            items = TestDayChecklistItems.Select(i => new
            {
                id = i.Id,
                label = i.Label,
                done = done.TryGetValue(i.Id, out var isDone) && isDone,
            }),
        });
    }

    private static async Task<IResult> SaveTestDayChecklistAsync(
        HttpContext http,
        OetLearner.Api.Services.Companion.ICompanionMemoryService memory,
        TestDayChecklistRequest request,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        var known = TestDayChecklistItems.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var clean = request.Done
            .Where(kv => known.Contains(kv.Key))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        var payload = System.Text.Json.JsonSerializer.Serialize(clean);

        // One current entry per (layer, kind): RecordAsync supersedes the previous
        // state, and the learner authored it, so it is confirmed on write.
        await memory.RecordAsync(userId, OetLearner.Api.Domain.CompanionMemoryLayers.Learning,
            "test_day_checklist", "general",
            $"test-day checklist: {clean.Count(kv => kv.Value)} of {TestDayChecklistItems.Length} done",
            payload, "chat", null, DateTimeOffset.UtcNow, ct);

        return Results.Ok(new
        {
            items = TestDayChecklistItems.Select(i => new
            {
                id = i.Id,
                label = i.Label,
                done = clean.TryGetValue(i.Id, out var isDone) && isDone,
            }),
        });
    }

    private static async Task<Dictionary<string, bool>> LoadChecklistDoneAsync(
        OetLearner.Api.Services.Companion.ICompanionMemoryService memory, string userId, CancellationToken ct)
    {
        var entries = await memory.GetCurrentAsync(userId, OetLearner.Api.Domain.CompanionMemoryLayers.Learning, ct);
        var entry = entries.FirstOrDefault(m => m.Kind == "test_day_checklist");
        if (string.IsNullOrWhiteSpace(entry?.DataJson)) return [];
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, bool>>(entry.DataJson) ?? [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }
}

/// <summary>F-075 — the learner's own done flags for the canonical test-day items.</summary>
public sealed record TestDayChecklistRequest(IReadOnlyDictionary<string, bool> Done);

/// <summary>P11 — the learner's verdict on one companion message.</summary>
public sealed record CompanionFeedbackRequest(
    string? ThreadId,
    string? MessageId,
    string? Verdict,
    string? Comment = null);

/// <summary>Teaching-style update. Enum names are sent as strings so the wire
/// format survives a reordering of the enum. <paramref name="LanguageMode"/> is the
/// F-010 explicit reply language (mixed/english/arabic); when omitted the legacy
/// <paramref name="EnglishOnly"/> flag decides. The F-051/F-053 tutoring modes are
/// nullable: null = "not sent this save", never a silent flip.</summary>
public sealed record CompanionPreferenceRequest(
    string TeachingStyle,
    string Depth,
    bool EnglishOnly,
    bool PreferWorkedExamples,
    string? LanguageMode = null,
    bool? ExaminerMode = null,
    bool? MethodologyEmphasis = null,
    bool? ProgressNotificationsEnabled = null);
