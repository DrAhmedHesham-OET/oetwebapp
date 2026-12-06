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
