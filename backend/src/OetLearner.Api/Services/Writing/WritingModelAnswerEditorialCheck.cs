using System.Text.RegularExpressions;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.Writing;

/// <summary>One thing a reviewer must look at in a Model Answer. <see cref="Key"/> is stable for this text: a sign-off disposes of it by key.</summary>
public sealed record WritingEditorialFlag(string Key, string Code, string Message, string? Quote);

/// <summary>
/// The editorial review aid of the Model Answer publication gate (owner P0 handover, 6 Nov 2026). Whether a fact is new, changed,
/// action-critical or task-required is a relevance judgement a regex cannot make, so nothing here is a hard failure and nothing
/// here touches the deterministic validator or its version: a flag only says "a person or reviewer must decide this", and a sign-off
/// cannot approve the text until each flag has a written disposition. It reads the task, the case notes and the letter only. It runs
/// for Model Answers only: no candidate letter is ever passed to it, and grading never reads it.
/// </summary>
public static class WritingModelAnswerEditorialCheck
{
    public const string Version = "model-answer-editorial.2026-11-07.1";

    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly Regex DischargeFalseFriend = new(@"\b(?:vaginal|ocular|ear|eye|nasal|nipple|wound|urethral|penile|purulent|post.?operative)\s+discharge\b", Opt);
    private static readonly Regex LetterDischarge = new(@"\bdischarged\b|\bon\s+discharge\b|\bdischarge\s+from\b|\bfollowing\s+discharge\b", Opt);
    private static readonly Regex LetterAdmission = new(@"\b(?:was|were|been|being)\s+admitted\b|\bfollowing\s+(?:[a-z-]+\s+){0,3}admission\b|\badmitted\s+(?:to|for|overnight|on)\b|\bduring\s+(?:her|his|their|this)\s+admission\b|\bhospital\s+admission\b", Opt);
    private static readonly Regex SourceDischargePlan = new(@"\bdischarge\s+(?:patient|pt|her|him|home|today|tomorrow|planned?|date|on\b|in\b|from\b)|\b(?:for|to\s+be|will\s+be|being|before|prior\s+to|after|on)\s+discharged?\b", Opt);

    // The tense the source records. "Discharge patient" under a plan is planned; "patient discharged" is completed.
    private static readonly Regex SourcePlanned = new(@"\b(?:to\s+be|will\s+be|being)\s+discharged\b|\bplanned\s+discharge\b|\bdischarge\s+(?:is\s+)?(?:planned|tomorrow|today|patient|pt|home|her|him|on\s+\d|next)\b|\b(?:for|ready\s+for|fit\s+for)\s+discharge\b", Opt);
    private static readonly Regex SourceCompleted = new(@"\b(?:was|has\s+been|been|patient|pt|she|he)\s+discharged\b|\bdischarged\s+(?:home|on|today|yesterday|from)\b", Opt);
    private static readonly Regex LetterCompleted = new(@"\b(?:was|has\s+been|have\s+been)\s+discharged\b", Opt);
    private static readonly Regex LetterPresent = new(@"\b(?:is|are)\s+being\s+discharged\b|\b(?:will|is\s+to)\s+be\s+discharged\b", Opt);

    private static readonly Regex CompressedOpening = new(@"\b(?:Mr|Mrs|Ms|Mx|Miss|Dr)\s+[A-Z][\w'’-]*(?:\s+[A-Z][\w'’-]*)?,\s*(?:discharged|admitted|transferred)\b|,\s*discharged\s+(?:today|yesterday|this\b|on\b)[^.]*\band\s+(?:to\s+)?request\b", RegexOptions.CultureInvariant);
    private static readonly Regex IntoYourCare = new(@"\b(?:into|back\s+(?:in)?to|return(?:s|ed|ing)?\s+to|transfer(?:red|ring)?\s+to|under)\s+your\s+care\b", Opt);
    private static readonly Regex SourceSupportsCare = new(@"\b(?:your|ongoing|continued|continuing)\s+care\b|\binto\s+(?:the\s+)?care\b|\btransfer(?:red|ring)?\b|\bhand\s?over\b|\btake\s+over\b|\breturn(?:s|ed|ing)?\s+to\s+(?:the\s+)?(?:GP|community|care|home)\b|\bcare\s+of\b", Opt);

    private static readonly Regex RequestOpen = new(@"\bwould\s+(?:be\s+(?:most\s+|very\s+)?grateful|appreciate)\b|\bplease\s+(?!find\b|do\s+not\b)[a-z]+\b|\b(?:could|would)\s+you\b", Opt);
    private static readonly Regex ContactOffer = new(@"hesitate\s+to\s+(?:contact|call)|(?:please|kindly)\s+contact\s+me|feel\s+free\s+to\s+(?:contact|call)", Opt);
    private static readonly Regex IntroRequest = new(@"\b(?:request(?:ing)?|ask(?:ing)?|seek(?:ing)?|refer(?:ring)?)\b(?<rest>.*)$", Opt | RegexOptions.Singleline);
    private static readonly Regex ClosureVerb = new(@"\b(?:if\s+you\s+could|if\s+you\s+would|could\s+you|would\s+you)\s+(?:please\s+|kindly\s+)?(?:also\s+)?(?<verb>[a-z]+)", Opt);
    private static readonly Regex PersonName = new(@"\b(?:Mr|Mrs|Ms|Mx|Miss|Dr)\s+[A-Z][\w'’-]*(?:\s+[A-Z][\w'’-]*)?(?:['’]s)?", RegexOptions.CultureInvariant);
    private static readonly Regex FollowUpWord = new(@"\b(?:review|reviewed|follow[- ]up|appointment)\b", Opt);
    private static readonly Regex Word = new(@"[a-z][a-z'’-]{2,}", RegexOptions.CultureInvariant);

    private static readonly HashSet<string> RequestFraming = new(StringComparer.Ordinal)
    {
        "would", "grateful", "appreciate", "could", "please", "kindly", "your", "you", "her", "his", "him", "she", "the", "and", "for", "with",
        "that", "this", "these", "those", "from", "have", "has", "been", "who", "which", "further", "also", "any", "all", "their", "them", "into",
        "appropriate", "if", "clinically", "indicated", "are", "was", "were", "will", "our", "when", "until", "pending",
    };

    // A verb that describes taking a patient on, rather than a clinical task the source would have to plan.
    private static readonly HashSet<string> GeneralReaderVerbs = new(StringComparer.Ordinal)
    {
        "assess", "review", "see", "examine", "evaluate", "manage", "advise", "provide", "continue", "arrange", "consider", "follow", "take", "treat",
        "offer", "undertake", "perform", "organise", "organize", "investigate", "admit", "accept", "help", "assist", "support", "refer", "commence",
        "start", "confirm",
    };

    private static readonly HashSet<string> RequestBearingTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "routine_referral", "urgent_referral", "discharge", "transfer_letter", "non_medical_referral",
    };

    public static IReadOnlyList<WritingEditorialFlag> Review(string? taskText, IReadOnlyList<string> caseNoteLines, string? letterText, string? letterType)
    {
        var flags = new List<(string Code, string Message, string? Quote)>();
        var task = taskText ?? string.Empty;
        var lines = caseNoteLines.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var source = string.Join("\n", lines) + "\n" + task;
        var letter = letterText ?? string.Empty;
        var paragraphs = WritingReaderKnowledge.BodyParagraphs(letter);
        var body = string.Join("\n", paragraphs);
        var intro = paragraphs.Count > 0 ? paragraphs[0] : string.Empty;

        // Reader: who this is to the patient, what they hold and what the task asks for.
        var reader = WritingReaderKnowledge.Review(task, lines, letter, letterType);
        var gpHandover = WritingReaderKnowledge.IsGpHandover(task, string.Join("\n", lines), letterType);
        if (reader.NeedsHumanReview)
            flags.Add(("reader_unclear", "The task names a GP but neither the task nor the notes say whether they know the patient. Record the evidence and a human decision before approval: never assume.", reader.Evidence));
        foreach (var item in reader.KnownBackground)
            flags.Add(("known_background", "This reader already knows the patient and this sentence restates a background line (" + item.Category + "). Keep it only if it is new, changed, needed for the action or safety, or asked for by the task.", item.Sentence));
        if (reader.TaskAsksForHistory && !WritingReaderKnowledge.CoversBackground(lines, letter))
            flags.Add(("task_history_missing", "The task asks for history or background and the letter draws on none of the notes' background lines. An explicit task requirement overrides the known-reader omission.", null));
        if (reader.TaskAsksForMedicines && !WritingReaderKnowledge.CoversMedicines(lines, letter))
            flags.Add(("task_medicines_missing", "The task mentions medication and the letter draws on none of the notes' medicine lines. Check the task requirement is answered.", null));
        if (reader.Relationship == "new_doctor"
            && (!WritingReaderKnowledge.CoversBackground(lines, letter) || !WritingReaderKnowledge.CoversMedicines(lines, letter)))
            flags.Add(("new_reader_background_missing", "This reader is new to the patient and the letter leaves out the notes' background or medicines. Check nothing essential for safe continuation is missing.", null));

        // Function: what the source proves, whatever the catalogue says.
        var strippedLetter = DischargeFalseFriend.Replace(body, string.Empty);
        var strippedSource = DischargeFalseFriend.Replace(source, string.Empty);
        var markers = WritingCaseNotesMarkerExtractor.Derive(strippedSource);
        var discharge = LetterDischarge.Match(strippedLetter);
        if (discharge.Success && !markers.DischargeDocumented && !SourceDischargePlan.IsMatch(strippedSource))
            flags.Add(("discharge_unproven", "The letter states a discharge the task and notes do not prove. Use the simple update or referral form, whatever the catalogue code says.", discharge.Value));
        var admission = LetterAdmission.Match(strippedLetter);
        if (admission.Success && !markers.AdmissionDocumented)
            flags.Add(("admission_unproven", "The letter states an admission the task and notes do not prove.", admission.Value));

        var planned = SourcePlanned.IsMatch(strippedSource);
        var completed = SourceCompleted.IsMatch(strippedSource);
        var letterCompleted = LetterCompleted.Match(strippedLetter);
        var letterPresent = LetterPresent.Match(strippedLetter);
        if (letterCompleted.Success && planned && !completed)
            flags.Add(("discharge_tense", "The letter says the discharge is complete, while the source only plans it. Check the timeline: \"is being discharged\" or \"will be discharged\".", letterCompleted.Value));
        if (letterPresent.Success && completed && !planned)
            flags.Add(("discharge_tense", "The letter says the discharge is still to come, while the source records it as done. Check the timeline: \"was discharged\" or \"has been discharged\".", letterPresent.Value));

        var compressed = CompressedOpening.Match(intro);
        if (compressed.Success)
            flags.Add(("compressed_opening", "The opening is compressed. Write it as a full clause: who the patient is, what happened and what the reader is asked to do.", compressed.Value));
        var care = IntoYourCare.Match(strippedLetter);
        if (care.Success && !SourceSupportsCare.IsMatch(strippedSource))
            flags.Add(("into_care_unsupported", "\"Your care\" needs a transfer or ongoing responsibility the task supports.", care.Value));

        // A documented follow-up the letter leaves out: often right for this reader, but a person or reviewer must decide.
        if (!string.IsNullOrWhiteSpace(markers.FollowUpDate) && !FollowUpWord.IsMatch(body))
            flags.Add(("follow_up_not_mentioned", "The notes document a follow-up and the letter does not mention it. Keep it out only if it does not matter to this reader.", markers.FollowUpDate));

        // Requests: stated once, and only when documented.
        var hasContact = paragraphs.Count >= 2 && ContactOffer.IsMatch(paragraphs[^1]);
        var closure = hasContact && paragraphs.Count >= 3 ? paragraphs[^2] : null;
        var closureIsRequest = closure is not null && RequestOpen.IsMatch(closure);
        if (hasContact && !closureIsRequest && !gpHandover
            && RequestBearingTypes.Contains(WritingLetterTypeTaxonomy.ToLegacyLetterType(letterType)))
            flags.Add(("closure_no_request", "No closure request. Correct when the only documented action is already in the introduction. Confirm that the source documents no distinct next step.", null));
        if (closureIsRequest)
        {
            var requestSentence = Regex.Split(closure!, @"(?<=[.!?])\s+")[0];
            var introRequest = IntroRequest.Match(intro);
            if (introRequest.Success)
            {
                var closureStems = Stems(requestSentence);
                var shared = closureStems.Intersect(Stems(introRequest.Groups["rest"].Value)).Count();
                if (shared >= 2 && shared * 2 >= closureStems.Count)
                    flags.Add(("closure_may_repeat_intro", "The closing request may ask for the same thing as the introduction in different words. The same functional request appears once.", requestSentence));
            }
            if (!IntroRequest.IsMatch(intro) && !gpHandover)
                flags.Add(("intro_no_reader_action", "The closure asks the reader to do something the opening does not mention. Confirm the opening still says what the reader needs to do, or that this letter's purpose is informational.", intro.Length > 120 ? intro[..120] : intro));
            var verb = ClosureVerb.Match(requestSentence);
            if (verb.Success)
            {
                var action = verb.Groups["verb"].Value.ToLowerInvariant();
                if (!GeneralReaderVerbs.Contains(action) && !Stems(source).Contains(Stem(action)))
                    flags.Add(("closure_action_unsupported", "Neither the task nor the notes use this action. A request the source does not document must not be invented because it sounds reasonable.", requestSentence));
            }
        }

        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = new List<WritingEditorialFlag>(flags.Count);
        foreach (var (code, message, quote) in flags)
        {
            seen[code] = seen.GetValueOrDefault(code) + 1;
            result.Add(new WritingEditorialFlag(seen[code] == 1 ? code : code + "#" + seen[code], code, message, quote));
        }
        return result;
    }

    private static HashSet<string> Stems(string text)
        => Word.Matches(PersonName.Replace(text, " ").ToLowerInvariant())
            .Select(m => m.Value)
            .Where(w => !RequestFraming.Contains(w))
            .Select(Stem)
            .ToHashSet(StringComparer.Ordinal);

    // Prefix match, so endocrinologist, endocrinological and endocrinology compare as one word family.
    private static string Stem(string word) => word.Length > 6 ? word[..6] : word;
}
