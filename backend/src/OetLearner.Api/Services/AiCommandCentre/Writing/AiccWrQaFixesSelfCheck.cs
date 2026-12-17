using System.Text.Json;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiCommandCentre.Library;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

/// <summary>
/// Self-check rows for the Writing Factory fixes of the production QA review of 5 Dec 2026: the task sheet prints each standard OET answer line
/// exactly once (whether or not the stored instruction already carries it), and a job with no profession is refused instead of being written as
/// Medicine. Pure functions on invented fixtures: no provider call, nothing written.
/// </summary>
public static class AiccWrQaFixesSelfCheck
{
    private const string Group = "Writing Factory QA 5 Dec";
    private const int Min = 180;
    private const int Max = 200;

    private static readonly string[] Recipient = ["Dr Ali Khan", "City Clinic", "Newtown"];
    private const string Purpose = "to refer the patient for assessment";

    public static void Rows(Action<string, string, bool, string> check)
    {
        // An older stored instruction that already carries every standard line, the recipient and the purpose: nothing is printed a second time.
        var full = AiccWrTaskSheet.Plan(
            "Using the information in the case notes, write a letter to Dr Ali Khan, City Clinic, Newtown, to refer the patient for assessment.\n"
            + "In your answer:\n- Expand the relevant notes into complete sentences\n- Do not use note form\n- Do not include irrelevant information\n"
            + "- Use letter format\nThe body of the letter should be approximately 180-200 words long.",
            Recipient, Purpose, Min, Max);
        check(Group, "Task sheet: boilerplate already in the instruction is not printed again",
            full.AnswerLines.Count == 0 && !full.PrintAnswerHeading && !full.PrintRecipient && !full.PrintPurpose,
            Describe(full));

        // A task-only instruction (the new prompt rule): the platform prints every standard line, the recipient and the purpose once.
        var bare = AiccWrTaskSheet.Plan("Using the information in the case notes, write a letter of referral to Dr Ali Khan.", Recipient, Purpose, Min, Max);
        var standard = AiccWrTaskSheet.StandardLines(Min, Max);
        check(Group, "Task sheet: a task-only instruction gets every standard line once, with the recipient and the purpose",
            bare.AnswerLines.SequenceEqual(standard) && bare.PrintAnswerHeading && bare.PrintRecipient && bare.PrintPurpose,
            Describe(bare));

        // Only one standard line in the instruction: that one is skipped, the other three are printed under the heading.
        var partial = AiccWrTaskSheet.Plan("Write a letter to Dr Ali Khan. Use letter format.", Recipient, Purpose, Min, Max);
        check(Group, "Task sheet: a standard line already in the instruction is skipped, the rest are printed once",
            partial.AnswerLines.Count == 3 && !partial.AnswerLines.Contains(standard[2]) && partial.PrintAnswerHeading,
            Describe(partial));

        // No silent Medicine: a job input without a profession, or one that cannot be read, is refused with a plain message.
        check(Group, "Job input: no profession is refused, never written as Medicine", Refused("{\"mode\":\"writing_full\"}"), "input without a profession");
        check(Group, "Job input: unreadable input is refused, never written as Medicine", Refused("{not json"), "unreadable input");
        var physio = AiccWrPrompts.ReadInput("{\"profession\":\"Physiotherapy\",\"letterType\":\"LT-RR\"}");
        check(Group, "Job input: a stored profession is kept", physio.Profession == "Physiotherapy", "profession " + physio.Profession);

        try
        {
            MedicineDateRows(check);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            check("Writing Factory OW-012", "The medicine-date checks ran to the end", false, ex.GetType().Name + ": " + ex.Message);
        }
    }

    // OW-012 (owner decision 17 Dec 2026, final QA checklist 16 Dec item 06): a medicine start or stop date must be recorded for THAT
    // medicine (its own note line or the date heading above it), not merely somewhere in the notes. Pure analyser fixtures, nothing written.
    private static void MedicineDateRows(Action<string, string, bool, string> check)
    {
        const string group = "Writing Factory OW-012";
        var invented = MedicineContent("Cardiology review on 12/01/2026.", "Started amlodipine 5 mg once daily.", "Amlodipine was started on 12/01/2026.");
        var sentence = AiccWrAnalyser.Analyse(invented);
        var s2 = sentence.Evidence.Sentences.FirstOrDefault(x => x.Id == "s2");
        var sentenceFlagged = s2?.Flags.Contains("medication_date_unrecorded") == true
            && sentence.Issues.Any(i => i.Category == "unsupported_clinical_fact" && i.Explanation.Contains("not recorded for Amlodipine", StringComparison.Ordinal));
        check(group, "A medicine start date taken from another line's date is flagged in the sentence",
            sentenceFlagged, $"flags [{FlagsText(s2)}]; {sentence.Issues.Count} issue(s)");

        var recorded = MedicineContent("Cardiology review on 12/01/2026.", "Started amlodipine 5 mg once daily on 12/01/2026.", "Amlodipine was started on 12/01/2026.");
        var accepted = AiccWrAnalyser.Analyse(recorded);
        var acceptedSentence = accepted.Evidence.Sentences.FirstOrDefault(x => x.Id == "s2");
        check(group, "The same sentence is accepted when the medicine's own line records the date",
            acceptedSentence is not null && !acceptedSentence.Flags.Contains("medication_date_unrecorded")
            && !accepted.Issues.Any(i => i.Explanation.Contains("not recorded for Amlodipine", StringComparison.Ordinal)),
            $"flags [{FlagsText(acceptedSentence)}]");

        var underHeading = MedicineContent("Cardiology review on 12/01/2026.", "Started amlodipine 5 mg once daily.", "Amlodipine was started on 12/01/2026.", heading: "12/01/2026");
        var heading = AiccWrAnalyser.Analyse(underHeading);
        var headingSentence = heading.Evidence.Sentences.FirstOrDefault(x => x.Id == "s2");
        check(group, "A date recorded by the date heading above the medicine's line is accepted",
            headingSentence is not null && !headingSentence.Flags.Contains("medication_date_unrecorded")
            && !heading.Issues.Any(i => i.Explanation.Contains("not recorded for Amlodipine", StringComparison.Ordinal)),
            $"flags [{FlagsText(headingSentence)}]");

        var skeletonInvented = MedicineContent("Cardiology review on 12/01/2026.", "Started amlodipine 5 mg once daily.", "Amlodipine was started on 12/01/2026.", skeletonStart: "2026-01-12");
        var skeleton = AiccWrAnalyser.Analyse(skeletonInvented);
        var skeletonIssue = skeleton.Issues.Any(i => i.Anchor == "factSkeleton.medications[0].startDate" && i.Severity == AiccSeverities.High);
        check(group, "A skeleton medicine start date the medicine's line does not record is a high finding",
            skeletonIssue, skeleton.Issues.Any(i => i.Anchor == "factSkeleton.medications[0].startDate") ? "high finding present" : "no finding");

        var skeletonRecorded = MedicineContent("Cardiology review on 12/01/2026.", "Started amlodipine 5 mg once daily on 12/01/2026.", "Amlodipine was started on 12/01/2026.", skeletonStart: "2026-01-12");
        var skeletonOk = AiccWrAnalyser.Analyse(skeletonRecorded);
        check(group, "The skeleton date is accepted when the medicine's own line records it",
            !skeletonOk.Issues.Any(i => i.Anchor == "factSkeleton.medications[0].startDate"),
            skeletonOk.Issues.Any(i => i.Anchor == "factSkeleton.medications[0].startDate") ? "finding present" : "no finding");
    }

    private static string FlagsText(AiccWrSentenceEvidence? sentence)
        => sentence is null ? "-" : string.Join(",", sentence.Flags);

    private static string MedicineContent(string reviewLine, string medicineLine, string sentence, string? skeletonStart = null, string? heading = null)
    {
        var notes = new List<object> { new { n = 1, text = reviewLine, relevance = "supporting", kind = "fact" } };
        var n = 2;
        if (heading is not null)
        {
            notes.Add(new { n = n++, text = heading, relevance = "unlabelled", kind = "heading" });
        }

        var medLine = n;
        notes.Add(new { n = medLine, text = medicineLine, relevance = "essential", kind = "fact" });
        return JsonSerializer.Serialize(new
        {
            letterType = "LT-RR",
            profession = "Medicine",
            setting = "outpatient",
            recipient = new { name = "Dr A Khan", role = "General Practitioner", knowsPatient = false, address = new[] { "City Clinic", "Newtown" } },
            task = new
            {
                instruction = "Write a letter to Dr A Khan referring the patient for review.",
                writerRole = "Hospital doctor",
                todayDate = "15/01/2026",
                purpose = "to refer the patient for review",
                expectedAction = "review the patient",
            },
            factSkeleton = new
            {
                patient = new { title = "Mr", name = "John Smith", dateOfBirth = "01/01/1980", age = 46, sex = "male" },
                letterDate = "15/01/2026",
                events = Array.Empty<object>(),
                medications = new[]
                {
                    new { id = "m1", name = "Amlodipine", dose = "5", unit = "mg", frequency = "once daily", route = "oral", startDate = skeletonStart, stopDate = (string?)null, status = "current" },
                },
                findings = Array.Empty<object>(),
                writerRole = "Hospital doctor",
                requestedAction = "review the patient",
            },
            caseNotes = notes,
            modelAnswer = new
            {
                recipientBlock = new[] { "Dr A Khan", "City Clinic", "Newtown" },
                date = "15/01/2026",
                salutation = "Dear Dr Khan,",
                reLine = "Re: Mr John Smith",
                closing = "Yours sincerely,",
                signOff = "Dr B Ali",
                sentences = new[]
                {
                    new { id = "s1", paragraphRole = "introduction", text = "I am writing to refer Mr John Smith for review.", sourceRefs = Array.Empty<int>(), paragraph = 1 },
                    new { id = "s2", paragraphRole = "treatment", text = sentence, sourceRefs = new[] { medLine }, paragraph = 2 },
                    new { id = "s3", paragraphRole = "contact", text = "Should there be any queries, kindly do not hesitate to contact me.", sourceRefs = Array.Empty<int>(), paragraph = 3 },
                },
            },
        });
    }

    private static bool Refused(string json)
    {
        try
        {
            AiccWrPrompts.ReadInput(json);
            return false;
        }
        catch (ApiException ex)
        {
            return ex.Code == "aicc_job_profession_missing";
        }
    }

    private static string Describe(AiccWrTaskSheetPlan plan)
        => $"{plan.AnswerLines.Count} standard line(s) printed, heading {(plan.PrintAnswerHeading ? "printed" : "not printed")}, "
           + $"recipient {(plan.PrintRecipient ? "printed" : "not printed")}, purpose {(plan.PrintPurpose ? "printed" : "not printed")}";
}
