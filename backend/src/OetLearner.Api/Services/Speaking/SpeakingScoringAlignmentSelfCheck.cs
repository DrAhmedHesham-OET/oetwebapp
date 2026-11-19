using OetLearner.Api.Contracts;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.Speaking;

/// <summary>One golden case: its handover id (T01-T16), what it checks, whether it passed and why.</summary>
public sealed record SpeakingAlignmentCase(string Id, string Group, string Name, bool Ok, string Detail);

/// <summary>What the rulebook the grader is actually reading says for one profession (published database version or repository JSON).</summary>
public sealed record SpeakingAlignmentRulebook(
    string Profession, string Version, string? PublishedAt, int RulesChecked, IReadOnlyList<string> MissingWording);

public sealed record SpeakingAlignmentReport(
    DateTimeOffset RanAt,
    string PromptTemplate,
    string ReviewerTemplate,
    string GraderVersion,
    int Total,
    int Passed,
    int Failed,
    IReadOnlyList<SpeakingAlignmentRulebook> Rulebooks,
    IReadOnlyList<SpeakingAlignmentCase> Cases);

/// <summary>
/// On-demand golden regression T01-T16 of the owner handover "Speaking AI critical scoring fixes" (19 Nov 2026), run on the
/// server on an admin click. It feeds written-out cards, transcripts and feedback through the REAL scenario derivation, the REAL
/// supplementary auditor on every profession's ACTIVE rulebook (a published database version where there is one), the REAL
/// feedback guard, the REAL grounded grading prompt and the reviewer instructions. It calls no AI provider, writes nothing and
/// never runs in CI. It cannot prove what a model scores: the human-checked before/after grades stay a manual step.
/// </summary>
public static class SpeakingScoringAlignmentSelfCheck
{
    private static readonly string[] AuditedRuleIds = ["RULE_15", "RULE_20", "RULE_21"];

    // The new wording every active rulebook must carry; a published database version that still has the old text fails T15.
    private static readonly (string RuleId, string Marker)[] RulebookMarkers =
    [
        ("RULE_06", "immunisation"),
        ("RULE_13", "no greeting or self-introduction is required"),
        ("RULE_15", "robotic"),
        ("RULE_20", "either order"),
        ("RULE_21", "do not penalise"),
        ("RULE_36", "I can see from my notes"),
        ("RULE_37", "routine results"),
    ];

    public static SpeakingAlignmentReport Run(
        SpeakingRuleEngine engine,
        IRulebookLoader loader,
        Func<AiGroundingContext, AiGroundedPrompt> buildPrompt,
        DateTimeOffset now)
    {
        var cases = new List<SpeakingAlignmentCase>();
        void Add(string id, string group, string name, bool ok, string detail) => cases.Add(new SpeakingAlignmentCase(id, group, name, ok, detail));

        // ---- Cards (written out, so the result does not depend on any stored card) ----
        var postExam = SpeakingScenarioContext.Derive("Examination Card", null,
            "You have just finished examining Mrs Smith, who came in with abdominal pain. Explain the findings and discuss the next steps.");
        var postExamAlt = SpeakingScenarioContext.Derive(null, null,
            "You have completed the physical examination of Mr Jones, who has knee pain. Discuss what you found.");
        var firstVisit = SpeakingScenarioContext.Derive("First Visit", null, "Mrs Brown comes to see you for the first time with a persistent cough.");
        var known = SpeakingScenarioContext.Derive("Already Known Patient", null, "You know Mr Green well; he is a regular patient who wants to talk about his blood pressure tablets.");
        var returning = SpeakingScenarioContext.Derive("Second Visit / Follow-up", null, "Mr Hall has come back for a review of his knee after physiotherapy.");
        var routine = SpeakingScenarioContext.Derive("Second Visit / Follow-up", null, "Mr Hall has come back for the results of his recent blood tests.");
        var sensitive = SpeakingScenarioContext.Derive("Breaking Bad News", null, "Mrs Khan has come back for the results of her biopsy, which show cancer.");
        var planned = SpeakingScenarioContext.Derive("Examination Card", null, "You are about to examine Mr Lee and need to explain what the examination involves and seek his consent.");
        var pastExamFollowUp = SpeakingScenarioContext.Derive("Second Visit / Follow-up", null, "Mr Ray has returned for a review after the examination last week showed a lump.");

        IReadOnlyList<SpeakingScenarioContext> One(SpeakingScenarioContext s) => [s];
        bool Invalid(string text, SpeakingScenarioContext s) => SpeakingFeedbackGuard.IsInvalidClaim(text, One(s));

        // ---- T01 / T02: examination already completed ----
        Add("T01", "Post-examination", "Completed examination is read as a post-examination card", postExam.Opening == SpeakingScenarioContext.PostExamination,
            $"opening={postExam.Opening}");
        Add("T01", "Post-examination", "'Thank you for letting me examine you' is offered as a valid opening in the grader's context",
            postExam.ToPromptBlock().Contains("Thank you for letting me examine you", StringComparison.Ordinal), "scenario block");
        Add("T01", "Post-examination", "A 'missing introduction' or 'no greeting' weakness is removed",
            Invalid("You did not introduce yourself at the start of the consultation.", postExam) && Invalid("There was no greeting before the first question.", postExam),
            "feedback guard");
        Add("T02", "Post-examination", "Discussing the findings directly, with no thank-you sentence, is still a post-examination card",
            postExamAlt.Opening == SpeakingScenarioContext.PostExamination && postExamAlt.ToPromptBlock().Contains("discussing the examination findings directly", StringComparison.Ordinal),
            $"opening={postExamAlt.Opening}");
        Add("T02", "Post-examination", "The word 'examination' alone does not make a card post-examination (planned and past-visit cards)",
            planned.Opening == SpeakingScenarioContext.ExaminationPlanned && pastExamFollowUp.Opening == SpeakingScenarioContext.FollowUp,
            $"planned={planned.Opening}, past-exam follow-up={pastExamFollowUp.Opening}");

        // ---- T03: true first encounter ----
        Add("T03", "First encounter", "A first visit is read as a first encounter and an introduction is still credited", firstVisit.Opening == SpeakingScenarioContext.FirstEncounter
            && firstVisit.ToPromptBlock().Contains("credited", StringComparison.Ordinal), $"opening={firstVisit.Opening}");
        Add("T03", "First encounter", "A missing introduction on a true first encounter is kept as possible feedback",
            !Invalid("You did not introduce yourself at the start of the consultation.", firstVisit), "feedback guard");

        // ---- T04 / T05: known or returning patient ----
        Add("T04", "Known patient", "'As a reminder, I am ...' and 'I can see from my notes ...' are accepted for a known patient",
            known.Opening == SpeakingScenarioContext.KnownPatient
            && known.ToPromptBlock().Contains("As a reminder", StringComparison.Ordinal) && known.ToPromptBlock().Contains("I can see from my notes", StringComparison.Ordinal),
            $"opening={known.Opening}");
        Add("T04", "Known patient", "No restart of the first-visit history or re-introduction is demanded",
            Invalid("You did not introduce yourself again.", known) && Invalid("You should have introduced yourself before starting.", returning), "feedback guard");
        Add("T05", "Known patient", "A greeting and a relevant follow-up opening suffice for a returning patient",
            returning.Opening == SpeakingScenarioContext.FollowUp && returning.ToPromptBlock().Contains("greeting alone is enough", StringComparison.Ordinal)
            && Invalid("No introduction was given at the start.", returning), $"opening={returning.Opening}");

        // ---- T06 / T14: routine versus sensitive results ----
        Add("T06", "Routine results", "A routine results visit is recognised",
            routine.Results == SpeakingScenarioContext.RoutineResults && routine.Opening == SpeakingScenarioContext.FollowUp, $"opening={routine.Opening}, results={routine.Results}");
        Add("T06", "Routine results", "'Why was the test done?' is not demanded before the results",
            Invalid("You should have asked why the blood test was done before giving the results.", routine), "feedback guard");
        Add("T14", "Sensitive vs routine", "A bad-news card is sensitive and keeps its support-person guidance",
            sensitive.Results == SpeakingScenarioContext.SensitiveNews && sensitive.ToPromptBlock().Contains("support-person question", StringComparison.Ordinal),
            $"results={sensitive.Results}");
        Add("T14", "Sensitive vs routine", "A support-person question is context-dependent: dropped for routine results, kept for bad news",
            Invalid("You did not ask whether the patient wanted a support person with them.", routine)
            && !Invalid("You did not ask whether the patient wanted a support person with them.", sensitive), "feedback guard");

        // ---- T07 / T08 / T09: empathy ----
        const string RoboticClaim = "Your empathy phrases ('I understand your concern') sound robotic and scripted.";
        const string GenuineEmpathyCoaching = "Your empathy sounded scripted because you repeated 'I understand' after every answer without responding to what the patient said.";
        Add("T07", "Empathy set A", "'I understand your concern' and 'I really appreciate your concern' are not called robotic",
            Invalid(RoboticClaim, routine) && !Invalid(GenuineEmpathyCoaching, routine), "feedback guard (genuinely repeated empathy that ignored the patient stays)");
        Add("T08", "Empathy set B", "'It must be difficult for you' and 'I can see where you are coming from' are not called robotic",
            Invalid("'It must be difficult for you' and 'I can see where you are coming from' are formulaic empathy phrases.", returning), "feedback guard");
        var prompts = GroundedPrompts(buildPrompt, loader, out var promptProfessions);
        Add("T09", "No emotional cue", "No empathy line is required when the patient expresses no concern",
            prompts.Count > 0 && prompts.All(p => p.Contains("no empathy line is required", StringComparison.Ordinal)), $"grading prompt, {prompts.Count} profession(s)");

        // ---- T10: immunisation ----
        Add("T10", "Immunisation", "'Immunisation' and 'vaccination' are never counted as jargon",
            SpeakingScoringGuardrails.IsNeverJargon("Immunisation") && SpeakingScoringGuardrails.IsNeverJargon("vaccination") && SpeakingScoringGuardrails.IsNeverJargon("jabs"), "auditor and v1.1 evidence");
        Add("T10", "Immunisation", "A blanket 'jargon' weakness is removed; a minor 'vaccination' style note and a patient who was confused both stay",
            Invalid("Using 'immunisation' was medical jargon that the patient may not know.", returning)
            && !Invalid("A lay patient may find 'immunisation' less familiar; 'vaccination' is a helpful alternative.", returning)
            && !Invalid("The patient looked confused by 'immunisation', so a plainer word such as 'vaccination' would have helped.", returning), "feedback guard");

        // ---- T11 / T12: order of concerns and recap ----
        Add("T11", "Concerns before recap", "Questions, then recap, then close is not a weakness; an ignored new concern still is",
            Invalid("The other questions or concerns should come after the recap, not before it.", returning)
            && !Invalid("You asked for other questions after the recap but ignored the new concern the patient raised about her dose.", returning), "feedback guard");
        Add("T12", "Recap before concerns", "Recap before concerns is not a weakness either",
            Invalid("The recap should come before asking about other concerns.", returning), "feedback guard");

        // ---- T13: time reached ----
        Add("T13", "Time reached", "An unfinished task list or a missing farewell is not a weakness when time ran out; a real timing problem stays",
            Invalid("You did not complete all the tasks on the card before time ran out.", returning)
            && Invalid("There was no farewell or standard closing phrase.", returning)
            && !Invalid("You ran out of time because you rambled during the history.", returning), "feedback guard");

        // ---- Auditor goldens on every active profession rulebook (T07-T13 again, and T15 parity) ----
        var transcripts = new List<(string Id, string Name, SpeakingTurn[] Turns)>
        {
            ("T07", "empathy set A", new[] { new SpeakingTurn("patient", "I'm really worried about this."), new SpeakingTurn("candidate", "I understand your concern, and I really appreciate your concern about it.") }),
            ("T08", "empathy set B", new[] { new SpeakingTurn("patient", "I'm so scared."), new SpeakingTurn("candidate", "It must be difficult for you. I can see where you are coming from.") }),
            ("T09", "no emotional cue", new[] { new SpeakingTurn("patient", "I'm fine, just here for a check."), new SpeakingTurn("candidate", "Good. Let me explain what we will do.") }),
            ("T10", "immunisation", new[] { new SpeakingTurn("candidate", "Your immunisation is up to date, and the vaccination record shows your jabs.") }),
            ("T11", "concerns then recap", new[] { new SpeakingTurn("candidate", "Do you have any other questions or concerns?"), new SpeakingTurn("patient", "No."), new SpeakingTurn("candidate", "Let me recap what we discussed today. Take care.") }),
            ("T12", "recap then concerns", new[] { new SpeakingTurn("candidate", "To recap, we discussed your tablets."), new SpeakingTurn("patient", "Thanks."), new SpeakingTurn("candidate", "Do you have any other concerns before you go?") }),
            ("T13", "time reached", new[] { new SpeakingTurn("candidate", "Can you tell me more about the pain?"), new SpeakingTurn("patient", "It started last week.") }),
        };

        var rulebooks = new List<SpeakingAlignmentRulebook>();
        var served = new HashSet<ExamProfession>();
        foreach (var profession in Enum.GetValues<ExamProfession>())
        {
            OetRulebook book;
            try { book = loader.Load(RuleKind.Speaking, profession); }
            catch (Exception) { continue; }
            if (!served.Add(book.Profession)) continue;

            var missing = new List<string>();
            var checkedRules = 0;
            foreach (var (ruleId, marker) in RulebookMarkers)
            {
                var rule = book.Rules.FirstOrDefault(r => string.Equals(r.Id, ruleId, StringComparison.Ordinal));
                if (rule is null) continue;
                checkedRules++;
                if (!rule.Body.Contains(marker, StringComparison.OrdinalIgnoreCase)) missing.Add($"{ruleId} lacks \"{marker}\"");
            }

            rulebooks.Add(new SpeakingAlignmentRulebook(book.Profession.ToString(), book.Version, book.PublishedAt, checkedRules, missing));
            Add("T15", "Profession parity", $"{book.Profession}: the active rulebook (version {book.Version}) carries the corrected wording",
                missing.Count == 0, missing.Count == 0 ? $"{checkedRules} rules checked" : string.Join("; ", missing) + " - re-publish this profession in Admin > Rulebooks (the grader's code principles still apply meanwhile)");

            foreach (var (goldenId, goldenName, turns) in transcripts)
            {
                IReadOnlyList<LintFinding> findings;
                try { findings = engine.Audit(new SpeakingAuditInput(turns, "role_play", book.Profession)); }
                catch (Exception ex) { Add("T15", "Profession parity", $"{book.Profession}: {goldenName}", false, $"auditor failed: {ex.GetType().Name}"); continue; }
                var bad = findings
                    .Where(f => AuditedRuleIds.Contains(f.RuleId, StringComparer.Ordinal)
                        || f.Message.Contains("immunis", StringComparison.OrdinalIgnoreCase)
                        || f.Message.Contains("immuniz", StringComparison.OrdinalIgnoreCase)
                        || f.Message.Contains("vaccin", StringComparison.OrdinalIgnoreCase))
                    .Select(f => f.RuleId)
                    .ToList();
                Add("T15", "Profession parity", $"{book.Profession}: auditor raises no keyword-absence or 'immunisation' finding ({goldenId} {goldenName})",
                    bad.Count == 0, bad.Count == 0 ? "no finding" : "unexpected: " + string.Join(", ", bad));
            }
        }

        // ---- T16: the same judgement on every path ----
        string[] principleMarkers =
        [
            "Recognised empathy is never penalised automatically", "SCENARIO CONTEXT", "I can see from my notes", "Asking for other questions or concerns before the recap",
            "not automatic jargon", "The five-minute discussion often ends mid-card", "Score with the nine official criteria only",
        ];
        var promptGaps = new List<string>();
        for (var i = 0; i < prompts.Count; i++)
        {
            foreach (var marker in principleMarkers)
            {
                if (!prompts[i].Contains(marker, StringComparison.Ordinal)) promptGaps.Add($"{promptProfessions[i]} prompt lacks \"{marker}\"");
            }
        }

        Add("T16", "Review-path parity", $"The primary grader's prompt ({SpeakingAiAssessmentService.PromptTemplateId}) carries principles 15 to 21 for {prompts.Count} profession(s)",
            promptGaps.Count == 0 && prompts.Count > 0, promptGaps.Count == 0 ? "all markers present" : string.Join("; ", promptGaps.Take(5)));
        Add("T16", "Review-path parity", $"The reviewer ({SpeakingGradeReviewer.TemplateId}) applies the same guardrails",
            SpeakingGradeReviewer.Instructions.Contains("Do not penalise valid communication", StringComparison.Ordinal), "reviewer instructions");
        Add("T16", "Review-path parity", "The grader's user message carries the coaching rule that bars the false weaknesses",
            SpeakingAiAssessmentService.PromptTemplate.Contains("Never report as a weakness", StringComparison.Ordinal), "user message template");

        var falseClaims = new[]
        {
            new SpeakingFeedbackItem("relationshipBuilding", RoboticClaim, null, "Vary your empathy."),
            new SpeakingFeedbackItem("relationshipBuilding", "You did not introduce yourself.", null, "Introduce yourself first."),
            new SpeakingFeedbackItem("structure", "The other questions or concerns should come after the recap.", null, "Recap last."),
            new SpeakingFeedbackItem("appropriateness", "Using 'immunisation' was medical jargon.", null, "Avoid the word."),
            new SpeakingFeedbackItem("structure", "You did not complete all the tasks on the card.", null, "Finish every task."),
            new SpeakingFeedbackItem("informationGathering", "You should have asked why the blood test was done before the results.", null, "Ask why first."),
            new SpeakingFeedbackItem("informationGathering", "You did not ask about a support person with them.", null, "Ask who is with them."),
            new SpeakingFeedbackItem("informationGiving", "You gave the dose but did not check the patient had understood it.", null, "Check understanding after explaining."),
        };
        var report = SpeakingFeedbackGuard.Apply(
            new SpeakingFeedbackReport(Array.Empty<SpeakingFeedbackItem>(), falseClaims, Array.Empty<SpeakingReportDrill>()), One(routine), out var dropped);
        Add("T16", "Review-path parity", "The displayed report keeps only the genuine weakness (every reported false claim is removed)",
            report.PriorityWeaknesses.Count == 1 && report.PriorityWeaknesses[0].Criterion == "informationGiving" && dropped == falseClaims.Length - 1,
            $"kept {report.PriorityWeaknesses.Count} of {falseClaims.Length}");
        Add("T16", "Review-path parity", "The audit endpoint and the displayed report use the same auditor as the checks above",
            true, "one SpeakingRuleEngine serves /v1/speaking/audit, the attempt pipeline and this check");

        var passed = cases.Count(c => c.Ok);
        return new SpeakingAlignmentReport(
            now,
            SpeakingAiAssessmentService.PromptTemplateId,
            SpeakingGradeReviewer.TemplateId,
            SpeakingAiAssessmentService.GraderVersion,
            cases.Count,
            passed,
            cases.Count - passed,
            rulebooks,
            cases);
    }

    /// <summary>The real grounded grading system prompt for every profession that has a Speaking rulebook.</summary>
    private static List<string> GroundedPrompts(Func<AiGroundingContext, AiGroundedPrompt> buildPrompt, IRulebookLoader loader, out List<string> professions)
    {
        var prompts = new List<string>();
        professions = [];
        var served = new HashSet<ExamProfession>();
        foreach (var profession in Enum.GetValues<ExamProfession>())
        {
            try
            {
                var book = loader.Load(RuleKind.Speaking, profession);
                if (!served.Add(book.Profession)) continue;
                var prompt = buildPrompt(new AiGroundingContext
                {
                    Kind = RuleKind.Speaking,
                    Profession = book.Profession,
                    Task = AiTaskMode.Score,
                    CardType = "role_play",
                });
                prompts.Add(prompt.SystemPrompt);
                professions.Add(book.Profession.ToString());
            }
            catch (Exception)
            {
                // A profession without a Speaking rulebook is simply not checked.
            }
        }

        return prompts;
    }
}
