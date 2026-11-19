using System.Text.RegularExpressions;
using OetLearner.Api.Contracts;

namespace OetLearner.Api.Services.Speaking;

/// <summary>
/// Last line of defence against a false weakness (owner handover "Speaking AI critical scoring fixes", 19 Nov 2026, patch step 5:
/// "separate scoring from coaching"). The grader is told not to write these; if it still reports one, the candidate must not
/// read it. It removes only coaching entries (<c>priorityWeaknesses</c> and <c>drills</c>) whose own words claim one of the
/// seven reported false findings, and keeps any entry that gives specific evidence of a genuine problem (mechanically repeated
/// empathy that ignored the patient, a patient who really was confused by a word, a new concern left unaddressed, a real
/// structure or timing problem). It never changes a score, a rationale or a strength, and it runs when a grade is made, never on
/// a stored report: an old report is not silently rewritten.
/// </summary>
internal static class SpeakingFeedbackGuard
{
    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;

    // "no / did not / failed to ... <topic>", "<topic> ... missing / was not given", and "should / must / needed to ... <topic>".
    private static Regex Missing(string topic) => new(
        $@"(?:\b(?:no|not|without|missing|omit\w*|fail\w*|forgot\w*|lack\w*|never|didn'?t|did not|skipp\w+)\b[^.!?]{{0,70}}\b(?:{topic}))|(?:(?:{topic})\b[^.!?]{{0,40}}\b(?:missing|omitted|absent|was not|wasn'?t|not (?:given|stated|made|used)))|(?:\b(?:should|must|need(?:ed|s)? to)\b[^.!?]{{0,20}}\b(?:{topic}))",
        Opts);

    private static readonly Regex Robotic = new(
        @"\b(?:robotic|scripted|rehearsed|formulaic|insincere|canned|memori[sz]ed|stock phrases?|mechanical)\b", Opts);

    private static readonly Regex EmpathyTopic = new(
        @"empath|sympath|i understand|i appreciate|sorry to hear|i(?:'| a)m (?:really )?sorry|must be difficult|where you are coming from|your concern", Opts);

    private static readonly Regex RepeatedOrIgnored = new(
        @"repeat\w*|again and again|over and over|every (?:turn|time|answer|reply)|several times|many times|ignor\w+|did not (?:respond|react|listen|acknowledge)|didn'?t (?:respond|react|listen|acknowledge)|without (?:responding|reacting|listening)", Opts);

    private static readonly Regex IntroMissing = Missing(@"introduc\w*|self-introduction|(?:your|own) name|who you are|name and role");
    private static readonly Regex GreetingMissing = Missing(@"greet\w*|hello|opening greeting");

    private static readonly Regex Order = new(
        @"(?:questions?|concerns?)[^.!?]{0,80}\b(?:before|after)\b[^.!?]{0,40}\b(?:recap|summar\w+)|(?:recap|summar\w+)[^.!?]{0,80}\b(?:before|after)\b[^.!?]{0,40}\b(?:questions?|concerns?)|(?:recap|summar\w+)[^.!?]{0,60}\b(?:should|must|needs? to|ought to)\b[^.!?]{0,40}\b(?:come|be|go|happen)\b[^.!?]{0,15}\b(?:before|after|last|first|at the end)|(?:wrong|incorrect|illogical|unusual|odd|poor) (?:order|sequence)[^.!?]{0,60}(?:recap|summar\w+)", Opts);

    private static readonly Regex NewIssueIgnored = new(
        @"ignor\w+|did not (?:address|respond|answer|acknowledge)|didn'?t (?:address|respond|answer|acknowledge)|unaddressed|left unanswered|new (?:concern|issue|question)", Opts);

    private static readonly Regex Immunisation = new(@"immuni[sz]ation|vaccinat\w+|vaccine", Opts);
    private static readonly Regex JargonClaim = new(
        @"jargon|technical (?:term|word|language)|medical (?:term|word|language)|complex (?:term|word)|lay(?:man'?s)? (?:term|language)", Opts);
    private static readonly Regex PatientConfused = new(
        @"patient (?:asked|said|did not understand|didn'?t understand|was confused|seemed confused|looked confused)|confus\w+|asked what|what (?:that|it|this) means", Opts);

    private static readonly Regex WhyTestAsked = new(
        @"(?:should|must|needed to|need to|failed to|did not|didn'?t|without|before|never)\b[^.!?]{0,70}\b(?:ask\w*|establish\w*|check\w*|explor\w*|find out|clarif\w*)\b[^.!?]{0,70}\b(?:why|reason|purpose)\b[^.!?]{0,60}\b(?:test|investigation|blood|scan|result|referred|ordered|done)", Opts);
    private static readonly Regex SupportPersonAsked = new(
        @"(?:should|must|needed to|need to|failed to|did not|didn'?t|without|before|never|missing|no)\b[^.!?]{0,70}\b(?:support (?:person|system|network)|someone (?:with|to be with) you|anyone (?:with|to support) you)", Opts);

    private static readonly Regex Unfinished = new(
        @"(?:did not|didn'?t|failed to|not|never|unable to|without)\b[^.!?]{0,60}\b(?:complete|cover|finish|reach|get through|get to)\w*\s+(?:all|every|each|the whole|the entire)\b[^.!?]{0,25}\b(?:tasks?|card|task list)|\b(?:ran|run) out of time\b|\btime (?:ran out|expired|was up)\b[^.!?]{0,60}\b(?:before|without)\b", Opts);
    private static readonly Regex FarewellMissing = new(
        @"\b(?:no|missing|lack of|without|did not (?:give|use|say|offer|end with)|didn'?t (?:give|use|say|offer|end with)|failed to (?:give|use|say|offer))\b[^.!?]{0,30}\b(?:farewell|closing phrase|closing statement|sign-off|goodbye|standard closing|scripted (?:closing|ending))\b", Opts);
    private static readonly Regex GenuineStructureOrTiming = new(
        @"rambl\w+|too (?:long|much|slow|slowly)|spent (?:too )?(?:long|most|much)|disorgani[sz]ed|jump\w*|lost (?:track|focus)|(?:without|no) (?:structure|signpost\w*)", Opts);

    /// <summary>The report with every false-claim weakness and drill removed; <paramref name="dropped"/> counts what was removed.</summary>
    internal static SpeakingFeedbackReport Apply(SpeakingFeedbackReport report, IReadOnlyList<SpeakingScenarioContext>? scenarios, out int dropped)
    {
        var weaknesses = report.PriorityWeaknesses.Where(i => !IsInvalidClaim($"{i.Text} {i.Action}", scenarios)).ToList();
        var drills = report.Drills.Where(d => !IsInvalidClaim($"{d.Title} {d.WeakPoint} {d.Practise}", scenarios)).ToList();
        dropped = (report.PriorityWeaknesses.Count - weaknesses.Count) + (report.Drills.Count - drills.Count);
        return dropped == 0 ? report : report with { PriorityWeaknesses = weaknesses, Drills = drills };
    }

    /// <summary>True when <paramref name="text"/> claims a weakness the scenario and the official criteria do not support.</summary>
    internal static bool IsInvalidClaim(string text, IReadOnlyList<SpeakingScenarioContext>? scenarios)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var any = scenarios is { Count: > 0 };

        // Valid empathy called robotic (item 01); mechanical repetition that ignored the patient is genuine coaching and stays.
        if (Robotic.IsMatch(text) && EmpathyTopic.IsMatch(text) && !RepeatedOrIgnored.IsMatch(text)) return true;

        // An introduction/greeting the scenario does not call for (items 02, 03).
        if (any && scenarios!.All(s => s.Opening is SpeakingScenarioContext.PostExamination or SpeakingScenarioContext.KnownPatient or SpeakingScenarioContext.FollowUp)
            && IntroMissing.IsMatch(text)) return true;
        if (any && scenarios!.All(s => s.Opening == SpeakingScenarioContext.PostExamination) && GreetingMissing.IsMatch(text)) return true;

        // Routine results: no "why was the test done" question and no support-person question is required (items 04, 14).
        if (any && scenarios!.All(s => s.Results == SpeakingScenarioContext.RoutineResults)
            && (WhyTestAsked.IsMatch(text) || SupportPersonAsked.IsMatch(text))) return true;

        // Either order of "other questions or concerns" and the recap is fine (item 06); an ignored new concern is not.
        if (Order.IsMatch(text) && !NewIssueIgnored.IsMatch(text)) return true;

        // "Immunisation" / "vaccination" as jargon, unless the patient visibly did not understand (item 05).
        if (Immunisation.IsMatch(text) && JargonClaim.IsMatch(text) && !PatientConfused.IsMatch(text)) return true;

        // An unfinished task list or a missing farewell when time simply ran out (item 07), unless a real structure/timing problem is described.
        if ((Unfinished.IsMatch(text) || FarewellMissing.IsMatch(text)) && !GenuineStructureOrTiming.IsMatch(text)) return true;

        return false;
    }
}
