using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.Placement.Engine;

// ─────────────────────────────────────────────────────────────────────────────
// Result reporting: the wording policy, the result assembler (port of
// result_assembly.rs) and the report enricher (sub-skill indicators, strengths,
// priorities, goal guidance and an action plan — closure brief 19 Oct 2026).
//
// Claims policy (docs/PLACEMENT-ROLLOUT-HANDOFF.md §5): results are an
// "indicative placement estimate" / "diagnostic profile". Never "validated",
// "certified", "CEFR-aligned", never an exam-score conversion, never High
// confidence before calibration.
// ─────────────────────────────────────────────────────────────────────────────

public static class PlacementWordingPolicy
{
    public static readonly string[] ForbiddenPhrases =
    {
        "cefr-aligned",
        "validated",
        "certified",
        "certificate",
        "your level is",
        "your cefr level",
        "official",
        "guarantee",
        "ielts band",
        "oet grade",
        "toefl score",
        "pte score",
        "predict",
        "high confidence",
        "reliability",
        "accuracy of",
    };

    /// <summary>The one mandatory disclaimer (spec 05 §3.6). The negative
    /// sentence is exempt from the forbidden-phrase scan.</summary>
    public const string Disclaimer = "This placement test does not predict official exam scores.";

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);

    private static readonly Regex[] PhraseRegexes = ForbiddenPhrases
        .Select(p => new Regex(
            @"\b" + Regex.Escape(p) + @"\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            RegexTimeout))
        .ToArray();

    private static readonly Regex LevelModifier = new(
        @"\b(Pre-A1|A1|A2|B1|B2|C1|C2)[+\-](?:[^\w]|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        RegexTimeout);

    /// <summary>Exam-score claims the phrase list cannot see: an exam name straight followed by a number
    /// or a score word ("IELTS 6.5", "TOEFL 80", "PTE 58", "OET 350") and conversion wording
    /// ("equivalent to", "converts to"). Tight on purpose - the platform's own exam notes ("TOEFL iBT
    /// changed January 2026 ...") and every other static string match none of them.</summary>
    private static readonly Regex[] ClaimPatterns =
    {
        new(@"\b(?:ielts|toefl|pte|oet)\s*(?:ibt\s*|academic\s*)?(?:overall\s*)?(?:band\s*|score\s*|grade\s*|level\s*)?(?:of\s*)?\d",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout),
        new(@"\b(?:equivalent|equivalence|equates?)\s+(?:to|of|with)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout),
        new(@"\b(?:converts?|converted|conversion)\s+(?:to|into|from)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout),
    };

    /// <summary>The first policy violation in <paramref name="text"/>, or null.</summary>
    public static string? FindViolation(string text)
    {
        var clean = text.ToLowerInvariant();
        clean = clean.Replace("this placement test does not predict official exam scores.", string.Empty, StringComparison.Ordinal);
        clean = clean.Replace("this placement test does not predict official exam scores", string.Empty, StringComparison.Ordinal);
        // The original engine's wording of the same mandatory sentence (stored reports).
        clean = clean.Replace("gepa does not predict official exam scores.", string.Empty, StringComparison.Ordinal);
        clean = clean.Replace("gepa does not predict official exam scores", string.Empty, StringComparison.Ordinal);

        for (var i = 0; i < PhraseRegexes.Length; i++)
        {
            if (PhraseRegexes[i].IsMatch(clean))
            {
                return $"Found forbidden phrase: '{ForbiddenPhrases[i]}' in text";
            }
        }

        var level = LevelModifier.Match(text);
        if (level.Success)
        {
            return $"Found forbidden pattern (plus/minus level): '{level.Value}' in text";
        }

        for (var i = 0; i < ClaimPatterns.Length; i++)
        {
            var claim = ClaimPatterns[i].Match(clean);
            if (claim.Success)
            {
                return $"Found forbidden pattern (exam score claim): '{claim.Value}' in text";
            }
        }

        return null;
    }

    public static void ScanCandidateCopy(string text)
    {
        var violation = FindViolation(text);
        if (violation != null)
        {
            throw PlacementEngineException.Invalid("Wording policy violation: " + violation);
        }
    }

    public static void ScanConfidenceText(string text)
    {
        if (text.Contains('%', StringComparison.Ordinal))
        {
            throw PlacementEngineException.Invalid("Confidence reason policy violation: percentage symbol forbidden inside confidence text");
        }
        if (text.Contains("high", StringComparison.OrdinalIgnoreCase))
        {
            throw PlacementEngineException.Invalid("Confidence reason policy violation: Confidence 'High' is forbidden before calibration");
        }
        ScanCandidateCopy(text);
    }
}

public sealed class PlacementSkillInput
{
    /// <summary>"RD" | "LSN" | "SPK" | "WRT".</summary>
    public string Skill { get; init; } = string.Empty;
    /// <summary>"measured" | "insufficient_evidence" | "not_measured" | "processing".</summary>
    public string Status { get; init; } = "not_measured";
    public string? Band { get; init; }
    public string[]? Range { get; init; }
    public List<string> Notes { get; init; } = new();
    public List<string> Flags { get; init; } = new();
}

public sealed class PlacementAssemblyInput
{
    public string SessionId { get; init; } = string.Empty;
    /// <summary>"foundation_receptive" | "full".</summary>
    public string ProfileType { get; init; } = "full";
    public List<PlacementSkillInput> Skills { get; init; } = new();
    public PlacementLanguageSystemsDiagnostic LsDiagnostic { get; init; } = new();
    public PlacementListenToWriteDiagnostic? ListenToWrite { get; init; }
    public string? TargetGoal { get; init; }
    public List<string> SessionFlags { get; init; } = new();
    /// <summary>Units excluded from scoring for a media failure across the objective parts (each was
    /// replaced). Two or more lower the confidence; one alone does not.</summary>
    public int TechnicalReplacements { get; init; }
}

public static class PlacementResultAssembler
{
    /// <summary>Language Systems constructs that test vocabulary (D-032). Every
    /// other construct in the bank tests grammar. The seed's item domain is the
    /// topical context, not grammar-vs-vocabulary, so the split is by construct.</summary>
    public static readonly HashSet<string> VocabularyConstructs = new(StringComparer.Ordinal)
    {
        "word recognition",
        "basic phrase",
        "common adjective",
        "phrasal verb meaning",
        "collocation",
        "lexical precision",
        "hedging",
        "discourse verb",
        "nominalisation/collocation",
        "pragmatic precision",
        "semantic relation",
        "idiomatic precision",
        "compatibility/interpretation",
        "tone",
        // Added with the Language Systems blueprint pack (ls-blueprint-1): word-level and register choices.
        "common verb",
        "word formation",
        "register choice",
        "register and tact",
        "near-synonym choice",
        "reporting verb for a contested claim",
    };

    /// <summary>Grammar/vocabulary breakdown from (construct, correct) per
    /// answered Language Systems item. Diagnostic only: never a band, never an
    /// input to a skill band, headline or confidence.</summary>
    public static PlacementLanguageSystemsBreakdown LanguageSystemsBreakdown(IEnumerable<(string Construct, bool Correct)> answered)
    {
        var areas = new[]
        {
            new SortedDictionary<string, (int C, int N)>(StringComparer.Ordinal),
            new SortedDictionary<string, (int C, int N)>(StringComparer.Ordinal),
        };
        foreach (var (construct, correct) in answered)
        {
            var area = VocabularyConstructs.Contains(construct) ? 1 : 0;
            areas[area].TryGetValue(construct, out var cell);
            cell.C += correct ? 1 : 0;
            cell.N += 1;
            areas[area][construct] = cell;
        }
        return new PlacementLanguageSystemsBreakdown
        {
            Grammar = AreaSummary(areas[0]),
            Vocabulary = AreaSummary(areas[1]),
        };
    }

    private static PlacementLanguageSystemsArea AreaSummary(SortedDictionary<string, (int C, int N)> constructs)
    {
        var rows = constructs.Select(kv => (Name: kv.Key, C: kv.Value.C, N: kv.Value.N)).ToList();

        var strengths = rows.Where(r => 2 * r.C > r.N).ToList();
        // Higher correct-rate first (cross-multiplied, no floats), then more evidence, then name.
        strengths.Sort((a, b) =>
        {
            var cmp = (b.C * a.N).CompareTo(a.C * b.N);
            if (cmp != 0) return cmp;
            cmp = b.N.CompareTo(a.N);
            return cmp != 0 ? cmp : string.CompareOrdinal(a.Name, b.Name);
        });

        var weaknesses = rows.Where(r => 2 * r.C < r.N).ToList();
        // Lower correct-rate first, then more evidence, then name.
        weaknesses.Sort((a, b) =>
        {
            var cmp = (a.C * b.N).CompareTo(b.C * a.N);
            if (cmp != 0) return cmp;
            cmp = b.N.CompareTo(a.N);
            return cmp != 0 ? cmp : string.CompareOrdinal(a.Name, b.Name);
        });

        return new PlacementLanguageSystemsArea
        {
            Correct = rows.Sum(r => r.C),
            Total = rows.Sum(r => r.N),
            Strengths = strengths.Take(3).Select(r => r.Name).ToList(),
            Weaknesses = weaknesses.Take(3).Select(r => r.Name).ToList(),
        };
    }

    // ── "You can" / "Focus next" text per skill and band ────────────────────

    private static readonly Dictionary<(string Skill, string Band), (string CanDo, string Growth)> CanDoTable = BuildCanDoTable();

    private static Dictionary<(string, string), (string, string)> BuildCanDoTable()
    {
        var t = new Dictionary<(string, string), (string, string)>();
        void Add(string skill, string band, string canDo, string growth) => t[(skill, band)] = (canDo, growth);

        Add("RD", "Pre-A1", "Can recognise basic familiar words, single numbers, and simple common signs in everyday contexts.", "Expand recognition of common sight vocabulary and high-frequency signs.");
        Add("RD", "A1", "Can understand simple short notices, familiar names, and basic everyday phrases.", "Practice reading connected sentences and short everyday informational messages.");
        Add("RD", "A2", "Can identify specific predictable information in simple everyday material such as notices, menus, and short emails.", "Focus on following sequential instructions and identifying the main topic of multi-paragraph texts.");
        Add("RD", "B1", "Can understand the main points of clear standard texts on familiar everyday or study topics.", "Strengthen inference of implied meaning and distinguishing factual information from opinion.");
        Add("RD", "B2", "Can read with a large degree of independence, adapting style and speed to different texts and purposes.", "Work on synthesising nuanced arguments across contrasting texts and identifying implicit attitudes.");
        Add("RD", "C1", "Can understand in detail lengthy, complex texts, identifying subtle distinctions of style and implicit viewpoint.", "Fine-tune precision in grasping highly technical discourse and idiomatic philosophical nuance.");
        Add("RD", "C2", "Can understand virtually all forms of written language, including abstract, structurally or linguistically complex texts.", "Maintain broad exposure across diverse genres, historical registers, and specialised domains.");

        Add("LSN", "Pre-A1", "Can recognise very basic spoken words and isolated everyday instructions spoken clearly and slowly.", "Build phonological familiarity with numbers, dates, and common daily nouns.");
        Add("LSN", "A1", "Can follow speech that is very slow and carefully articulated, with long pauses to assimilate meaning.", "Practice recognizing key details in routine announcements and brief transactional dialogues.");
        Add("LSN", "A2", "Can understand phrases and high-frequency vocabulary related to areas of immediate personal relevance.", "Develop ability to catch key information when spoken at natural conversational pace.");
        Add("LSN", "B1", "Can understand the main points of clear standard speech on familiar matters regularly encountered in work or study.", "Strengthen listening for unstated speaker attitude and multi-speaker discussion shifts.");
        Add("LSN", "B2", "Can understand standard spoken language, live or broadcast, on both familiar and unfamiliar topics in academic and professional life.", "Work on tracking rapid exchanges with varied regional accents and dense background noise.");
        Add("LSN", "C1", "Can follow extended speech even when not clearly structured and when relationships are only implied.", "Refine interpretation of subtle humour, irony, and cultural subtext in rapid discourse.");
        Add("LSN", "C2", "Can follow specialised lectures and presentations with natural ease, even with non-standard accents.", "Maintain receptive breadth across complex academic and professional symposia.");

        Add("SPK", "Pre-A1", "Can produce simple isolated words and basic formulaic phrases with supportive context.", "Practice combining words into simple two- or three-word spoken communicative phrases.");
        Add("SPK", "A1", "Can interact in a simple way provided the other person is prepared to repeat or rephrase slowly.", "Build confidence describing basic personal details and everyday surroundings in short sentences.");
        Add("SPK", "A2", "Can give a simple description or presentation of people, living or work conditions in short lists.", "Focus on using basic connectors to link ideas and maintaining speech without long hesitations.");
        Add("SPK", "B1", "Can enter unprepared into conversations on familiar topics and express personal opinions on abstract matters.", "Develop range of grammatical structures to express conditionality, cause, and hypothetical scenarios.");
        Add("SPK", "B2", "Can give clear, systematically developed presentations, with highlighting of significant points and relevant supporting detail.", "Enhance natural idiomatic flexibility and precise control over complex discourse markers.");
        Add("SPK", "C1", "Can express ideas fluently and spontaneously, almost effortlessly, selecting an appropriate register for complex communicative situations.", "Polish subtle stylistic nuance and rhetorical pacing in high-stakes negotiations.");
        Add("SPK", "C2", "Can convey finer shades of precise meaning effectively and structure extended speech with natural authority.", "Continue active engagement with high-level academic discussions and professional debates.");

        Add("WRT", "Pre-A1", "Can write isolated basic words such as name, address, and familiar everyday vocabulary.", "Practice forming simple short messages and everyday note-taking.");
        Add("WRT", "A1", "Can write simple isolated phrases and sentences, such as filling out a basic form or postcard.", "Focus on sentence boundaries, standard punctuation, and simple coordinating conjunctions.");
        Add("WRT", "A2", "Can write a series of simple phrases and sentences linked with simple connectors like 'and', 'but' and 'because'.", "Work on paragraph structure and organising chronological descriptions.");
        Add("WRT", "B1", "Can write straightforward connected texts on a range of familiar subjects within their field of interest.", "Strengthen cohesive devices and range of complex sentence structures in analytical writing.");
        Add("WRT", "B2", "Can write clear, detailed texts on a variety of subjects related to their field, synthesising information from different sources.", "Focus on register consistency and varied vocabulary in evaluative arguments.");
        Add("WRT", "C1", "Can produce clear, well-structured, detailed text on complex subjects, showing controlled use of organisational patterns.", "Fine-tune rhetorical subtlety and concise executive synthesis in formal writing.");
        Add("WRT", "C2", "Can write clear, smoothly flowing, complex texts in an appropriate style and with an effective logical structure.", "Maintain sophisticated command across scholarly publications and high-level policy briefs.");

        return t;
    }

    public static (List<string> CanDo, List<string> Growth) CanDoForSkill(string skill, string band)
    {
        if (CanDoTable.TryGetValue((skill, band), out var row))
        {
            return (new List<string> { row.CanDo }, new List<string> { row.Growth });
        }
        return (
            new List<string> { "Observed indicative performance at the diagnosed band." },
            new List<string> { "Continue systematic study across core communicative skills." });
    }

    /// <summary>The readiness layer for a chosen goal (descriptive destinations,
    /// never a score prediction). Accepts both the engine's original target names
    /// and the learner-facing goal names.</summary>
    public static PlacementReadinessLayer? GetReadinessLayer(string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;
        var disclaimer = PlacementWordingPolicy.Disclaimer;
        switch (target.Trim())
        {
            case "OET":
                return new PlacementReadinessLayer
                {
                    Target = "OET",
                    Text = "This diagnostic profile highlights general English foundations and observed skill gaps prior to beginning profession-specific OET healthcare communication preparation.",
                    Disclaimer = disclaimer,
                    CurrencyNote = "OET remains a four-subtest healthcare-specific assessment; this placement test describes general-English readiness only.",
                };
            case "IELTS":
                return new PlacementReadinessLayer
                {
                    Target = "IELTS",
                    Text = "This diagnostic profile indicates whether foundational English development or exam-specific task practice is likely to be your primary focus.",
                    Disclaimer = disclaimer,
                    CurrencyNote = null,
                };
            case "TOEFL":
            case "TOEFL iBT":
                return new PlacementReadinessLayer
                {
                    Target = "TOEFL iBT",
                    Text = "Use this diagnostic profile to assess readiness for academic English tasks and integrated-skill practice formats.",
                    Disclaimer = disclaimer,
                    CurrencyNote = "TOEFL iBT changed January 2026: 1-6 section/overall scale and multistage adaptive Reading/Listening.",
                };
            case "PTE":
            case "PTE Academic":
                return new PlacementReadinessLayer
                {
                    Target = "PTE Academic",
                    Text = "This profile provides insight into linguistic foundation, spoken fluency, and prompt comprehension for computer-delivered task formats.",
                    Disclaimer = disclaimer,
                    CurrencyNote = "PTE added Summarize Group Discussion and Respond to a Situation from August 2025.",
                };
            case "General English":
            case "General":
            case "Cambridge/DET/other":
            case "University":
            case "Work":
                return new PlacementReadinessLayer
                {
                    Target = target.Trim() == "General English" ? "General" : target.Trim(),
                    Text = "This profile assists in selecting an appropriate learning level and targeting communicative priorities.",
                    Disclaimer = disclaimer,
                    CurrencyNote = null,
                };
            default:
                return null;
        }
    }

    /// <summary>Headline: only with all four skills measured. Within one band of
    /// each other → the lower-median band as an indicative overall profile; two or
    /// more bands apart → no single band, an "uneven" range.</summary>
    public static PlacementHeadline DeriveHeadline(string profileType, IReadOnlyList<PlacementSkillResult> skills)
    {
        var none = new PlacementHeadline { Kind = "none", Band = null, Range = null };
        if (profileType != "full") return none;

        var indices = new List<int>();
        foreach (var s in skills)
        {
            if (s.Status != "measured" || s.Band == null) return none;
            var idx = PlacementBands.Index(s.Band);
            if (idx < 0) return none;
            indices.Add(idx);
        }
        if (indices.Count < 4) return none;

        indices.Sort();
        var b1 = indices[0];
        var b2 = indices[1];
        var b4 = indices[3];

        if (b4 - b1 <= 1)
        {
            // Lower median of four sorted values; never above the lowest + 1 band.
            return new PlacementHeadline { Kind = "indicative_overall", Band = PlacementBands.FromIndex(b2), Range = null };
        }
        return new PlacementHeadline
        {
            Kind = "uneven",
            Band = null,
            Range = new[] { PlacementBands.All[b1], PlacementBands.All[b4] },
        };
    }

    public static PlacementResultReport Assemble(PlacementAssemblyInput input)
    {
        var skillResults = new List<PlacementSkillResult>();
        var triggers = new List<string>();
        var hasInsufficient = false;
        var hasProcessing = false;

        foreach (var sk in input.Skills)
        {
            List<string> canDo;
            List<string> growth;
            if (sk.Band != null)
            {
                (canDo, growth) = CanDoForSkill(sk.Skill, sk.Band);
            }
            else
            {
                canDo = new List<string> { "Performance within diagnosed range." };
                growth = new List<string> { "Review construct-level feedback in diagnostics." };
            }

            if (sk.Status == "insufficient_evidence")
            {
                hasInsufficient = true;
                triggers.Add($"Skill {sk.Skill} had insufficient evidence.");
            }
            if (sk.Status == "processing")
            {
                hasProcessing = true;
                triggers.Add("Some responses are still being assessed.");
            }

            skillResults.Add(new PlacementSkillResult
            {
                Skill = sk.Skill,
                Status = sk.Status,
                Band = sk.Band,
                Range = sk.Range,
                Notes = new List<string>(sk.Notes),
                CanDo = canDo,
                GrowthAreas = growth,
            });
        }

        if (input.ProfileType == "foundation_receptive")
        {
            triggers.Add("Partial profile: receptive skills only.");
        }
        else if (input.ProfileType == "skill")
        {
            triggers.Add("Some skills were not assessed in this attempt, so no overall level is reported.");
        }
        else if (input.ProfileType == "partial")
        {
            triggers.Add("Some parts of the test have not been completed yet, so no overall level is reported.");
        }

        // Every flag from the skills and the session.
        var allFlags = new List<string>(input.SessionFlags);
        foreach (var sk in input.Skills)
        {
            allFlags.AddRange(sk.Flags);
        }

        bool Has(string flag) => allFlags.Contains(flag);

        var hasBoundary = Has("boundary_unresolved");
        var hasFloor = Has("floor_unresolved");
        var hasAberrant = Has("aberrant_pattern");
        var hasInconsistent = Has("inconsistent_pattern");
        var hasShortfall = Has("evidenceShortfall") || Has("evidence_shortfall");
        var hasWideWindow = Has("wideWindow") || Has("wide_window");
        var hasRouteDefault = Has("productive_route_default");
        var hasOmissions = Has("effort_omissions");
        var hasRapid = Has("effort_rapid");
        var hasProfileInconsistency = Has("profile_inconsistency");
        var hasBelowRoute = Has("below_route");

        // Counted from the real exclusions (the engine records them per module); the older flag names
        // are kept for reports assembled before the count existed.
        var techReplaced = input.TechnicalReplacements
            + allFlags.Count(f => f == "technical_replaced" || f == "technical_audio");
        var hasTechMultiple = techReplaced >= 2 || Has("technical_replaced_multiple");

        var integrityCount = allFlags.Count(f =>
            f is "effort_rapid" or "effort_omissions" or "ai_suspect_review" or "off_topic" or "profile_inconsistency");

        if (hasOmissions) triggers.Add("Three or more questions omitted due to timeout.");
        if (hasRapid) triggers.Add("Rapid response pattern observed.");
        if (hasWideWindow) triggers.Add("Performance variation observed across different test modules.");
        if (hasRouteDefault) triggers.Add("Productive route used default placement.");
        if (hasProfileInconsistency) triggers.Add("Observed score variation between receptive and productive modules.");
        if (hasBoundary) triggers.Add("Performance was near a band boundary with limited confirming items.");
        if (hasFloor) triggers.Add("Lower performance floor could not be fully resolved.");
        if (hasAberrant) triggers.Add("Non-monotonic response pattern detected.");
        if (hasInconsistent) triggers.Add("Inconsistent response pattern observed across test units.");
        if (hasShortfall) triggers.Add("Diagnostic evidence was limited near the diagnosed boundary.");
        if (hasBelowRoute) triggers.Add("Performance was below the starting route threshold.");
        if (hasTechMultiple) triggers.Add("Several recordings or items had to be replaced because of technical problems.");
        if (integrityCount >= 2) triggers.Add("Multiple performance consistency or integrity flags observed.");

        var unique = new List<string>();
        foreach (var tr in triggers)
        {
            if (!unique.Contains(tr)) unique.Add(tr);
        }

        var isLow = unique.Count > 0 || hasInsufficient || hasProcessing || input.ProfileType != "full";
        var confidence = isLow ? "Low" : "Moderate";

        var reasons = confidence == "Moderate"
            ? new List<string> { "All scheduled modules were completed with consistent diagnostic patterns." }
            : unique;
        foreach (var reason in reasons)
        {
            PlacementWordingPolicy.ScanConfidenceText(reason);
        }

        var headline = DeriveHeadline(input.ProfileType, skillResults);

        var retestAdvice = confidence == "Low"
            ? "Recommended study interval: retest after 2–4 weeks of focused study, or once technical issues are resolved."
            : "Recommended study interval: retest after approximately 8–12 weeks of structured study.";
        PlacementWordingPolicy.ScanCandidateCopy(retestAdvice);

        var report = new PlacementResultReport
        {
            SessionId = input.SessionId,
            ProfileType = input.ProfileType,
            Skills = skillResults,
            Diagnostics = new PlacementDiagnosticsSummary
            {
                LanguageSystems = input.LsDiagnostic,
                LanguageSystemsBreakdown = null,
                ListenToWrite = input.ListenToWrite,
                // The result never states a pronunciation or fluency finding that nothing measured:
                // the Speaking sub-skill indicators carry the real, rated evidence.
                PronunciationNotes = new List<string>(),
                FluencyNotes = new List<string>(),
            },
            Headline = headline,
            Confidence = confidence,
            ConfidenceReasons = reasons,
            Readiness = GetReadinessLayer(input.TargetGoal),
            RetestAdvice = retestAdvice,
            WordingVersion = "2.0.0-beta",
            GeneratedAt = DateTimeOffset.UtcNow.ToString("o"),
            Processing = hasProcessing,
        };

        // Safety net: the whole report text must pass the claims policy.
        PlacementWordingPolicy.ScanCandidateCopy(PlacementJson.Serialize(report));
        return report;
    }
}

/// <summary>Adds the closure-brief result sections (sub-skill indicators,
/// strengths, priorities, goal guidance, action plan) AFTER bands, headline and
/// confidence are final, so they can never move them. Every added string passes
/// the claims policy; on a violation the additions are dropped, not the report.</summary>
public static class PlacementReportEnricher
{
    private static readonly Dictionary<string, string> SkillNames = new()
    {
        ["RD"] = "Reading",
        ["LSN"] = "Listening",
        ["SPK"] = "Speaking",
        ["WRT"] = "Writing",
    };

    public static string SkillName(string skill) => SkillNames.TryGetValue(skill, out var n) ? n : skill;

    // Reading evidence_focus → sub-skill (all 33 distinct values in the pilot bank).
    private static readonly Dictionary<string, string> ReadingMap = BuildReadingMap();

    // Listening evidence_focus → sub-skill (all 33 distinct values in the pilot bank).
    private static readonly Dictionary<string, string> ListeningMap = BuildListeningMap();

    private static Dictionary<string, string> BuildReadingMap()
    {
        var m = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var k in new[]
        {
            "explicit detail", "literal recognition", "number recognition", "word recognition", "explicit change",
            "explicit temporal detail", "sequence", "reason", "simple reason", "simple purpose/detail", "comparison",
        })
        {
            m[k] = "detail";
        }
        foreach (var k in new[] { "gist", "main argument", "basic purpose" })
        {
            m[k] = "gist";
        }
        foreach (var k in new[]
        {
            "simple inference", "inference", "unstated assumption", "pragmatic meaning",
            "pragmatic/argumentative meaning", "lexical nuance",
        })
        {
            m[k] = "inference";
        }
        foreach (var k in new[] { "cohesion/sentence insertion", "discourse function", "discourse relation", "reference resolution" })
        {
            m[k] = "cohesion";
        }
        foreach (var k in new[] { "cross-text matching", "cross-text detail", "cross-text nuance", "cross-text synthesis", "synthesis" })
        {
            m[k] = "synthesis";
        }
        foreach (var k in new[] { "stance", "argument/qualification", "rhetorical purpose", "evidence evaluation" })
        {
            m[k] = "stance";
        }
        return m;
    }

    private static Dictionary<string, string> BuildListeningMap()
    {
        var m = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var k in new[]
        {
            "explicit time", "explicit detail", "explicit place", "instruction", "qualification", "reason",
            "explicit change", "explicit choice", "explicit number", "contrast/detail", "context qualification",
            "decision", "simple condition", "simple reason", "basic listening",
        })
        {
            m[k] = "detail";
        }
        // Gist: what the whole listening is about. A listening's "main argument" is the argument the
        // speaker builds, which is the synthesis / argument group below.
        foreach (var k in new[] { "gist", "main point", "purpose" })
        {
            m[k] = "gist";
        }
        foreach (var k in new[]
        {
            "inference", "simple inference", "conceptual inference", "nuanced inference",
        })
        {
            m[k] = "inference";
        }
        // Speaker attitude and pragmatics: what is meant beyond what is said.
        foreach (var k in new[]
        {
            "attitude/risk", "detail/stance", "stance/interaction",
            "pragmatic assumption", "pragmatic reason", "pragmatic function",
        })
        {
            m[k] = "attitude";
        }
        foreach (var k in new[] { "discourse", "interaction/discourse", "turn tracking" })
        {
            m[k] = "discourse";
        }
        // Synthesis and argument: pulling points together and following the line of argument.
        foreach (var k in new[] { "synthesis", "main argument" })
        {
            m[k] = "synthesis";
        }
        return m;
    }

    // Method 2.1.0-beta display taxonomy (owner's closure specification, section 10).
    // Reading: detail; gist; inference; cohesion/reference; cross-text/synthesis; stance/argument.
    private static readonly Dictionary<string, string> ReadingLabels = new()
    {
        ["detail"] = "Detail",
        ["gist"] = "Gist",
        ["inference"] = "Inference",
        ["cohesion"] = "Cohesion and reference",
        ["synthesis"] = "Cross-text and synthesis",
        ["stance"] = "Stance and argument",
    };

    // Listening: detail; gist; inference; speaker attitude/pragmatics; discourse/turn tracking;
    // synthesis/argument. A group the bank backs with too few items shows "not enough evidence".
    private static readonly Dictionary<string, string> ListeningLabels = new()
    {
        ["detail"] = "Detail",
        ["gist"] = "Gist",
        ["inference"] = "Inference",
        ["attitude"] = "Speaker attitude and pragmatics",
        ["discourse"] = "Discourse and turn tracking",
        ["synthesis"] = "Synthesis and argument",
    };

    // Speaking: intelligibility; fluency; grammar; vocabulary; coherence; communication / task
    // fulfilment. Every trait is scored on its own (earlier results scored coherence inside
    // communication, and show no coherence entry).
    private static readonly Dictionary<string, string> SpeakingLabels = new()
    {
        ["intelligibility"] = "Intelligibility",
        ["fluency"] = "Fluency",
        ["grammar"] = "Grammar",
        ["vocabulary"] = "Vocabulary",
        ["coherence"] = "Coherence",
        ["communication"] = "Communication and task fulfilment",
    };

    // Writing: task fulfilment; organisation; cohesion; grammar; vocabulary; register.
    // mechanics_register is the earlier method's combined trait; it only appears for results
    // scored under it.
    private static readonly Dictionary<string, string> WritingLabels = new()
    {
        ["task_fulfilment"] = "Task fulfilment",
        ["organisation"] = "Organisation",
        ["cohesion"] = "Cohesion",
        ["grammar"] = "Grammar",
        ["vocabulary"] = "Vocabulary",
        ["register"] = "Register",
        ["mechanics_register"] = "Register and accuracy",
    };

    /// <summary>The sub-skill an item's evidence focus belongs to, or null when unmapped.</summary>
    public static string? SubskillFor(string module, string? evidenceFocus)
    {
        if (string.IsNullOrWhiteSpace(evidenceFocus)) return null;
        var map = module == PlacementModules.Reading ? ReadingMap : module == PlacementModules.Listening ? ListeningMap : null;
        return map != null && map.TryGetValue(evidenceFocus.Trim(), out var sub) ? sub : null;
    }

    /// <summary>Objective indicator: needs at least 2 answered items to say anything.</summary>
    public static string ObjectiveIndicator(int correct, int total)
    {
        if (total < 2) return "not_enough_evidence";
        var rate = (double)correct / total;
        if (rate >= 0.75) return "strength";
        if (rate <= 1.0 / 3.0) return "priority";
        return "developing";
    }

    private static List<PlacementSubskillIndicator> ObjectiveSubskills(
        string module,
        PlacementObjectiveState state,
        Func<string, PlacementObjectiveItem?> findItem,
        Dictionary<string, string> labels)
    {
        var counts = new Dictionary<string, (int Correct, int Total)>(StringComparer.Ordinal);
        foreach (var r in state.Responses)
        {
            if (r.Omitted) continue;
            var item = findItem(r.ItemId);
            var sub = SubskillFor(module, item?.EvidenceFocus);
            if (sub == null) continue;
            counts.TryGetValue(sub, out var cell);
            cell.Total += 1;
            cell.Correct += r.Correct ? 1 : 0;
            counts[sub] = cell;
        }

        var result = new List<PlacementSubskillIndicator>();
        foreach (var (key, label) in labels)
        {
            counts.TryGetValue(key, out var cell);
            result.Add(new PlacementSubskillIndicator
            {
                Key = key,
                Label = label,
                Correct = cell.Correct,
                Total = cell.Total,
                Basis = "items",
                Indicator = ObjectiveIndicator(cell.Correct, cell.Total),
            });
        }
        return result;
    }

    /// <summary>Productive indicator from the live usable ratings: strength when the
    /// trait meets upper-band expectation (3 or better on average), priority when it
    /// falls short of lower-band expectation, developing in between.</summary>
    private static List<PlacementSubskillIndicator> ProductiveSubskills(
        IReadOnlyList<PlacementProductiveRating> liveRatings,
        string[] traits,
        Dictionary<string, string> labels)
    {
        var result = new List<PlacementSubskillIndicator>();
        foreach (var trait in traits)
        {
            var lower = new List<int>();
            var upper = new List<int>();
            foreach (var r in liveRatings)
            {
                if (r.AtLower.TryGetValue(trait, out var l)) lower.Add(l);
                if (r.AtUpper.TryGetValue(trait, out var u)) upper.Add(u);
            }

            var indicator = "not_enough_evidence";
            if (lower.Count >= 2)
            {
                var meanLower = lower.Average();
                var meanUpper = upper.Count > 0 ? upper.Average() : 0.0;
                if (meanUpper >= 3.0) indicator = "strength";
                else if (meanLower < 2.5) indicator = "priority";
                else indicator = "developing";
            }

            result.Add(new PlacementSubskillIndicator
            {
                Key = trait,
                Label = labels.TryGetValue(trait, out var label) ? label : trait,
                Correct = 0,
                Total = lower.Count,
                Basis = "tasks",
                Indicator = indicator,
            });
        }
        return result;
    }

    private static List<PlacementProductiveRating> LiveUsable(PlacementProductiveState state) =>
        state.Ratings.Where(r => r.SupersededBy == null && r.Usable).ToList();

    public static List<PlacementSubskillGroup> BuildSubskills(
        PlacementSessionState session,
        Func<string, PlacementObjectiveItem?> findItem)
    {
        var groups = new List<PlacementSubskillGroup>
        {
            new() { Skill = "RD", Items = ObjectiveSubskills(PlacementModules.Reading, session.RdState, findItem, ReadingLabels) },
        };
        if (!session.Accommodations.TranscriptAccess)
        {
            groups.Add(new PlacementSubskillGroup
            {
                Skill = "LSN",
                Items = ObjectiveSubskills(PlacementModules.Listening, session.LsnState, findItem, ListeningLabels),
            });
        }

        var spk = LiveUsable(session.SpkState);
        if (spk.Count > 0)
        {
            groups.Add(new PlacementSubskillGroup
            {
                Skill = "SPK",
                Items = ProductiveSubskills(spk, TraitKeysFor(spk, PlacementTraits.Speaking, PlacementTraits.SpeakingLegacy), SpeakingLabels),
            });
        }
        var wrt = LiveUsable(session.WrtState);
        if (wrt.Count > 0)
        {
            groups.Add(new PlacementSubskillGroup
            {
                Skill = "WRT",
                Items = ProductiveSubskills(wrt, TraitKeysFor(wrt, PlacementTraits.Writing, PlacementTraits.WritingLegacy), WritingLabels),
            });
        }
        return groups;
    }

    /// <summary>The six traits of the current method, plus any earlier-method trait a live rating
    /// actually carries (a result scored under the five-trait rubric keeps showing what it measured,
    /// and a trait it never scored shows "not enough evidence" instead of an invented value).</summary>
    private static string[] TraitKeysFor(
        IReadOnlyList<PlacementProductiveRating> liveRatings,
        string[] current,
        string[] legacy)
    {
        var keys = new List<string>(current);
        foreach (var key in legacy)
        {
            if (keys.Contains(key)) continue;
            if (liveRatings.Any(r => r.AtLower.ContainsKey(key)))
            {
                keys.Add(key);
            }
        }
        return keys.ToArray();
    }

    /// <summary>Goal guidance: descriptive next steps for the chosen destination.
    /// Never an exam score, a band equivalent or a pass/fail claim.</summary>
    public static PlacementGoalGuidance BuildGoalGuidance(string goal, string? detail)
    {
        var steps = new List<string>();
        switch (goal)
        {
            case "IELTS":
                steps.Add("Use the priorities above to decide whether to strengthen general English first or begin IELTS task practice.");
                steps.Add("Start IELTS-style practice with your strongest skill and keep building the weaker skills at the same time.");
                break;
            case "TOEFL":
            case "TOEFL iBT":
                steps.Add("Use the priorities above to decide whether to strengthen general English first or begin TOEFL task practice.");
                steps.Add("Practise integrated tasks that combine reading, listening, speaking and writing once your weakest skill is steady.");
                break;
            case "PTE":
            case "PTE Academic":
                steps.Add("Use the priorities above to decide whether to strengthen general English first or begin PTE task practice.");
                steps.Add("Practise timed, computer-based task formats once your spoken fluency and comprehension feel steady.");
                break;
            case "OET":
                steps.Add("OET tests healthcare communication. This profile shows your general English foundations only.");
                steps.Add("Build the weakest skills shown above first, then add profession-specific OET practice with your account.");
                break;
            default:
                steps.Add("Choose study material at the level shown for your weakest skill, then move up one step at a time.");
                steps.Add("Practise all four skills every week and give extra time to the priorities listed above.");
                break;
        }
        steps.Add("Retake this placement after a focused block of study to see what has changed.");

        return new PlacementGoalGuidance
        {
            Goal = goal,
            Detail = string.IsNullOrWhiteSpace(detail) ? null : detail.Trim(),
            Steps = steps,
            Note = "Guidance only. Your goal does not change your result and does not estimate any exam score.",
        };
    }

    public static void Enrich(
        PlacementResultReport report,
        PlacementSessionState session,
        Func<string, PlacementObjectiveItem?> findItem,
        string? rulesetVersion)
    {
        report.RulesetVersion = rulesetVersion;

        List<PlacementSubskillGroup> subskills;
        PlacementGoalGuidance guidance;
        var strengths = new List<string>();
        var priorities = new List<string>();
        var plan = new List<PlacementActionStep>();

        try
        {
            subskills = BuildSubskills(session, findItem);
            // A productive skill with no committed result (still being assessed, a technical outcome, or a response that could
            // not be assessed) has no verified trait profile: its preliminary indicators never become strengths,
            // priorities or action-plan evidence.
            var queuedForReview = report.Skills
                .Where(s => s.Status != "measured" && s.Notes.Any(PlacementLimits.IsNoResultNote))
                .Select(s => s.Skill)
                .ToHashSet(StringComparer.Ordinal);
            if (queuedForReview.Count > 0)
            {
                subskills = subskills.Where(g => !queuedForReview.Contains(g.Skill)).ToList();
            }
            guidance = BuildGoalGuidance(session.TargetGoal, session.TargetDetail);

            // Strengths and priorities from the measured skills.
            var measured = report.Skills
                .Where(s => s.Status == "measured" && s.Band != null)
                .Select(s => (Skill: s.Skill, Index: PlacementBands.Index(s.Band!)))
                .Where(s => s.Index >= 0)
                .OrderBy(s => s.Index)
                .ToList();

            if (measured.Count >= 2)
            {
                var top = measured[measured.Count - 1];
                var low = measured[0];
                if (top.Index > low.Index)
                {
                    strengths.Add($"{SkillName(top.Skill)} is your strongest skill in this profile.");
                    priorities.Add($"{SkillName(low.Skill)} is the skill to build first.");
                }
                else
                {
                    strengths.Add("Your measured skills sit at a similar level, so you can build them together.");
                }
            }

            foreach (var group in subskills)
            {
                foreach (var item in group.Items)
                {
                    if (item.Indicator == "strength" && strengths.Count < 5)
                    {
                        strengths.Add($"{SkillName(group.Skill)}: {item.Label} looks like a strength.");
                    }
                    else if (item.Indicator == "priority" && priorities.Count < 5)
                    {
                        priorities.Add($"{SkillName(group.Skill)}: {item.Label} needs the most practice.");
                    }
                }
            }

            var breakdown = report.Diagnostics.LanguageSystemsBreakdown;
            if (breakdown != null)
            {
                if (breakdown.Grammar.Weaknesses.Count > 0 && priorities.Count < 6)
                {
                    priorities.Add($"Grammar: {string.Join(", ", breakdown.Grammar.Weaknesses)}.");
                }
                if (breakdown.Vocabulary.Weaknesses.Count > 0 && priorities.Count < 6)
                {
                    priorities.Add($"Vocabulary: {string.Join(", ", breakdown.Vocabulary.Weaknesses)}.");
                }
                if (breakdown.Grammar.Strengths.Count > 0 && strengths.Count < 6)
                {
                    strengths.Add($"Grammar: {string.Join(", ", breakdown.Grammar.Strengths)}.");
                }
            }

            // Action plan: weakest two measured skills, grammar/vocabulary, missing evidence, goal, retest.
            foreach (var lowSkill in measured.Take(2))
            {
                var skillResult = report.Skills.First(s => s.Skill == lowSkill.Skill);
                var weakSubs = subskills
                    .Where(g => g.Skill == lowSkill.Skill)
                    .SelectMany(g => g.Items)
                    .Where(i => i.Indicator == "priority")
                    .Select(i => i.Label.ToLowerInvariant())
                    .ToList();
                var growth = skillResult.GrowthAreas.FirstOrDefault() ?? "Keep practising this skill every week.";
                var detail = weakSubs.Count > 0 ? $"{growth} Focus on: {string.Join(", ", weakSubs)}." : growth;
                plan.Add(new PlacementActionStep
                {
                    Title = $"Strengthen your {SkillName(lowSkill.Skill)}",
                    Detail = detail,
                    Skill = lowSkill.Skill,
                });
            }

            if (breakdown != null && breakdown.Grammar.Weaknesses.Count > 0)
            {
                plan.Add(new PlacementActionStep
                {
                    Title = "Grammar practice",
                    Detail = $"Review these structures: {string.Join(", ", breakdown.Grammar.Weaknesses)}.",
                    Skill = "LS",
                });
            }
            if (breakdown != null && breakdown.Vocabulary.Weaknesses.Count > 0)
            {
                plan.Add(new PlacementActionStep
                {
                    Title = "Vocabulary practice",
                    Detail = $"Review these word areas: {string.Join(", ", breakdown.Vocabulary.Weaknesses)}.",
                    Skill = "LS",
                });
            }

            // Only genuinely missing evidence asks for a retake (a skill that could not be assessed included); a skill still
            // being assessed, or waiting for the candidate's retry, fills itself in.
            var missing = report.Skills
                .Where(s => (s.Status is "insufficient_evidence" or "not_measured")
                    && !s.Notes.Contains(PlacementLimits.AssessingNote)
                    && !s.Notes.Contains(PlacementLimits.TechnicalNote))
                .ToList();
            if (missing.Count > 0)
            {
                plan.Add(new PlacementActionStep
                {
                    Title = "Complete the missing evidence",
                    Detail = $"Retake the parts that show no level yet ({string.Join(", ", missing.Select(m => SkillName(m.Skill)))}) so your profile covers all four skills.",
                    Skill = "ALL",
                });
            }

            plan.Add(new PlacementActionStep
            {
                Title = "Your next step for " + guidance.Goal,
                Detail = guidance.Steps.Count > 0 ? guidance.Steps[0] : guidance.Note,
                Skill = "ALL",
            });
            plan.Add(new PlacementActionStep
            {
                Title = "Plan your retest",
                Detail = report.RetestAdvice,
                Skill = "ALL",
            });
        }
        catch (Exception)
        {
            // The enrichment is additive: a failure here must never cost the
            // candidate their result.
            return;
        }

        // The claims scan covers the platform's own wording only. The candidate's free-text target
        // (for example "IELTS band 7") is echoed back verbatim, so it must not decide whether the
        // strengths, priorities and action plan are shown.
        var addition = new
        {
            subskills,
            goal = new PlacementGoalGuidance { Goal = guidance.Goal, Detail = null, Steps = guidance.Steps, Note = guidance.Note },
            strengths,
            priorities,
            actionPlan = plan,
        };
        if (PlacementWordingPolicy.FindViolation(PlacementJson.Serialize(addition)) != null)
        {
            return;
        }

        report.Subskills = subskills;
        report.Goal = guidance;
        report.Strengths = strengths;
        report.Priorities = priorities;
        report.ActionPlan = plan;
    }
}
