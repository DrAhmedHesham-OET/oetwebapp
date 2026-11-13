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
        Add("T16 photo check vs second read disagree: the line is put to the owner as a word-level doubt, nothing deleted", "owner",
            !conflicting.Verified && conflicting.Issues.Count == 1 && conflicting.Transcript.Contains(ownWords, StringComparison.Ordinal) ? "owner" : "deleted");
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

        // ── Owner word review (13 Nov 2026, B01-B12 and T19-T29): the pure rules, on invented words. No provider, nothing written. ──
        static bool Settled(WordIssue i) => WritingPaperWordRules.Decide(i);

        var splitDate = new WordIssue { Kind = "date", Text = "13/06/2020", CheckSeen = "18/06/2020", CheckStatus = "different", BlindText = "13/06/2020", BlindLegible = true };
        Add("T03 a date the photo check and the blind read split on is never settled by a vote: it goes to the owner", "owner",
            Settled(splitDate) ? "settled" : "owner");
        Add("T03 a date the reads split on, with no photo check, is not settled by the blind read joining one side", "owner",
            Settled(new WordIssue { Kind = "date", Text = "13/06/2020", CheckStatus = "none", BlindText = "13/06/2020", BlindLegible = true }) ? "settled" : "owner");
        var agreedDate = new WordIssue { Kind = "date", Text = "13/06/2020", CheckSeen = "18/06/2020", CheckStatus = "different", BlindText = "18/06/2020", BlindLegible = true };
        Add("T03 two independent image readings agree: the date is what the image shows, not what the transcript said", "18/06/2020",
            Settled(agreedDate) ? agreedDate.ResolvedText ?? "none" : "owner");
        var tophus = new WordIssue { Kind = "word", Text = "tophus", CheckSeen = null, CheckStatus = "unclear", BlindText = "tophes", BlindLegible = true };
        Add("T04 tophus vs tophes: a blind read that differs from the transcript is never an autocorrect: the owner decides", "owner",
            Settled(tophus) ? "settled" : "owner");
        var kept = new WordIssue { Kind = "word", Text = "shewed", CheckSeen = "showed", CheckStatus = "different", BlindText = "shewed", BlindLegible = true };
        Add("T05 an authentic spelling stays as written when the blind read sees the same", "shewed",
            Settled(kept) ? kept.ResolvedText ?? "none" : "owner");
        Add("T10 an unreadable blind read goes to the owner", "owner",
            Settled(new WordIssue { Kind = "word", Text = "together", CheckStatus = "unclear", BlindText = "[?]", BlindLegible = false }) ? "settled" : "owner");
        var unreadable = new WordIssue { Kind = "illegible", Text = "[?]", CheckSeen = "tablet", CheckStatus = "different", BlindText = "tablet", BlindLegible = true };
        Add("B03 an unreadable token is filled only when the photo check and the blind read give the same word", "tablet",
            Settled(unreadable) ? unreadable.ResolvedText ?? "none" : "owner");
        var struck = new WordIssue { Kind = "crossed_out", Text = "was Mr Martinez", CheckStatus = "unclear", BlindText = "was Mr Martinez", BlindLegible = true, BlindStruck = true };
        Add("T06 crossed-out words the blind read sees struck through are removed from the assessed text", "removed",
            Settled(struck) && struck.Remove ? "removed" : "kept");
        Add("T07 a line is taken out as printed only when the check and the blind read both say printed", "owner",
            Settled(new WordIssue { Kind = "line_origin", Text = "Please record your answer on this page.", CheckStatus = "printed", BlindText = "Please record your answer on this page.", BlindLegible = true, BlindOrigin = "handwritten" }) ? "removed" : "owner");
        var globalDate = new WordIssue { Kind = "date", Text = "13/06/2020", CheckStatus = "unclear", BlindText = "18/06/2020", BlindLegible = true };
        Add("T23 another candidate's verified date never settles a date, even when the blind read matches it", "owner",
            WritingPaperWordRules.Decide(globalDate, null, "18/06/2020") ? "settled" : "owner");
        var globalWord = new WordIssue { Kind = "word", Text = "hypertention", CheckStatus = "unclear", BlindText = "hypertension", BlindLegible = true };
        Add("T23 a verified ordinary word settles another candidate's word only with this photograph's blind read agreeing", "hypertension",
            WritingPaperWordRules.Decide(globalWord, null, "hypertension") ? globalWord.ResolvedText ?? "none" : "owner");

        // T20 / T21 / T25: a decision is applied to its own span only; the owner's exact spelling is kept; two words in one letter.
        const string letter = "He takes 5 mg in the morning and 5 mg at night. Tophes were seen.";
        var second = new WordReviewItem { Status = "entered", Text = "5 mg", ResolvedText = "50 mg", Before = "the morning and", After = "at night.", Occurrence = 1 };
        var spelled = new WordReviewItem { Status = "entered", Text = "Tophes", ResolvedText = "Tophes", Before = "at night.", After = "were seen." };
        var applied = WritingPaperWordRules.Apply(letter, [second, spelled], []);
        Add("T20 only the decided span changes; unchanged words stay fixed", "He takes 5 mg in the morning and 50 mg at night. Tophes were seen.", applied);
        var respelled = WritingPaperWordRules.Apply(letter, [new WordReviewItem { Status = "entered", Text = "Tophes", ResolvedText = "Tophus", Before = "at night.", After = "were seen." }], []);
        Add("T21 the owner's exact entry is written as entered (a spelling difference stays visible to the grader)", "He takes 5 mg in the morning and 5 mg at night. Tophus were seen.", respelled);
        var missed = new List<string>();
        WritingPaperWordRules.Apply(letter, [new WordReviewItem { Status = "entered", Text = "Insulin", ResolvedText = "Lantus" }], missed);
        Add("T27 a word that is no longer in the transcript is reported, never forced in", "1 not applied", $"{missed.Count} not applied");

        // T22: the same photograph and crop gives the same memory key, even when the second read's box moves a little.
        Add("T22 the memory key ignores the order of the readings", WritingPaperWordRules.AltKey("date", ["13/06/2020", "18/06/2020"]),
            WritingPaperWordRules.AltKey("date", ["18/06/2020", "13/06/2020"]));
        Add("T22 the same crop with a slightly different box still matches", WritingPaperWordRules.BoxKey([100, 200, 150, 900]),
            WritingPaperWordRules.BoxKey([105, 205, 152, 905]));
        Add("T23 a different place on the page is a different crop", "different",
            WritingPaperWordRules.BoxKey([100, 200, 150, 900]) == WritingPaperWordRules.BoxKey([400, 200, 450, 900]) ? "same" : "different");
        Add("T24 13/06 and 18/06 are never the same reading", "different",
            WritingPaperWordRules.Same("13/06/2020", "18/06/2020") ? "same" : "different");

        // Addendum 13 Nov 2026: the five word decisions. Confirm keeps the word; only the struck span leaves; an illegible guess becomes "[?]".
        var keptAsRead = WritingPaperWordRules.Apply(letter, [new WordReviewItem { Status = "confirmed", Text = "Tophes", ResolvedText = "Tophes", Before = "at night.", After = "were seen." }], []);
        Add("A01 confirm keeps the word exactly as read (a misspelling is the candidate's, not ours)", letter, keptAsRead);
        var struckOut = WritingPaperWordRules.Apply("Mr Martinez attended on Monday and Tuesday today.",
            [new WordReviewItem { Status = "struck", Text = "Tuesday", Before = "on Monday and", After = "today." }], []);
        Add("A02 only the crossed-out span leaves the text; its neighbours and the patient's name stay", "Mr Martinez attended on Monday and today.", struckOut);
        var guessed = WritingPaperWordRules.Apply("Take 5 mg of Lorazepam at night.",
            [new WordReviewItem { Status = "illegible", Text = "Lorazepam", Before = "5 mg of", After = "at night." }], []);
        Add("A03 an illegible word is never kept as a guess", "Take 5 mg of [?] at night.", guessed);
        var markerKept = WritingPaperWordRules.Apply("Take 5 mg of [?] at night.",
            [new WordReviewItem { Status = "illegible", Text = "[?]", Before = "5 mg of", After = "at night." }], []);
        Add("A04 an illegible marker already says so and is left alone", "Take 5 mg of [?] at night.", markerKept);
        var estimate = WritingPaperWordRules.WordBoxIn([100, 100, 150, 900], "Patient was Mr Martinez today", "Mr Martinez");
        Add("A05 the word is estimated inside its line, narrower than the line", "100,399,150,766", estimate is null ? "none" : string.Join(",", estimate));
        Add("A06 a word that appears twice on a line is not given a guessed position", "none",
            WritingPaperWordRules.WordBoxIn([100, 100, 150, 900], "was seen and was well", "was") is null ? "none" : "placed");
        return cases;
    }
}
