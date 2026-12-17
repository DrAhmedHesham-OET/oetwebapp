using System.Text.Json;
using System.Text.Json.Nodes;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai.Review;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.Speaking;

/// <summary>
/// Secondary reviewer of a Speaking grade (<c>speaking.grade.review</c>): after Claude (Max) has graded, GPT-6.1 Sol on the
/// Codex subscription route re-reads the same transcript and Claude's grade and returns a corrected grade in the same JSON schema.
/// Runs through the SHARED reviewer pipeline (<see cref="SharedReviewerRunner"/> + <see cref="CodexReviewerGate"/>), so
/// Writing and Speaking reviews share one bounded capacity limit, wait FIFO, and one automatic fallback: when Codex cannot
/// take or complete the review inside its bounded budgets (saturated lane, quota, unavailable, timeout, retries exhausted)
/// the SAME review prompt runs on the configured API reviewer route instead. Bounded and best effort: the reviewer can move
/// a criterion score by at most one band and it never blocks or fails a grade - if BOTH routes fail, Claude's grade stands
/// untouched and the trace records why. Works on the completion text so the classic and v1.1 assessors share it unchanged.
/// </summary>
public static class SpeakingGradeReviewer
{
    // v2 (8 Oct 2026): the reviewer may no longer move a score for accent or pronunciation (owner guardrail: a noticeable
    // first-language accent is not a penalty while the candidate is easily understood), nor lower two criteria for one event.
    // v3 (19 Oct 2026, owner calibration directive): the review runs in BOTH directions against a realistic OET standard. In the
    // 19 Oct 2026 pilot the reviewer (Claude again, the Codex route being unavailable) changed 1 of 81 criterion scores across 9
    // grades, because it was only asked to find scores the transcript does not support.
    // v4 (19 Oct 2026, second pass): the same range guard as the grader.
    // v5 (19 Nov 2026, owner handover "Speaking AI critical scoring fixes"): the reviewer applies the same "do not penalise valid
    // communication" guardrails as the grader (recognised empathy, scenario-appropriate openings, routine results, either order of
    // concerns and recap, "immunisation", timing) and corrects a score or rationale lowered on those grounds.
    public const string TemplateId = "speaking.grade.review.v5";

    internal const string Instructions = """

        ── SECONDARY REVIEW ──
        You are the second assessor. The grade above was produced by a first assessor. Re-read the transcript and the rubric,
        then return the SAME JSON object and schema, corrected only where the first grade is wrong in EITHER direction: a score
        the transcript does not support (too high), a score below the band the transcript clearly earns (too low), a rationale that
        misreads it, or an evidence quote that is not in the transcript. Change a score only with transcript evidence, and by no more
        than one band. If the grade is right, return it unchanged. JSON only.

        Guardrails for this review (they bind you as they bound the first assessor):
          * Do not use a native-speaker standard. A noticeable first-language accent is never a reason to change a score while
            the candidate is easily understood. Accent is not a Grammar or Appropriateness problem either.
          * The transcript is automatic speech recognition. An odd or misspelt word may be a recognition error caused by accent
            or audio quality; do not change a score for it unless the candidate's wording is clearly wrong across several turns
            or the patient reacts to it.
          * Never change Intelligibility when an ACOUSTIC EVIDENCE block is present (it is final). When there is none, change it
            only if the patient visibly asks the candidate to repeat or clarify.
          * One event counts against one criterion only. A hesitation, repetition, filler, restart or self-correction is Fluency
            evidence only; never lower Grammar or Intelligibility for it. A missed patient cue is one event: it lowers the one
            criterion it most directly evidences, and another only with separate, independent evidence.
          * Judge against a realistic OET standard, not an ideal one. OET candidates are international healthcare professionals; a
            Grade B candidate does not need native-level English, perfect grammar, zero fillers or flawless technique. Normal
            non-native hesitation, fillers, restarts and self-correction in a candidate who sustains the consultation are
            occasional features, not a reason to lower Fluency from 5. The card's tasks are guides, not a checklist.
          * Check the top bands as carefully as the bottom ones. A candidate who meets a criterion's descriptor earns that band
            even when the performance is not perfect: raise a score the transcript clearly supports as readily as you would lower
            one it does not, in particular a clinical communication criterion whose indicators are met consistently with only
            minor lapses (3, Adept). Do not award a higher band without transcript evidence, and do not lower one for imperfection alone.
            The realistic standard is about hesitation, accent and technique, not range: do not raise Appropriateness of language or
            Resources of grammar and expression to 5 unless the range is wide and used flexibly; restricted range lacking complexity is a 4.
        """ + "\n" + SpeakingScoringGuardrails.ReviewerBlock;

    /// <summary>
    /// Reviews one primary Speaking grade through the shared reviewer pipeline. <paramref name="assessmentId"/> is the
    /// session/exam id for queue logs; <paramref name="options"/> defaults to the startup-configured shared policy
    /// (tests pass their own bounded policy). Returns Claude's grade untouched when both reviewer routes fail
    /// (never fails the grade, never waits on a Codex quota reset).
    /// </summary>
    public static async Task<SpeakingReviewResult> ReviewAsync(
        IAiGatewayService gateway,
        AiGatewayRequest primaryRequest,
        AiGatewayResult primary,
        ILogger logger,
        CancellationToken ct,
        string assessmentId = "speaking_session",
        SharedReviewerOptions? options = null,
        OetLearner.Api.Services.AiPipeline.AiPipelinePlan? plan = null)
    {
        var shared = options ?? SharedReviewerOptions.Current;
        // Owner-saved steps: which Codex accounts / the API step run, their models and their order (absent =
        // legacy two-step). Subscription-account rotation (owner directive 2026-10-10) may have permuted
        // the Codex accounts of this plan in memory before it got here; the first Codex account that answers wins.
        var codexHops = SharedReviewerRunner.SubscriptionCodexHops(plan);
        var apiHop = plan?.Hops.FirstOrDefault(h => OetLearner.Api.Services.AiPipeline.SubscriptionAccountGroups.GroupOf(h.Provider) is null);
        var codexOn = plan is null || codexHops.Count > 0;
        var apiOn = plan is null || apiHop is not null;
        var apiFirst = codexHops.Count > 0 && apiHop is not null && apiHop.Index < codexHops[0].Index;
        var codexModel = codexHops.Count > 0 && !string.IsNullOrWhiteSpace(codexHops[0].Model)
            ? codexHops[0].Model!
            : WritingSubscriptionProviders.CodexModel;
        var apiProvider = apiHop?.Provider ?? shared.ApiFallbackProvider;
        var apiModel = string.IsNullOrWhiteSpace(apiHop?.Model) ? shared.ApiFallbackModel : apiHop!.Model;
        var template = ReviewRequest(primaryRequest);
        // The backup reviewer account (admin ai.reviewer_backup_provider), asked only when every step above failed.
        var backupProvider = SharedReviewerRunner.BackupProvider();

        try
        {
            var (result, info) = await SharedReviewerRunner.RunAsync(
                shared,
                CodexReviewerGate.Default,
                "speaking",
                assessmentId,
                async token =>
                {
                    if (codexHops.Count == 0) throw new InvalidOperationException("The reviewer stage has no Codex account step.");
                    Exception? lastHop = null;
                    foreach (var hop in codexHops)
                    {
                        for (var attempt = 1; ; attempt++)
                        {
                            // Each account gets its own window: one slow account must not leave the next one nothing.
                            using var hopWindow = CancellationTokenSource.CreateLinkedTokenSource(token);
                            hopWindow.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, shared.CodexAttemptSeconds)));
                            try
                            {
                                return await AttemptAsync(
                                    gateway,
                                    template,
                                    primary,
                                    hop.Provider,
                                    string.IsNullOrWhiteSpace(hop.Model) ? codexModel : hop.Model,
                                    hopWindow.Token);
                            }
                            catch (Exception ex) when (SpeakingGradeChain.IsFailoverable(ex, token))
                            {
                                lastHop = ex;
                                // A sidecar's start-up blip (502 / network, e.g. Codex's ChatGPT apps service) usually clears on
                                // the next call (23 Oct 2026); an expired login or spent quota does not, so those move on at once.
                                if (attempt == 1 && ex is AiProviderHttpException
                                    {
                                        ErrorClass: AiProviderErrorClass.Network or AiProviderErrorClass.ServerError or AiProviderErrorClass.Overloaded,
                                    })
                                {
                                    logger.LogWarning("Speaking reviewer hop {Provider} failed transiently; retrying it once.", hop.Provider);
                                    continue;
                                }

                                // One account out of quota (or down): the next Codex account runs inside this
                                // same phase, then the runner's API fallback takes over.
                                logger.LogWarning(
                                    "Speaking reviewer hop {Provider} failed ({ErrorType}); trying the next Codex account.",
                                    hop.Provider, ex.GetType().Name);
                                break;
                            }
                        }
                    }

                    throw lastHop ?? new InvalidOperationException("Every Codex account failed for this review.");
                },
                token => AttemptAsync(gateway, template, primary, apiProvider, apiModel, token),
                logger,
                ct,
                codexEnabled: codexOn,
                apiEnabled: apiOn,
                apiFirst: apiFirst,
                codexHopCount: codexHops.Count,
                backup: backupProvider is null
                    ? null
                    : token => AttemptAsync(gateway, template, primary, backupProvider,
                        OetLearner.Api.Services.TunableConfig.Tunables.AiReviewerApiFallbackModel.Value, token));

            // The account that actually answered (set per attempt) wins; the runner's FinalProvider names only the
            // first Codex account, which would credit every success to account 1.
            return result with { Trace = result.Trace with { Provider = result.Trace.Provider ?? info.FinalProvider, FallbackReason = info.FallbackReason } };
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            logger.LogWarning("Speaking review skipped ({ErrorType}); keeping the primary grade.", ex.GetType().Name);
            // With the API step off, a Codex failure means no independent review this time: said explicitly, never reported as reviewed.
            return new SpeakingReviewResult(
                primary.Completion,
                new SpeakingReviewTrace(apiOn ? "failed" : "unavailable", null, ScoresOf(primary.Completion) ?? new Dictionary<string, int>(), null, [],
                    FallbackReason: apiOn ? null : "independent_review_unavailable"));
        }
    }

    /// <summary>The reviewer request for one route: Claude's grade plus the review instructions, pinned per attempt.</summary>
    private static AiGatewayRequest ReviewRequest(AiGatewayRequest primaryRequest) => primaryRequest with
    {
        MaxTokens = OetLearner.Api.Services.TunableConfig.Tunables.SpeakingReviewMaxTokens.Value,
        FeatureCode = AiFeatureCodes.SpeakingGradeReview,
        PromptTemplateId = TemplateId,
        // Reviews a grade the learner already holds: no credit movement, no plan-feature gate.
        FreeSampleGrant = true,
    };

    private static async Task<SpeakingReviewResult> AttemptAsync(
        IAiGatewayService gateway,
        AiGatewayRequest template,
        AiGatewayResult primary,
        string providerCode,
        string model,
        CancellationToken token)
    {
        // The per-attempt wall-clock budget is the shared runner's (CodexAttemptSeconds); the token arrives with it.
        var review = await gateway.CompleteAsync(template with
        {
            UserInput = template.UserInput + "\n\n── FIRST ASSESSOR'S GRADE ──\n" + primary.Completion + Instructions,
            Provider = providerCode,
            Model = model,
        }, token);

        var resolvedModel = string.IsNullOrWhiteSpace(review.ResolvedModel) ? model : review.ResolvedModel.Trim();
        var proposals = Proposals(primary.Completion, review.Completion);
        if (!string.Equals(OetLearner.Api.Services.TunableConfig.Tunables.SpeakingReviewMode.Value, "apply", StringComparison.OrdinalIgnoreCase))
        {
            // Advisory (owner decision 23 Oct 2026): record what the reviewer proposed and why; the candidate keeps the first grade.
            var advisory = BuildTrace(primary.Completion, review.Completion, null, resolvedModel);
            return new SpeakingReviewResult(primary.Completion, advisory with
            {
                Status = advisory.ReviewerScores is null ? "failed" : proposals.Count > 0 ? "advisory" : "unchanged",
                Provider = providerCode,
                Proposals = proposals,
                Mode = "advisory",
            });
        }

        var merged = Merge(primary.Completion, review.Completion);
        return new SpeakingReviewResult(
            merged ?? primary.Completion,
            BuildTrace(primary.Completion, review.Completion, merged, resolvedModel) with { Provider = providerCode, Proposals = proposals, Mode = "apply" });
    }

    /// <summary>Every criterion where the reviewer's score differs from the first assessor's, with the reviewer's own rationale and
    /// quotes: the audit record of what it proposed and why, whether or not the move was applied.</summary>
    internal static List<SpeakingReviewProposal> Proposals(string? primaryJson, string? reviewJson)
    {
        var list = new List<SpeakingReviewProposal>();
        if (Parse(primaryJson)?["criterionScores"] is not JsonObject pc || Parse(reviewJson)?["criterionScores"] is not JsonObject rc) return list;
        foreach (var (name, rNode) in rc)
        {
            if (!pc.TryGetPropertyValue(name, out var pNode) || ScoreOf(pNode) is not { } from || ScoreOf(rNode) is not { } proposed || from == proposed) continue;
            var ro = rNode as JsonObject;
            var rationale = ro?["rationale"] is JsonValue rv && rv.TryGetValue<string>(out var text) ? text : null;
            var quotes = ro?["evidenceQuotes"] is JsonArray qa
                ? qa.Select(q => q is JsonValue qv && qv.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToList()
                : new List<string>();
            list.Add(new SpeakingReviewProposal(SpeakingAiAssessmentService.CanonicalCriterionCode(name), from, proposed, rationale, quotes));
        }

        return list;
    }

    /// <summary>What the review did: <c>ran</c> (it moved at least one criterion), <c>unchanged</c> (it replied and agreed) or
    /// <c>failed</c> (its reply was unreadable). Pure: unit-testable without a gateway.</summary>
    internal static SpeakingReviewTrace BuildTrace(string? primaryCompletion, string? reviewCompletion, string? mergedCompletion, string? model)
    {
        var primary = ScoresOf(primaryCompletion) ?? new Dictionary<string, int>();
        var reviewer = ScoresOf(reviewCompletion);
        var final = ScoresOf(mergedCompletion);
        var changes = new List<SpeakingReviewChange>();
        if (final is not null)
        {
            foreach (var (criterion, to) in final)
            {
                if (primary.TryGetValue(criterion, out var from) && from != to)
                {
                    changes.Add(new SpeakingReviewChange(
                        criterion, from, to, reviewer is not null && reviewer.TryGetValue(criterion, out var raw) ? raw : to));
                }
            }
        }

        var status = reviewer is null ? "failed" : changes.Count > 0 ? "ran" : "unchanged";
        return new SpeakingReviewTrace(status, model, primary, reviewer, changes);
    }

    /// <summary>The criterion scores a grade reply carries, by CANONICAL criterion code (the same mapping the grade parser
    /// applies: <c>grammar</c> is <c>grammarExpression</c>, <c>providingStructure</c> is <c>structure</c>; the canonical spelling
    /// wins when both are present); null when the reply is unreadable. A score written as "4" or 4.0 still counts.</summary>
    internal static Dictionary<string, int>? ScoresOf(string? completion)
    {
        if (Parse(completion) is not { } root || root["criterionScores"] is not JsonObject scores) return null;
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (name, node) in scores)
        {
            var code = SpeakingAiAssessmentService.CanonicalCriterionCode(name);
            var isAlias = !string.Equals(code, name, StringComparison.Ordinal);
            if (isAlias && map.ContainsKey(code)) continue;
            if (LenientScoreOf(node) is { } score) map[code] = score;
        }

        return map;
    }

    private static int? LenientScoreOf(JsonNode? node)
    {
        var value = node is JsonObject o ? o["score"] : node;
        if (value is not JsonValue v) return null;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<double>(out var d)) return (int)Math.Round(d);
        return v.TryGetValue<string>(out var s) && int.TryParse(s, out var parsed) ? parsed : null;
    }

    /// <summary>The primary JSON with each criterion's score moved toward the reviewer's by at most one band; a moved
    /// criterion also takes the reviewer's rationale and quotes. Null = reviewer reply unreadable or nothing changed.</summary>
    internal static string? Merge(string? primaryJson, string? reviewJson)
    {
        if (Parse(primaryJson) is not { } primary || Parse(reviewJson) is not { } review) return null;
        if (primary["criterionScores"] is not JsonObject pc || review["criterionScores"] is not JsonObject rc) return null;

        var changed = false;
        foreach (var (name, pNode) in pc.ToList())
        {
            if (!rc.TryGetPropertyValue(name, out var rNode)) continue;
            var pScore = ScoreOf(pNode);
            var rScore = ScoreOf(rNode);
            if (pScore is null || rScore is null || pScore == rScore) continue;

            var moved = pScore.Value + Math.Sign(rScore.Value - pScore.Value);
            if (pNode is JsonObject po)
            {
                po["score"] = moved;
                if (rNode is JsonObject ro)
                {
                    if (ro["rationale"] is JsonNode rationale) po["rationale"] = rationale.DeepClone();
                    if (ro["evidenceQuotes"] is JsonNode quotes) po["evidenceQuotes"] = quotes.DeepClone();
                }
            }
            else
            {
                pc[name] = moved;
            }
            changed = true;
        }

        return changed ? primary.ToJsonString() : null;
    }

    // Lenient on purpose: a reviewer that answers "4" or 4.0 proposed a score, and the trace already records it. A strict int parse
    // here applied nothing while the trace said it had (19 Oct 2026).
    private static int? ScoreOf(JsonNode? node) => LenientScoreOf(node);

    private static JsonObject? Parse(string? completion)
    {
        if (string.IsNullOrWhiteSpace(completion)) return null;
        var start = completion.IndexOf('{');
        var end = completion.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try { return JsonNode.Parse(completion[start..(end + 1)]) as JsonObject; }
        catch (JsonException) { return null; }
    }
}

/// <summary>One criterion the reviewer moved: the first assessor's score, the score after the review (at most one band away),
/// and the score the reviewer itself proposed.</summary>
public sealed record SpeakingReviewChange(string Criterion, int From, int To, int ReviewerRaw);

/// <summary>One criterion the reviewer scored differently from the first assessor, with its own rationale and quotes.</summary>
public sealed record SpeakingReviewProposal(string Criterion, int From, int Proposed, string? Rationale, IReadOnlyList<string> EvidenceQuotes);

/// <summary>
/// What the secondary review did to one grade. <c>Status</c>: <c>ran</c> (moves applied) | <c>advisory</c> (moves proposed, not
/// applied) | <c>unchanged</c> | <c>failed</c> | <c>unavailable</c> (no independent reviewer answered and the API step is off) |
/// <c>skipped</c> (the first grade was unreadable, so no review was attempted). <c>PrimaryScores</c> are Claude's own scores
/// BEFORE the review; <c>ReviewerScores</c> what the reviewer proposed (null when it failed). <c>Provider</c> is the route that
/// produced the review (<c>writing-codex-sub*</c> or the API fallback row) and <c>FallbackReason</c> why the shared pipeline left
/// Codex (null on a Codex review). <c>Proposals</c> carry the reviewer's reasons and quotes; <c>Mode</c> is advisory or apply.
/// </summary>
public sealed record SpeakingReviewTrace(
    string Status,
    string? Model,
    IReadOnlyDictionary<string, int> PrimaryScores,
    IReadOnlyDictionary<string, int>? ReviewerScores,
    IReadOnlyList<SpeakingReviewChange> Changes,
    string? Provider = null,
    string? FallbackReason = null,
    IReadOnlyList<SpeakingReviewProposal>? Proposals = null,
    string? Mode = null)
{
    public static SpeakingReviewTrace Skipped(IReadOnlyDictionary<string, int>? primaryScores = null)
        => new("skipped", null, primaryScores ?? new Dictionary<string, int>(), null, []);
}

/// <summary>The completion to parse after the review, and what the review did.</summary>
public sealed record SpeakingReviewResult(string Completion, SpeakingReviewTrace Trace);

