namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>
/// Golden cases of the booklet-text incident (owner brief 10 Nov 2026, matrix T01-T17), run through the REAL pure functions
/// (booklet filter, confidence gate, second-read parser, photo-check parser and its machine decision, feedback check, the
/// candidate-text cleaner and the change limit) on an admin click as part of the Paper-Based self-check. It calls no provider,
/// writes nothing, never runs on a schedule and never in CI. Provider behaviour (the real second read, the real photo check)
/// is proven on real letters, not here: docs/WRITING-PAPER-BOOKLET-INCIDENT-2026-11-10.md section 7.
/// </summary>
public static class WritingPaperIncidentSelfCheck
{
    // De-identified from the incident (9 Nov 2026): the end of page 1 and the whole of page 2 of the referral.
    private const string Page1Handwriting =
        "after an acute MI in 2011. His FBG was 7.5-25 mmol/L and his HbAc\nwas 10%. He takes Novorapid and Lantus injections, metformin, metoprolol,\naspirin, rosuvastatin, nifedipine and hydrochlorothiazide.";

    private const string Page2Handwriting =
        "I am therefore referring him for your specialist advice. Kindly counsel\nhim on his medications.\n\nPlease contact me if you require any additional information.\n\nYours faithfully,\nGeneral Practitioner";

    private const string HeaderV1 =
        "Please record your answer on this page within the lines provided.\n\n(Only answers on Page 2 and Page 3 within the lines provided will be marked.)";

    private const string HeaderV2 =
        "OET Writing sub-test - Answer booklet 1\n[CANDIDATE NO.] WRITING SUB-TEST - ANSWER BOOKLET 02/04\n2/4\nPlease record your answer on this page.\n(Only answers on Page 1 and Page 2 will be marked.)\nSAMPLE";

    public static IReadOnlyList<WritingPaperConfidenceGate.SelfCheckCase> Run()
    {
        var cases = new List<WritingPaperConfidenceGate.SelfCheckCase>();
        void Add(string name, string expected, string actual) => cases.Add(new(name, expected, actual, expected == actual));

        var options = new PaperGateOptions(true, 12, ShortReadPercent: 70, MarkOnSecondRead: true, RepeatLimit: 5, FilterBooklet: true);
        var noBookletOptions = options with { FilterBooklet = false };

        // T01: the incident. Read 1 carries the printed header, read 2 (correctly) does not.
        var incident = new List<PaperPageRead>
        {
            new(1, Page1Handwriting, Page1Handwriting),
            new(2, HeaderV1 + "\n\n" + Page2Handwriting, Page2Handwriting),
        };
        var before = WritingPaperConfidenceGate.Evaluate(incident, noBookletOptions);
        Add("T01 baseline (filter off) reproduces the 9 Nov failure: booklet text graded on page 2", "contaminated",
            WritingPaperBookletFilter.ContainsBookletText(before.Transcript) ? "contaminated" : "clean");
        var after = WritingPaperConfidenceGate.Evaluate(incident, options);
        Add("T01 printed instruction absent from the assessed text", "clean",
            WritingPaperBookletFilter.ContainsBookletText(after.Transcript) ? "contaminated" : "clean");
        Add("T01 the correct second read is no longer called cut off", "complete",
            after.Flags.Any(f => f.Kind == WritingPaperConfidenceGate.KindSecondReadIncomplete) ? "incomplete" : "complete");
        Add("T01 real handwriting kept (closing request present)", "kept",
            after.Transcript.Contains("Kindly counsel", StringComparison.Ordinal) && after.Transcript.Contains("hydrochlorothiazide", StringComparison.Ordinal) ? "kept" : "lost");
        Add("T01 the removed lines are recorded as excluded evidence", "recorded",
            after.Excluded.Count(e => e.Kind == WritingPaperConfidenceGate.KindBookletText) >= 2 ? "recorded" : "missing");

        // T02: the blank sample booklet header (title, candidate number, page number, SAMPLE, "Page 1 and Page 2").
        var sample = WritingPaperConfidenceGate.Evaluate(
            [new PaperPageRead(1, HeaderV2 + "\n" + Page2Handwriting, Page2Handwriting, PrintedLines: ["2/4", "SAMPLE"], HandwrittenLines: Page2Handwriting.Split('\n'))],
            options);
        Add("T02 sample variant: no header, page number, QR text or SAMPLE in the transcript", "clean",
            sample.Transcript.Contains("SAMPLE", StringComparison.Ordinal) || sample.Transcript.Contains("2/4", StringComparison.Ordinal)
                || sample.Transcript.Contains("ANSWER BOOKLET", StringComparison.OrdinalIgnoreCase) || WritingPaperBookletFilter.ContainsBookletText(sample.Transcript)
                ? "contaminated" : "clean");

        // T03: the older "Page 2 and Page 3" wording, and an OCR-distorted variant, with no page-index assumption.
        Add("T03 older variant recognised", "instruction",
            WritingPaperBookletFilter.FamilyOf("(Only answers on Page 2 and Page 3 within the lines provided will be marked.)") ?? "none");
        Add("T03 a booklet with other page numbers recognised", "instruction",
            WritingPaperBookletFilter.FamilyOf("(Only answers on Page 4 and Page 5 will be marked.)") ?? "none");
        Add("T03 OCR-distorted instruction recognised", "instruction",
            WritingPaperBookletFilter.FamilyOf("Pleaserecord yuor answer on this page within the lines provded.") ?? "none");

        // T04 / T16: the candidate genuinely handwrites instruction-like words: kept and sent to the photo check, never deleted by wording alone.
        const string ownWords = "Please record your answer on this page within the lines provided.";
        var genuine = WritingPaperConfidenceGate.Evaluate(
            [new PaperPageRead(1, Page2Handwriting + "\n" + ownWords, Page2Handwriting + "\n" + ownWords, HandwrittenLines: (Page2Handwriting + "\n" + ownWords).Split('\n'))],
            options);
        Add("T04/T16 handwritten instruction-like line kept, not deleted by string matching", "kept",
            genuine.Transcript.Contains(ownWords, StringComparison.Ordinal) ? "kept" : "deleted");
        Add("T04/T16 that line is sent to the photo check, never graded unchecked", "held",
            genuine.Flags.Any(f => f.Kind == WritingPaperConfidenceGate.KindSourceUnconfirmed) && !genuine.Pass ? "held" : "passed");

        // T05: handwriting on the same OCR line as the printed instruction is kept.
        var glued = WritingPaperBookletFilter.Strip("Please record your answer on this page within the lines provided. I am writing to refer Mr Smith urgently.");
        Add("T05 handwriting touching the printed line retained", "retained",
            glued.Text.Contains("I am writing to refer Mr Smith urgently.", StringComparison.Ordinal) && !WritingPaperBookletFilter.ContainsBookletText(glued.Text) ? "retained" : "lost");
        Add("T05 a short handwritten date line is never taken for a page number", "kept",
            WritingPaperBookletFilter.FamilyOf("3/11") is null ? "kept" : "removed");

        // T08: a case-notes sheet uploaded with the answer is left out and checked.
        var withNotes = WritingPaperConfidenceGate.Evaluate(
            [new PaperPageRead(1, Page2Handwriting, Page2Handwriting), new PaperPageRead(2, "Patient: Mr X. DOB 01/01/1960. Notes...", "Patient: Mr X. DOB 01/01/1960. Notes...", ExcludedReason: "Page 2 looks like printed case notes, not the handwritten letter.")],
            options);
        Add("T08 case notes not in the transcript", "excluded",
            withNotes.Transcript.Contains("DOB 01/01/1960", StringComparison.Ordinal) ? "merged" : "excluded");
        Add("T08 the left-out page goes to the photo check", "held", withNotes.Pass ? "passed" : "held");

        // P1-05: the booklet's printed page numbers fix an out-of-order upload.
        var ordered = WritingPaperConfidenceGate.Evaluate(
            [new PaperPageRead(1, Page2Handwriting, Page2Handwriting, Order: 2), new PaperPageRead(2, Page1Handwriting, Page1Handwriting, Order: 1)],
            options);
        Add("P1-05 pages assembled in booklet order", "page 1 first",
            ordered.Transcript.StartsWith("after an acute MI", StringComparison.Ordinal) ? "page 1 first" : "upload order");

        // T12 / T14: a faulty extraction labels the printed instruction as handwriting in BOTH reads: never graded unchecked.
        var faulty = WritingPaperConfidenceGate.Evaluate(
            [new PaperPageRead(1, HeaderV1 + "\n" + Page2Handwriting, HeaderV1 + "\n" + Page2Handwriting, HandwrittenLines: (HeaderV1 + "\n" + Page2Handwriting).Split('\n'))],
            options);
        Add("T12 faulty extraction: instruction flagged for the independent photo check", "held",
            faulty.Flags.Any(f => f.Kind == WritingPaperConfidenceGate.KindSourceUnconfirmed) && !faulty.Pass ? "held" : "passed");
        var photo = new PaperSourceCheck("fail",
            [new PaperSourceCheckFinding("Please record your answer on this page within the lines provided.", "printed", 1)],
            [], [], "Printed header in transcript.", "test", 1);
        var settled = WritingPaperProcessingService.ApplyMachineCheck(
            "Please record your answer on this page within the lines provided.\n" + Page2Handwriting, photo, [], []);
        Add("T14 photo check + booklet wording remove the printed line even when every read agreed", "removed",
            settled.Transcript.Contains("record your answer", StringComparison.OrdinalIgnoreCase) ? "kept" : "removed");
        var conflicting = WritingPaperProcessingService.ApplyMachineCheck(
            ownWords + "\n" + Page2Handwriting,
            new PaperSourceCheck("fail", [new PaperSourceCheckFinding(ownWords, "printed", 1)], [], [], null, "test", 1),
            [],
            [new WritingPaperService.PageProvenance(Guid.Empty, 1, "answer", true, [], null, [new PaperReadLine(ownWords, "handwritten", null, false)])]);
        Add("T16 photo check vs second read disagree: the candidate decides, nothing deleted", "candidate",
            !conflicting.Verified && conflicting.Transcript.Contains(ownWords, StringComparison.Ordinal) ? "candidate" : "deleted");
        Add("Photo check: a hyphen or a space is not a misreading", "same",
            WritingPaperProcessingService.SameReading("No Qwave", "No Q-wave") ? "same" : "different");
        Add("Photo check: a decimal point still counts (1.5 mg vs 15 mg)", "different",
            WritingPaperProcessingService.SameReading("15 mg", "1.5 mg") ? "same" : "different");
        Add("T15 an unreadable photo-check reply is never a pass", "no verdict",
            WritingPaperSourceCheck.ParseCheck("I could not compare these pages.", "test", 1, []) is null ? "no verdict" : "verdict");
        var skipped = WritingPaperSourceCheck.ParseCheck("{\"verdict\":\"pass\",\"items\":[]}", "test", 1, [new PaperCheckItem("i1", 1, "dose", "50 mg", "")]);
        Add("T15 a point the photo check skipped is not confirmed", "unconfirmed",
            skipped is { Clean: false } ? "unconfirmed" : "confirmed");

        // T13: draft feedback criticising the template instruction is rejected.
        var excluded = after.Excluded.Select(e => WritingPaperBookletFilter.Norm(e.Text)).ToList();
        Add("T13 feedback quoting the printed instruction is unsupported", "rejected",
            WritingPaperFeedbackGate.CitesNonCandidateText("Please record your answer on this page within the lines provided.", excluded, after.Transcript) ? "rejected" : "accepted");
        Add("T13 feedback on the candidate's own words is kept", "accepted",
            WritingPaperFeedbackGate.CitesNonCandidateText("Kindly counsel him on his medications.", excluded, after.Transcript) ? "rejected" : "accepted");

        // Second read: structured reply with provenance, and a reply cut off part-way.
        var parsed = WritingPaperSourceCheck.ParseRead(
            "{\"page\":{\"kind\":\"answer\",\"readable\":true,\"issues\":[],\"printedPageNumber\":\"2\"},\"lines\":[" +
            "{\"text\":\"Please record your answer on this page.\",\"origin\":\"printed\",\"box\":[40,60,70,900]}," +
            "{\"text\":\"I am therefore referring him.\",\"origin\":\"handwritten\",\"box\":[120,60,150,900]}]}");
        Add("Read 2 JSON: printed line kept out of the handwriting text", "handwriting only",
            parsed.Structured && parsed.Text == "I am therefore referring him." && parsed.Lines.Count(l => l.Origin == "printed") == 1 ? "handwriting only" : "wrong");
        Add("Read 2 JSON: printed page number read", "2", WritingPaperSourceCheck.PrintedPageIndex(parsed.Page?.PrintedPageNumber)?.ToString() ?? "none");
        var cut = WritingPaperSourceCheck.ParseRead("{\"lines\":[{\"text\":\"I am writing\",\"origin\":\"handwritten\"},{\"text\":\"to ref");
        Add("Read 2 JSON cut off: finished lines recovered, read marked incomplete", "truncated",
            cut.Truncated && cut.Text == "I am writing" ? "truncated" : "other");

        // P2-08: one "Suggested fix" label.
        Add("P2-08 duplicated Suggested fix label removed", "Delete both paragraphs.",
            OetLearner.Api.Services.Writing.WritingCandidateText.Clean("Suggested fix: Delete both paragraphs."));

        // P1-07 / T10: a correction is a fix of misread words, never a rewrite.
        var small = WritingPaperTextDiff.Compare(Page2Handwriting, Page2Handwriting.Replace("Kindly", "Kindy"));
        Add("P1-07 a one-word correction is within the limit", "allowed", small.ChangedPercent <= 10 && small.Changes.Count == 1 ? "allowed" : "refused");
        var rewrite = WritingPaperTextDiff.Compare(Page2Handwriting, "Dear Doctor, I would be grateful if you could review this patient urgently and adjust his insulin regimen as needed.");
        Add("P1-07 a rewrite is over the limit", "refused", rewrite.ChangedPercent > 15 ? "refused" : "allowed");
        return cases;
    }
}
