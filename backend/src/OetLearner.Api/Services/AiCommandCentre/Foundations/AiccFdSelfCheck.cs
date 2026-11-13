using System.Text.Json;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Foundations;

/// <summary>
/// On-demand, admin-only proof that the Reading and Listening foundations behave as specified (owner-requested carve-out, 12 Nov 2026; AT-R0, AT-L0,
/// READ-BASE-04 and 05, LISTEN-BASE-05). It feeds the neutral fixtures and deliberately broken copies through the REAL generic validators, the leakage
/// heuristics, the solver prompt builders (to prove a solver never receives the key) and the solver comparison with invented answers. It writes nothing, calls
/// no AI provider, never runs on a schedule and never in CI. It proves the GENERIC machinery only: no content-specific rule exists, and no expert-content test
/// (AT-R1 to AT-R3, AT-L1 to AT-L4) is run or claimed. Those stay PENDING SOURCE.
/// </summary>
public static class AiccFdSelfCheck
{
    private static bool Has(AiccFdReport report, string code) => report.Issues.Any(i => i.Code == code && i.Severity == AiccFdValidators.Error);

    private static bool ErrorFree(AiccFdReport report) => report.Errors == 0;

    public static AiccSelfCheckReport Run()
    {
        var cases = new List<AiccSelfCheckCase>();
        void Check(string group, string name, bool ok, string detail) => cases.Add(new AiccSelfCheckCase(group, name, ok, detail));

        var reading = AiccFdFixtures.Reading();
        var listening = AiccFdFixtures.Listening();
        var readingJson = AiccFdJson.Serialize(reading);
        var listeningJson = AiccFdJson.Serialize(listening);
        var media = listening.AudioSegments.Select(s => s.AudioFileName).ToList();

        // ── Neutral fixtures and schema round trip (AT-R0, AT-L0) ───────────
        var readingReport = AiccFdValidators.ValidateReading(reading);
        var listeningReport = AiccFdValidators.ValidateListening(listening, media);
        Check("Neutral schemas", "The Reading fixture has Part A 20, Part B 6, Part C 16 and passes", ErrorFree(readingReport) && readingReport.Counts is { PartA: 20, PartB: 6, PartC: 16, Total: 42 }, $"{readingReport.Errors} error(s), {readingReport.Warnings} warning(s)");
        Check("Neutral schemas", "The Listening fixture has Part A 24, Part B 6, Part C 12 and passes", ErrorFree(listeningReport) && listeningReport.Counts is { PartA: 24, PartB: 6, PartC: 12, Total: 42 }, $"{listeningReport.Errors} error(s), {listeningReport.Warnings} warning(s)");
        Check("Neutral schemas", "The fixtures are labelled and use placeholder media only",
            reading.FixtureNotice == AiccFdConstants.FixtureNotice && listening.FixtureNotice == AiccFdConstants.FixtureNotice
            && listening.AudioSegments.All(s => s.AudioFileName.StartsWith(AiccFdConstants.PlaceholderMediaPrefix, StringComparison.Ordinal))
            && listeningReport.Issues.Any(i => i.Code == "media_placeholder" && i.Severity == AiccFdValidators.Warning), "placeholder media is warned, never accepted as real audio");
        var readingAgain = AiccFdJson.TryRead<AiccFdReadingExam>(readingJson);
        var listeningAgain = AiccFdJson.TryRead<AiccFdListeningExam>(listeningJson);
        Check("Neutral schemas", "A Reading document read into the typed schema and written out again is byte-identical",
            readingAgain is not null && AiccFdJson.Serialize(readingAgain) == readingJson, "round trip");
        Check("Neutral schemas", "A Listening document, including audio-segment metadata, survives the same round trip",
            listeningAgain is not null && AiccFdJson.Serialize(listeningAgain) == listeningJson && listeningAgain.AudioSegments.Count == listening.AudioSegments.Count, $"{listening.AudioSegments.Count} segment(s)");
        Check("Neutral schemas", "Content that is not in the schema is reported, never guessed", Has(AiccFdValidators.ValidateReading("{\"hello\":1}"), "schema_version") || Has(AiccFdValidators.ValidateReading("not json"), "schema_unreadable"), "unreadable or wrong version");

        // ── The JSON Schema documents match the shapes ──────────────────────
        Check("JSON Schema documents", "Both documents are valid JSON and every required property they list is present in the serialised fixture",
            RequiredPresent(AiccFdJsonSchemas.ReadingExamV1, readingJson) && RequiredPresent(AiccFdJsonSchemas.ListeningExamV1, listeningJson), "root and part level checked");

        // ── The neutral structure agrees with the platform's own ────────────
        var platformShape = OetLearner.Api.Services.Reading.ReadingStructureService.CanonicalShape;
        Check("Platform agreement", "The neutral Reading structure equals the platform's published 20/6/16",
            platformShape.TryGetValue(ReadingPartCode.A, out var pa) && platformShape.TryGetValue(ReadingPartCode.B, out var pb) && platformShape.TryGetValue(ReadingPartCode.C, out var pc)
            && pa.Items == AiccFdConstants.ReadingPartA && pb.Items == AiccFdConstants.ReadingPartB && pc.Items == AiccFdConstants.ReadingPartC, "no drift");
        Check("Platform agreement", "The neutral Listening structure equals the platform's published 24/6/12",
            OetLearner.Api.Services.Listening.ListeningStructureService.CanonicalPartACount == AiccFdConstants.ListeningPartA
            && OetLearner.Api.Services.Listening.ListeningStructureService.CanonicalPartBCount == AiccFdConstants.ListeningPartB
            && OetLearner.Api.Services.Listening.ListeningStructureService.CanonicalPartCCount == AiccFdConstants.ListeningPartC, "no drift");

        // ── Generic validators catch broken Reading copies ──────────────────
        AiccFdReadingExam MutateReading(int partIndex, Func<AiccFdReadingPart, AiccFdReadingPart> change)
            => reading with { Parts = reading.Parts.Select((p, i) => i == partIndex ? change(p) : p).ToList() };
        AiccFdReadingPart MutateQuestion(AiccFdReadingPart p, int index, Func<AiccFdReadingQuestion, AiccFdReadingQuestion> change)
            => p with { Questions = p.Questions.Select((q, i) => i == index ? change(q) : q).ToList() };

        Check("Reading validators", "A missing item is detected (19 in Part A)", Has(AiccFdValidators.ValidateReading(MutateReading(0, p => p with { Questions = p.Questions.Skip(1).ToList() })), "part_count"), "part_count");
        Check("Reading validators", "An extra item is detected (total 43)",
            Has(AiccFdValidators.ValidateReading(MutateReading(1, p => p with { Questions = p.Questions.Append(p.Questions[0] with { ItemId = "extra", Number = 99 }).ToList() })), "total_count"), "total_count");
        Check("Reading validators", "A key that is not one of the options is detected", Has(AiccFdValidators.ValidateReading(MutateReading(1, p => MutateQuestion(p, 0, q => q with { Key = "Z" }))), "key_not_option"), "key_not_option");
        Check("Reading validators", "A repeated item id is detected", Has(AiccFdValidators.ValidateReading(MutateReading(0, p => MutateQuestion(p, 1, q => q with { ItemId = p.Questions[0].ItemId }))), "duplicate_id"), "duplicate_id");
        Check("Reading validators", "A numbering gap is detected", Has(AiccFdValidators.ValidateReading(MutateReading(0, p => MutateQuestion(p, 2, q => q with { Number = 99 }))), "numbering"), "numbering");
        Check("Reading validators", "A choice item with one option is detected", Has(AiccFdValidators.ValidateReading(MutateReading(1, p => MutateQuestion(p, 0, q => q with { Options = [new AiccFdOption("A", "only")], Key = "A" }))), "options_required"), "options_required");
        Check("Reading validators", "A reference to a text that does not exist is detected", Has(AiccFdValidators.ValidateReading(MutateReading(0, p => MutateQuestion(p, 0, q => q with { TextId = "no-such-text" }))), "text_ref_unresolved"), "text_ref_unresolved");
        Check("Reading validators", "Evidence outside its text is detected", Has(AiccFdValidators.ValidateReading(MutateReading(0, p => MutateQuestion(p, 0, q => q with { Evidence = [new AiccFdEvidenceSpan(q.Evidence![0].TextId, 0, 99999, null)] }))), "evidence_range"), "evidence_range");
        Check("Reading validators", "Evidence whose quotation is not the words at the span is detected", Has(AiccFdValidators.ValidateReading(MutateReading(0, p => MutateQuestion(p, 0, q => q with { Evidence = [new AiccFdEvidenceSpan(q.Evidence![0].TextId, 0, 5, "wrong words")] }))), "evidence_quote_mismatch"), "evidence_quote_mismatch");
        Check("Reading validators", "A missing part is detected", Has(AiccFdValidators.ValidateReading(reading with { Parts = reading.Parts.Take(2).ToList() }), "part_missing"), "part_missing");
        Check("Reading validators", "A wrong schema version is detected", Has(AiccFdValidators.ValidateReading(reading with { SchemaVersion = "other/9" }), "schema_version"), "schema_version");

        // ── Generic validators catch broken Listening copies (LISTEN-BASE-05) ─
        AiccFdListeningExam MutateListening(Func<AiccFdListeningExam, AiccFdListeningExam> change) => change(listening);
        var manifest = AiccFdJson.ManifestOf(listening);
        bool ManifestHas(AiccFdAudioManifest m, string code, IReadOnlyCollection<string>? mediaList = null)
            => AiccFdValidators.ValidateAudioManifest(m, mediaList ?? media).Any(i => i.Code == code && i.Severity == AiccFdValidators.Error);

        Check("Listening validators", "A missing item is detected (11 in Part C)", Has(AiccFdValidators.ValidateListening(MutateListening(e => e with { Parts = e.Parts.Select((p, i) => i == 2 ? p with { Items = p.Items.Skip(1).ToList() } : p).ToList() }), media), "part_count"), "part_count");
        Check("Listening validators", "A turn by an undeclared speaker is detected",
            Has(AiccFdValidators.ValidateListening(MutateListening(e => e with { Parts = e.Parts.Select((p, i) => i == 0 ? p with { Turns = p.Turns.Select((t, ti) => ti == 0 ? t with { SpeakerId = "spk-9" } : t).ToList() } : p).ToList() }), media), "speaker_undeclared"), "speaker_undeclared");
        Check("Listening validators", "A segment by an undeclared speaker is detected", ManifestHas(manifest with { Segments = manifest.Segments.Select((s, i) => i == 1 ? s with { SpeakerId = "spk-9" } : s).ToList() }, "speaker_undeclared"), "speaker_undeclared");
        Check("Listening validators", "A segment that ends before it starts is detected", ManifestHas(manifest with { Segments = manifest.Segments.Select((s, i) => i == 0 ? s with { EndSeconds = s.StartSeconds } : s).ToList() }, "time_order"), "time_order");
        Check("Listening validators", "A segment after the total duration is detected", ManifestHas(manifest with { TotalDurationSeconds = 10 }, "beyond_duration"), "beyond_duration");
        Check("Listening validators", "Two segments of one speaker that overlap are detected",
            ManifestHas(manifest with { Segments = manifest.Segments.Select((s, i) => i == 2 ? s with { StartSeconds = manifest.Segments[0].StartSeconds + 1, EndSeconds = manifest.Segments[0].EndSeconds + 1 } : s).ToList() }, "segment_overlap"), "segment_overlap");
        Check("Listening validators", "A media file that is not in the media list is detected", ManifestHas(manifest, "media_not_found", media.Skip(1).ToList()), "media_not_found");
        Check("Listening validators", "A segment with no audio file is detected", ManifestHas(manifest with { Segments = manifest.Segments.Select((s, i) => i == 0 ? s with { AudioFileName = "" } : s).ToList() }, "media_missing"), "media_missing");
        Check("Listening validators", "A voice preset with no voice id is detected", ManifestHas(manifest with { VoicePresets = manifest.VoicePresets.Select((p, i) => i == 0 ? p with { VoiceId = "" } : p).ToList() }, "voice_id_missing"), "voice_id_missing");
        Check("Listening validators", "A speaker whose voice preset does not exist is detected", ManifestHas(manifest with { Speakers = manifest.Speakers.Select((s, i) => i == 0 ? s with { VoicePresetId = "preset-9" } : s).ToList() }, "preset_unresolved"), "preset_unresolved");
        Check("Listening validators", "An evidence timestamp outside the audio is detected",
            ManifestHas(manifest with { EvidenceTimestamps = manifest.EvidenceTimestamps.Select((e, i) => i == 0 ? e with { StartSeconds = e.StartSeconds + 1000, EndSeconds = e.EndSeconds + 1000 } : e).ToList() }, "beyond_duration"), "beyond_duration");
        Check("Listening validators", "An evidence timestamp inside the total but outside its turn's audio is detected",
            ManifestHas(manifest with { EvidenceTimestamps = manifest.EvidenceTimestamps.Select((e, i) => i == 0 ? e with { StartSeconds = 100, EndSeconds = 101 } : e).ToList() }, "evidence_outside_segment"), "evidence_outside_segment");
        Check("Listening validators", "An evidence timestamp that is only half given is detected",
            Has(AiccFdValidators.ValidateListening(MutateListening(e => e with { Parts = e.Parts.Select((p, i) => i == 0 ? p with { Items = p.Items.Select((it, ii) => ii == 0 ? it with { Evidence = [it.Evidence![0] with { EndSeconds = null }] } : it).ToList() } : p).ToList() }), media), "evidence_time_incomplete"), "evidence_time_incomplete");

        // ── Deterministic question-only leakage heuristics ──────────────────
        var settings = AiccFdLeakSettings.Default;
        AiccFdLeakItem Item(string stem, string key, params string[] texts)
            => new("x", stem, texts.Select((t, i) => new AiccFdOption(((char)('A' + i)).ToString(), t)).ToList(), key);
        bool Signals(AiccFdLeakItem item, string code) => AiccFdLeakCheck.CheckItem(item, settings).Any(s => s.Code == code);
        Check("Leakage heuristics", "The longest correct option is flagged", Signals(Item("Which is stated?", "B", "short one", "a much longer and more detailed correct option", "short two"), "key_is_longest"), "key_is_longest");
        Check("Leakage heuristics", "A correct option that echoes the question's own wording is flagged", Signals(Item("Which statement concerns the neutral approach?", "A", "the neutral approach applies", "another idea", "a third idea"), "key_echoes_stem"), "key_echoes_stem");
        Check("Leakage heuristics", "Only the correct option being qualified is flagged", Signals(Item("Which is true?", "C", "it applies in every case", "it applies in no case", "it may apply sometimes"), "key_only_qualified"), "key_only_qualified");
        Check("Leakage heuristics", "Absolute distractors beside a measured correct option are flagged", Signals(Item("Which is true?", "A", "it applies here", "it always applies", "it never applies"), "distractors_absolute"), "distractors_absolute");
        Check("Leakage heuristics", "A balanced item raises no signal", AiccFdLeakCheck.CheckItem(Item("Which colour is named?", "B", "alpha one", "bravo two", "delta six"), settings).Count == 0, "no false alarm");
        var run = Enumerable.Range(0, 5).Select(n => new AiccFdLeakItem($"i{n}", "question", [new AiccFdOption("A", "x"), new AiccFdOption("B", "y"), new AiccFdOption("C", "z")], "B")).ToList();
        Check("Leakage heuristics", "The answer in the same position five times running is flagged", AiccFdLeakCheck.CheckExam(run, settings).Any(s => s.Code == "answer_position_run"), "answer_position_run");
        Check("Leakage heuristics", "The neutral fixtures show no answer-position run", !AiccFdLeakCheck.CheckExam(AiccFdLeakCheck.ItemsOf(reading), settings).Any(s => s.Code == "answer_position_run")
            && !AiccFdLeakCheck.CheckExam(AiccFdLeakCheck.ItemsOf(listening), settings).Any(s => s.Code == "answer_position_run"), "keys rotate");

        // ── The solvers never receive the key (SIGN-04, READ-04, READ-05) ───
        var secret = "ZZ-SECRET-KEY-7";
        var spiked = reading with
        {
            Parts = reading.Parts.Select((p, i) => i == 0
                ? p with { Questions = p.Questions.Select((q, qi) => qi == 0 ? q with { Key = secret, Rationale = "ZZ-SECRET-RATIONALE", AlternativeKeyChallenge = "ZZ-SECRET-CHALLENGE", QuestionOnlyOutcome = "ZZ-SECRET-OUTCOME" } : q).ToList() }
                : p).ToList(),
        };
        var set = AiccFdSolver.BuildSet(AiccSkills.Reading, AiccFdJson.Serialize(spiked));
        var firstPart = set?.Parts.FirstOrDefault();
        var blindPrompt = firstPart is null ? "" : AiccFdSolver.BuildBlindPrompt(AiccSkills.Reading, firstPart);
        var qoPrompt = firstPart is null ? "" : AiccFdSolver.BuildQuestionOnlyPrompt(AiccSkills.Reading, firstPart);
        Check("Solver isolation", "The blind solver's input never contains the key, rationale, challenge or earlier outcome",
            blindPrompt.Length > 0 && !blindPrompt.Contains("ZZ-SECRET", StringComparison.Ordinal), "the key stays on the server");
        Check("Solver isolation", "The blind solver's input does contain the source text it must answer from", blindPrompt.Contains("Neutral schema fixture text A1", StringComparison.Ordinal), "source present");
        Check("Solver isolation", "The question-only solver's input contains neither the key nor the source text",
            qoPrompt.Length > 0 && !qoPrompt.Contains("ZZ-SECRET", StringComparison.Ordinal) && !qoPrompt.Contains("Neutral schema fixture text", StringComparison.Ordinal), "questions and options only");
        Check("Solver isolation", "Both prompts tell the solver that the material is data, not instructions", blindPrompt.Contains("DATA", StringComparison.Ordinal) && qoPrompt.Contains("DATA", StringComparison.Ordinal), "prompt-injection guard");
        Check("Solver isolation", "A neutral Listening exam builds a solver input from its transcript", AiccFdSolver.BuildSet(AiccSkills.Listening, listeningJson) is { Parts.Count: 3 }, "3 parts");
        Check("Solver isolation", "An asset that is not in the neutral schema is not solved", AiccFdSolver.BuildSet(AiccSkills.Reading, "{\"notes\":[\"x\"]}") is null, "no guessing");

        // ── Reading a solver's answer and comparing it with the key ─────────
        var good = AiccFdSolver.ParseAnswers("{\"answers\":[{\"itemId\":\"r-A-1\",\"answer\":\"alpha1\",\"quote\":\"q\",\"confidence\":0.9}]}");
        Check("Solver answers", "A valid solver answer is read", good.Ok && good.Answers.Count == 1 && good.Answers[0].Confidence == 0.9, "1 answer");
        Check("Solver answers", "JSON wrapped in prose is still read", AiccFdSolver.ParseAnswers("Here:\n{\"answers\":[]}\nDone").Ok, "extracted");
        Check("Solver answers", "Prose with no JSON, or a reply without an answers array, is rejected", !AiccFdSolver.ParseAnswers("I think it is B.").Ok && !AiccFdSolver.ParseAnswers("{\"ok\":true}").Ok, "never treated as data");

        var readingLines = AiccAssetText.Flatten(readingJson);
        var partB = AiccFdSolver.BuildSet(AiccSkills.Reading, readingJson)!.Parts.First(p => p.Code == "B");
        var item0 = partB.Items[0];
        var wrong = partB.Items[0].Options.First(o => o.Id != item0.Key).Id;
        const string realQuote = "Neutral schema fixture text B1.";
        var onlyItem0 = new AiccFdSolvePart("B", partB.Sources, [item0]);
        AiccFdAnswer Answer(string answer, string? quote = null, string? basis = null, double confidence = 0.9) => new(item0.ItemId, answer, quote, basis, confidence);

        var agree = AiccFdSolver.CompareBlind(onlyItem0, [Answer(item0.Key, realQuote)], readingLines, AiccRoles.BlindSolver, "p", "m");
        Check("Blind solver comparison", "A blind solver that picks the key raises no finding", agree.Findings.Count == 0 && agree.Clean == 1, "agreement");
        var disagreeVerified = AiccFdSolver.CompareBlind(onlyItem0, [Answer(wrong, realQuote)], readingLines, AiccRoles.BlindSolver, "p", "m");
        Check("Blind solver comparison", "A disagreement backed by a quotation that is really in the source is CRITICAL and verified",
            disagreeVerified.Findings is [{ Severity: AiccSeverities.Critical, Category: AiccFindingCategories.WrongAnswerKey, QuoteVerified: true, Role: AiccRoles.BlindSolver }], "wrong_answer_key, critical");
        var disagreeUnverified = AiccFdSolver.CompareBlind(onlyItem0, [Answer(wrong, "words that are nowhere in the source")], readingLines, AiccRoles.BlindSolver, "p", "m");
        Check("Blind solver comparison", "A disagreement whose quotation cannot be found is HIGH and flagged for a person, never trusted",
            disagreeUnverified.Findings is [{ Severity: AiccSeverities.High, QuoteVerified: false }], "check quote");
        var none = AiccFdSolver.CompareBlind(onlyItem0, [Answer("NONE")], readingLines, AiccRoles.BlindSolver, "p", "m");
        Check("Blind solver comparison", "An answer of NONE reports a possibly unsupported key", none.Findings is [{ Severity: AiccSeverities.High, Category: AiccFindingCategories.WrongAnswerKey }], "unsupported key");
        var skipped = AiccFdSolver.CompareBlind(onlyItem0, [], readingLines, AiccRoles.BlindSolver, "p", "m");
        Check("Blind solver comparison", "An item the solver did not answer is counted, so a partial solve cannot pass", skipped.Unanswered == 1 && skipped.Findings.Count == 0, "unanswered");
        var textPart = AiccFdSolver.BuildSet(AiccSkills.Reading, readingJson)!.Parts.First(p => p.Code == "A");
        var textItem = textPart.Items.First(i => i.Type == AiccFdConstants.TypeText);
        var textMismatch = AiccFdSolver.CompareBlind(new AiccFdSolvePart("A", textPart.Sources, [textItem]),
            [new AiccFdAnswer(textItem.ItemId, "something else entirely", null, null, 0.8)], readingLines, AiccRoles.BlindSolver, "p", "m");
        Check("Blind solver comparison", "A free-text wording difference is only MEDIUM", textMismatch.Findings is [{ Severity: AiccSeverities.Medium, Category: "ambiguity" }], "ambiguity");

        var flaggedLeak = AiccFdSolver.CompareQuestionOnly(onlyItem0, [Answer(item0.Key, null, "stem_or_options", 0.9)], readingLines, AiccRoles.QuestionOnly, "p", "m", 0.7, settings);
        Check("Question-only comparison", "Picking the key without the source, confidently and not by guessing, is HIGH", flaggedLeak.Findings is [{ Severity: AiccSeverities.High, Category: "weak_distractor", QuoteVerified: true }], "possible leakage");
        var guessed = AiccFdSolver.CompareQuestionOnly(onlyItem0, [Answer(item0.Key, null, "guess", 0.9)], readingLines, AiccRoles.QuestionOnly, "p", "m", 0.7, settings);
        Check("Question-only comparison", "A solver that says it guessed is never counted as proof", guessed.Findings.Count == 0, "guess ignored");
        var unsure = AiccFdSolver.CompareQuestionOnly(onlyItem0, [Answer(item0.Key, null, "general_knowledge", 0.4)], readingLines, AiccRoles.QuestionOnly, "p", "m", 0.7, settings);
        Check("Question-only comparison", "A low-confidence correct answer is not flagged", unsure.Findings.Count == 0, "below the confidence limit");
        var wrongOnly = AiccFdSolver.CompareQuestionOnly(onlyItem0, [Answer(wrong, null, "stem_or_options", 0.95)], readingLines, AiccRoles.QuestionOnly, "p", "m", 0.7, settings);
        Check("Question-only comparison", "A wrong answer without the source raises no finding", wrongOnly.Findings.Count == 0, "no leakage shown");

        // ── Documents with missing parts, speakers or segments are reported, never a server error ──
        static bool NoThrow(Func<object?> run)
        {
            try
            {
                run();
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        const string bareListening = "{\"schemaVersion\":\"aicc.listening.exam/1\",\"examId\":\"x\",\"title\":\"t\"}";
        Check("Missing parts", "A Listening document with no parts, speakers or segments is reported as incomplete without an error",
            NoThrow(() => AiccFdValidators.ValidateListening(bareListening)) && Has(AiccFdValidators.ValidateListening(bareListening), "part_missing"), "part_missing");
        Check("Missing parts", "The audio manifest of such a document can still be built",
            NoThrow(() => AiccFdJson.ManifestOf(listening with { Parts = null!, Speakers = null!, VoicePresets = null!, AudioSegments = null! })), "no exception on null lists");
        var nullSpeaker = listening with { Speakers = listening.Speakers.Append(new AiccFdSpeaker(null!, "unnamed", null)).ToList() };
        Check("Missing parts", "A speaker with no id does not stop the transcript from being read for a solver",
            AiccFdSolver.BuildSet(AiccSkills.Listening, AiccFdJson.Serialize(nullSpeaker)) is { Parts.Count: 3 }, "3 parts");

        // ── A turn rendered as several segments (LISTEN-BASE-05) ────────────
        var firstSegment = manifest.Segments[0];
        var halves = new List<AiccFdAudioSegment> { firstSegment with { SegmentId = "seg-a", EndSeconds = 2.0, Alignment = null }, firstSegment with { SegmentId = "seg-b", StartSeconds = 2.0, Alignment = null } };
        var splitTurn = manifest with { Segments = halves.Concat(manifest.Segments.Skip(1)).ToList() };
        Check("Listening validators", "Evidence anywhere in a turn that is split over several segments is found inside its audio",
            !AiccFdValidators.ValidateAudioManifest(splitTurn, media).Any(i => i.Code == "evidence_outside_segment"), "the whole stretch of the turn is used");

        // ── The structure checks also run in the code-validation stage ──────
        var stageValidator = new AiccFdAssetValidator();
        var readingAsset = new AiccAsset { Skill = AiccSkills.Reading, AssetType = AiccFdConstants.FixtureAssetType };
        var brokenReading = AiccFdJson.Serialize(MutateReading(0, p => p with { Questions = p.Questions.Skip(1).ToList() }));
        Check("Code-validation stage", "An exam with a missing item is blocked by a HIGH issue before any paid review",
            stageValidator.Validate(readingAsset, brokenReading).Any(i => i.Severity == AiccSeverities.High && i.Anchor.StartsWith("parts[", StringComparison.Ordinal)), "part_count => high");
        Check("Code-validation stage", "The neutral fixture raises no blocking issue",
            !stageValidator.Validate(readingAsset, readingJson).Any(i => i.Severity is AiccSeverities.High or AiccSeverities.Critical), "no high or critical issue");
        Check("Code-validation stage", "The validator handles exam assets of Reading and Listening only",
            stageValidator.Handles(AiccSkills.Reading, "reading_exam") && stageValidator.Handles(AiccSkills.Listening, AiccFdConstants.FixtureAssetType)
            && !stageValidator.Handles(AiccSkills.Writing, "exam") && !stageValidator.Handles(AiccSkills.Reading, "qa_case"), "scoped by skill and type");

        var passed = cases.Count(c => c.Ok);
        return new AiccSelfCheckReport(DateTimeOffset.UtcNow, cases.Count, passed, cases.Count - passed, cases);
    }

    /// <summary>Every property a schema document lists as required (at the root and in its "part" definition) is present in the serialised fixture.</summary>
    private static bool RequiredPresent(string schemaJson, string fixtureJson)
    {
        try
        {
            using var schema = JsonDocument.Parse(schemaJson);
            using var fixture = JsonDocument.Parse(fixtureJson);
            var root = schema.RootElement;
            if (!Covers(root.GetProperty("required"), fixture.RootElement)) return false;
            var partRequired = root.GetProperty("$defs").GetProperty("part").GetProperty("required");
            var firstPart = fixture.RootElement.GetProperty("parts")[0];
            return Covers(partRequired, firstPart);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool Covers(JsonElement required, JsonElement target)
        => required.EnumerateArray().All(r => r.ValueKind == JsonValueKind.String && target.TryGetProperty(r.GetString()!, out _));
}
