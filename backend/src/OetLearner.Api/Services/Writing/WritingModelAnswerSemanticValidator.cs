using System.Text.Json;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Writing;

public sealed record WritingModelAnswerSemanticRequest(
    Guid ScenarioId,
    ExamProfession Profession,
    string LetterType,
    string TaskPrompt,
    string CaseNotes,
    string LetterText,
    string RulePackHash,
    string AdminUserId);

public sealed record WritingModelAnswerSemanticViolation(string RuleId, string Quote, string Message);

public sealed record WritingModelAnswerSemanticResult(
    bool Passed,
    bool Unavailable,
    IReadOnlyList<WritingModelAnswerSemanticViolation> Violations,
    string? Model,
    string? RulebookVersion,
    string? Error);

/// <summary>
/// Independent, task-aware SEMANTIC Model Answer validator (Addendum Rev8 §14):
/// receives the exact case notes, exact Writing Task, profession, letter type
/// and the same active rule pack (grounded prompt for the profession + the
/// owner Rev8 house style + the rule-pack fingerprint) the generator used, and
/// judges what a regex cannot: purpose clarity, relevance, chronology,
/// urgency structure, background placement, factual fidelity/certainty,
/// recipient appropriateness, non-judgmental wording and profession rules.
/// </summary>
public interface IWritingModelAnswerSemanticValidator
{
    Task<WritingModelAnswerSemanticResult> ValidateAsync(WritingModelAnswerSemanticRequest request, CancellationToken ct = default);
}

public sealed class WritingModelAnswerSemanticValidator(
    IAiGatewayService gateway,
    ILogger<WritingModelAnswerSemanticValidator> logger) : IWritingModelAnswerSemanticValidator
{
    // Must fit AiOperation.PromptVersion varchar(32).
    public const string PromptVersion = "writing.model-answer-validate.v2";
    // Admin tunables (area Writing, keys writing.model_answer_validator_*), defaults unchanged.
    private static string PinnedProvider => Tunables.WritingModelAnswerValidatorProvider.Value;
    private static string PinnedModel => Tunables.WritingModelAnswerValidatorModel.Value;

    public async Task<WritingModelAnswerSemanticResult> ValidateAsync(WritingModelAnswerSemanticRequest request, CancellationToken ct = default)
    {
        try
        {
            var legacyLetterType = WritingLetterTypeTaxonomy.ToLegacyLetterType(request.LetterType);
            var prompt = gateway.BuildGroundedPrompt(new AiGroundingContext
            {
                Kind = RuleKind.Writing,
                Profession = request.Profession,
                LetterType = legacyLetterType,
                Task = AiTaskMode.GenerateContent,
            });

            var result = await gateway.CompleteAsync(new AiGatewayRequest
            {
                Prompt = prompt,
                Provider = PinnedProvider,
                Model = PinnedModel,
                Temperature = Tunables.WritingModelAnswerValidatorTemperature.Value,
                MaxTokens = Tunables.WritingModelAnswerValidatorMaxTokens.Value,
                EnableExtendedThinking = true,
                ThinkingEffort = Tunables.WritingModelAnswerValidatorEffort.Value,
                FeatureCode = AiFeatureCodes.WritingModelAnswerPregenerate,
                PromptTemplateId = PromptVersion,
                UserId = request.AdminUserId,
                AssessmentContext = AiAssessmentContext.Practice,
                ResourceId = request.ScenarioId.ToString("D"),
                ResourceType = "writing_task_model_answer_validation",
                // Root cause (13 Sep 2026 live incident): with no
                // ResourceVersion, every validation call for the same
                // scenario shares ONE idempotency key regardless of how many
                // times the letter has been regenerated/repaired. A scenario
                // validated many times in one session (heavy retry testing,
                // or just several repair rounds) collides with its own prior
                // attempt, throws, and the blanket catch below immediately
                // gives up with Unavailable=true -- with NO retry at all,
                // unlike the main generator. Each call here validates
                // DIFFERENT letter content anyway (a fresh draft each repair
                // round), so it should never be deduplicated against
                // history -- key it by the draft's own content instead.
                //
                // A content-only hash (13 Sep 2026, same-day follow-up) turned
                // out to be insufficient on its own: re-validating the EXACT
                // same draft twice (e.g. a manual offline edit checked via
                // /validate before import) produces the identical hash both
                // times, so the second call collides with the first -- the
                // exact same self-collision this fix exists to prevent, just
                // shifted from "same scenario" to "same draft". Mix in the
                // wall-clock second so a retry of unchanged content still
                // gets a fresh slot.
                ResourceVersion = unchecked(request.LetterText.GetHashCode() ^ (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
                UserInput = BuildUserInput(request, legacyLetterType),
            }, ct);

            var parsed = Parse(result.Completion);
            if (parsed is null)
            {
                return new WritingModelAnswerSemanticResult(false, true, [], result.ResolvedModel, result.RulebookVersion,
                    "semantic_validator_unreadable");
            }

            return new WritingModelAnswerSemanticResult(
                parsed.Count == 0, false, parsed, result.ResolvedModel, result.RulebookVersion, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Semantic Model Answer validation failed for scenario {ScenarioId}", request.ScenarioId);
            return new WritingModelAnswerSemanticResult(false, true, [], null, null, "semantic_validator_failed");
        }
    }

    internal static string BuildUserInput(WritingModelAnswerSemanticRequest request, string legacyLetterType) => $$"""
        ROLE: You are the INDEPENDENT validator of a saved OET Writing MODEL ANSWER (an exemplar shown
        to every candidate). You do not rewrite it. You report every violation of the active rules that
        remains in it. Ignore the default reply format of the system prompt: reply with ONE JSON object
        only, exactly {"violations":[{"ruleId":"...","quote":"...","message":"..."}]} — an empty
        "violations" array means the letter fully complies.

        Profession: {{request.Profession}}
        Letter type: {{legacyLetterType}}
        Active rule pack: {{request.RulePackHash}} (validator {{WritingRuleEngine.ValidatorVersion}}, owner house style {{WritingRev8HouseStyle.Version}})

        Check ONLY what a deterministic regex cannot, strictly against the EXACT case notes and task below:
        1. PURPOSE — the introduction signals the task-specific purpose correctly (right recipient, right action). For a GP discharge, update or follow-up, apply WR-PUR-03: the opening signals the material purpose, with a documented planned-operation cancellation and relevant depression only when central and source-supported. Apply WR-REQ-02: a clear actionable request anywhere the whole letter makes it unambiguous (body, discharge plan or closing) counts; never demand a fixed closing sentence, paragraph or repeated request.
        2. FIDELITY — every fact is present in the case notes; no invented diagnosis, test, treatment, dose, route, frequency, date or request; laterality, doses, units, dates and CERTAINTY LEVEL are preserved (a suspected diagnosis stays suspected; a prophylactic intention is not upgraded to a guarantee).
        3. RELEVANCE — only information relevant to this recipient and purpose; no important relevant item omitted (for a hospital urgent referral: every ongoing condition with active medication and its dose).
        4. ORGANISATION — routine/non-urgent: main complaint/current reason first, relevant background near the end before the closure; urgent: body paragraph 1 is today's/current presentation ONLY, then earlier history chronologically; discharge/update: letter-type exceptions respected (no family/social/smoking/occupation history the recipient already knows).
        5. CLOSURE — the closure closes the letter: no management/history after the request, no verbatim repetition of the introduction's request, ends with a contact-offer sentence{{(legacyLetterType == "urgent_referral" ? "; urgent: contains \"at your earliest convenience\" before that final sentence" : "")}}. For a GP discharge, update or follow-up, WR-REQ-02 prevails: an unambiguous action in the body or discharge plan counts, a generic takeover close is enough when the actions are clear elsewhere, and no separate closing request is required.
        6. TONE & PERSON — neutral, non-emotional, non-judgmental; the named patient is never referred to as "the patient" or by a relationship label; register suits the recipient.
        7. PROFESSION — the profession-specific rules of the active rulebook for {{request.Profession}}.
        8. LETTER-TYPE EVIDENCE (Addendum Two OA2-02) — the functional type comes from the case notes + the exact task, never from a catalogue code. Update-on-discharge wording is correct ONLY when the notes prove BOTH a hospital admission AND a discharge/return to ongoing care; otherwise the letter is a simple update and "presented with" is right. Never infer an admission from treatment intensity or from an LT-DG label, and never invent admission, discharge, transfer of care or a date of birth the notes do not record.
        9. READER RELEVANCE (OA2-13, OA2-18) — select what changes THIS recipient's understanding, safety, continuity or requested action; never include a fact only because it is medically interesting, and never drop a functional or safety fact to reach the word count. Allied-health recipients (occupational therapist, physiotherapist, pharmacist, radiographer) are healthcare professionals: common diagnoses such as diabetes mellitus, hypothyroidism and arthritis/arthrosis need NO lay translation — judge whether each detail matters to their functional/safety/therapy role instead.
        10. MATERIAL VITAL SIGNS (OA2-14) — when a vital sign is material to the presenting problem, the exact value and unit are stated and NOT re-labelled with a diagnosis the notes never made (report "the blood pressure was 88/70 mmHg", never "hypotension").
        11. {{WritingReaderKnowledge.ValidatorChecklistItem(WritingReaderKnowledge.Classify(request.TaskPrompt, request.CaseNotes, request.LetterType))}}
        12. DISCHARGE OPENING (owner handover 6 Nov 2026, rule 43) — the opening follows what the source proves: a planned discharge reads "is being discharged" or "will be discharged", a completed one "was discharged" or "has been discharged", and a letter with no proven admission or discharge uses the simple update or referral form. Report a wrong tense, an invented admission, discharge or "into your care", or a compressed opening such as "Mrs X, discharged today, and request ...".
        13. ONE JUSTIFIED REQUEST (rule 44) — report a closure request that repeats the introduction's request in different words, and any request the task and notes do not document (a monitoring, assessment, encouragement or reminder request added because it sounds reasonable). A letter whose only documented action is in the introduction correctly has no closure request: never report that absence.
        14. RELEVANCE TEST (rule 45) — for each sentence: is it in the source at the correct time, does this reader already hold it, is it new, changed, safety-critical or requested, does it improve the reader's decision, does it contradict another source line? Report a sentence that fails, and a stand-alone paragraph holding one remote fact. Decide by these questions, never by keyword.
        Use ruleId values from the active rulebook or OWN-W-001..OWN-W-038. Quote the exact offending words.
        Do not report stylistic preferences that the rules do not require. Do not report deterministic
        layout/format rules (spacing, brackets, date format, DOB colon, medication punctuation, number words,
        linker vocabulary) — those are checked separately. The owner Rev8 house style is in the system
        prompt (guardrail 11) and is authoritative.

        EXACT WRITING TASK:
        ---
        {{request.TaskPrompt}}
        ---
        EXACT CASE NOTES:
        ---
        {{request.CaseNotes}}
        ---
        MODEL ANSWER UNDER VALIDATION:
        ---
        {{request.LetterText}}
        ---
        """;

    internal static IReadOnlyList<WritingModelAnswerSemanticViolation>? Parse(string? completion)
    {
        if (string.IsNullOrWhiteSpace(completion)) return null;
        var start = completion.IndexOf('{');
        var end = completion.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try
        {
            using var doc = JsonDocument.Parse(completion[start..(end + 1)]);
            var root = doc.RootElement;
            // Tolerate a model that wrapped the object in the system prompt's
            // {"content": "..."} envelope.
            if (!root.TryGetProperty("violations", out var violations)
                && root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
            {
                return Parse(content.GetString());
            }
            if (!root.TryGetProperty("violations", out violations) || violations.ValueKind != JsonValueKind.Array)
                return null;
            var list = new List<WritingModelAnswerSemanticViolation>();
            foreach (var v in violations.EnumerateArray())
            {
                if (v.ValueKind != JsonValueKind.Object) continue;
                var ruleId = v.TryGetProperty("ruleId", out var r) ? r.GetString() ?? "semantic" : "semantic";
                var quote = v.TryGetProperty("quote", out var q) ? q.GetString() ?? "" : "";
                var message = v.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(message)) continue;
                list.Add(new WritingModelAnswerSemanticViolation(ruleId.Trim(), quote.Trim(), message.Trim()));
            }
            return list;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
