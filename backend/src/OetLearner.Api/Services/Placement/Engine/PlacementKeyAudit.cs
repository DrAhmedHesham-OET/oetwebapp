using System.Globalization;
using System.Text.RegularExpressions;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Placement.Engine;

// ─────────────────────────────────────────────────────────────────────────────
// Question bank audit (Free Placement Test specification, Q-01 / Q-02, 1 Dec 2026).
//
// Computed from the loaded bank every time an admin opens the placement inventory (it is a section of that
// report): pure, in memory, no AI provider, no write, never on a schedule and never in CI. It looks for the
// patterns that let a test-taker answer without the skill being tested - a key that sits in the same slot,
// is the longest option or is the only cautious one - and for items that break the bank's own rules
// (3 to 5 distinct options, a recorded key, a rationale, a sub-skill tag).
//
// It is a screen, not a verdict: the checks read the TEXT only, the thresholds are admin tunables
// (Tunables.PlacementKeyAudit*), and `limitations` says what it cannot do. The independent human check of every key,
// distractor, script and prompt, and a pilot evaluation with expert-rated responses, stay with the owner.
//
// JSON: members are snake_case and dictionaries hold anything whose keys are data, like the rest of the inventory.
// ─────────────────────────────────────────────────────────────────────────────
public static class PlacementKeyAudit
{
    private const int MinOptions = 3;
    private const int MaxOptions = 5;

    private static readonly string[] AuditedModules =
    {
        PlacementModules.LanguageSystems,
        PlacementModules.Reading,
        PlacementModules.Listening,
    };

    private static readonly string[] Limitations =
    {
        "A screen on the question text only: it finds patterns that tend to cue an answer. It cannot prove that an item is sound or unsound and it is not a substitute for an expert reading every key, distractor, script and prompt.",
        "Key position is measured in the stored option order. Delivery shuffles the options for every candidate and item, so a position bias in the stored order does not reach a candidate; length and cautious-wording cues do.",
        "The form check compares only the capital letter at the start and the full stop at the end of each option. It cannot judge whether an option is grammatical, and a proper noun can trigger it.",
        "The cautious-word and extreme-word lists are short, fixed English lists (editable under Admin > Settings > All backend tunables > Placement). Only options with enough words are compared, so single-word grammar options are skipped.",
        "No difficulty, discrimination or response-time data exist (pilot, uncalibrated bank), so nothing here says an item sits at the right CEFR level or separates strong from weak candidates.",
        "A pilot evaluation with representative candidate responses and expert ratings, and the independent human review of the items, remain an owner and field-data task. Nothing here replaces them.",
        "Speaking and Writing tasks have no keyed options and are not covered; their instruction clarity, expected length and coverage need a person's review. Listening scripts and recordings are not compared with the options.",
    };

    /// <summary>The audit of every pilot-bank item and every item of a content pack the caller keeps
    /// (<paramref name="include"/>). Never throws: a failure becomes <c>unavailable</c> so the inventory still loads.</summary>
    public static object Build(PlacementSeedBank bank, Func<PlacementObjectiveItem, bool> include)
    {
        try
        {
            return BuildCore(bank, include);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new { unavailable = true, reason = ex.GetType().Name };
        }
    }

    private static object BuildCore(PlacementSeedBank bank, Func<PlacementObjectiveItem, bool> include)
    {
        var slotShare = Tunables.PlacementKeyAuditSlotSharePct.Value / 100.0;
        var slotMinItems = Tunables.PlacementKeyAuditSlotMinItems.Value;
        var tolerance = Tunables.PlacementKeyAuditLengthTolerancePct.Value / 100.0;
        var muchLonger = 1.0 + Tunables.PlacementKeyAuditMuchLongerPct.Value / 100.0;
        var minWords = Tunables.PlacementKeyAuditMinOptionWords.Value;
        var flagCap = Tunables.PlacementKeyAuditFlagCap.Value;
        var hedgeWords = Tunables.PlacementKeyAuditHedgeWords.Value;
        var absoluteWords = Tunables.PlacementKeyAuditAbsoluteWords.Value;
        var hedge = WordPattern(hedgeWords);
        var absolute = WordPattern(absoluteWords);

        var facts = new List<Facts>();
        foreach (var module in AuditedModules)
        {
            foreach (var item in bank.ItemsFor(module))
            {
                if (!include(item)) continue;
                facts.Add(Measure(bank, item, module, hedge, absolute, tolerance, muchLonger, minWords));
            }
        }

        var modules = new List<object>();
        foreach (var module in AuditedModules)
        {
            var moduleFacts = facts.Where(f => f.Module == module).ToList();
            var bands = new List<object>();
            foreach (var band in PlacementBands.All)
            {
                var bandFacts = moduleFacts.Where(f => string.Equals(f.Band, band, StringComparison.Ordinal)).ToList();
                if (bandFacts.Count == 0) continue;
                bands.Add(Summarise(module, band, bandFacts, slotShare, slotMinItems));
            }
            modules.Add(new
            {
                module,
                summary = Summarise(module, null, moduleFacts, slotShare, slotMinItems),
                bands,
            });
        }

        // The most flagged items first: a broken item (no key, a duplicated option, a wrong option count) outranks a cue.
        var flagged = facts
            .Where(f => f.Reasons.Count > 0)
            .OrderByDescending(f => f.Reasons.Sum(reason => ReasonWeight(reason)))
            .ThenByDescending(f => f.Reasons.Count)
            .ThenBy(f => f.ItemId, StringComparer.Ordinal)
            .ToList();

        var byReason = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var fact in flagged)
        {
            foreach (var reason in fact.Reasons)
            {
                byReason[reason] = byReason.TryGetValue(reason, out var seen) ? seen + 1 : 1;
            }
        }

        var packs = facts
            .Where(f => f.PackId != null)
            .Select(f => f.PackId!)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();

        return new
        {
            scope = new
            {
                items = facts.Count,
                pilot_items = facts.Count(f => f.PackId == null),
                pack_items = facts.Count(f => f.PackId != null),
                packs,
            },
            modules,
            flagged_items = flagged
                .Take(flagCap)
                .Select(f => new { item_id = f.ItemId, module = f.Module, band = f.Band, pack_id = f.PackId, reasons = f.Reasons })
                .ToList(),
            flagged_total = flagged.Count,
            by_reason = byReason,
            thresholds = new
            {
                slot_share = Math.Round(slotShare, 3),
                slot_min_items = slotMinItems,
                length_tolerance = Math.Round(tolerance, 3),
                much_longer_ratio = Math.Round(muchLonger, 3),
                min_option_words = minWords,
                min_options = MinOptions,
                max_options = MaxOptions,
                hedge_words = hedgeWords,
                absolute_words = absoluteWords,
            },
            limitations = Limitations,
        };
    }

    // ── Per-item measurements ────────────────────────────────────────────────

    private sealed class WordStats
    {
        public bool KeyConsidered;
        public bool KeyHit;
        public int OthersConsidered;
        public int OthersHit;
    }

    private sealed class Facts
    {
        public string ItemId = string.Empty;
        public string Module = string.Empty;
        public string Band = string.Empty;
        public string? PackId;
        public int OptionCount;
        /// <summary>1-based position of the key in the stored option order; 0 when the key is not among the options.</summary>
        public int KeySlot;
        public bool HasKey;
        public bool LengthMeasured;
        public bool KeyStrictlyLongest;
        public bool KeyNearMean;
        public bool FormInconsistent;
        public bool MissingRationale;
        public bool MissingTag;
        public WordStats Hedge = new();
        public WordStats Absolute = new();
        /// <summary>Why the item is flagged (structural problems and answer cues). Metadata gaps are counted, not listed.</summary>
        public List<string> Reasons = new();
    }

    private static Facts Measure(
        PlacementSeedBank bank,
        PlacementObjectiveItem item,
        string module,
        Regex? hedge,
        Regex? absolute,
        double tolerance,
        double muchLonger,
        int minWords)
    {
        var options = item.Options;
        var texts = options.Select(o => (o.Text ?? string.Empty).Trim()).ToList();
        var facts = new Facts
        {
            ItemId = item.ItemId,
            Module = module,
            Band = item.Band,
            PackId = item.PackId,
            OptionCount = options.Count,
        };

        bank.RestrictedKeys.TryGetValue(item.ItemId, out var key);
        facts.HasKey = key != null;
        var keyOptionId = key?.KeyOptionId;
        var keyIndex = keyOptionId == null
            ? -1
            : options.FindIndex(o => string.Equals(o.OptionId, keyOptionId, StringComparison.Ordinal));
        facts.KeySlot = keyIndex + 1;

        facts.MissingRationale = key == null || string.IsNullOrWhiteSpace(key.Rationale);
        facts.MissingTag = module == PlacementModules.LanguageSystems
            ? string.IsNullOrWhiteSpace(item.Construct)
            : PlacementReportEnricher.SubskillFor(module, item.EvidenceFocus) == null;

        // Structural problems.
        if (options.Count < MinOptions || options.Count > MaxOptions) facts.Reasons.Add("option_count_out_of_range");
        var normalised = texts.Select(NormaliseOption).Where(t => t.Length > 0).ToList();
        if (normalised.Count != normalised.Distinct(StringComparer.Ordinal).Count()) facts.Reasons.Add("duplicate_options");
        if (!facts.HasKey) facts.Reasons.Add("no_key");
        else if (keyIndex < 0) facts.Reasons.Add("key_not_in_options");

        // Answer cues. They need the key among the options.
        if (keyIndex >= 0 && options.Count >= 2)
        {
            var lengths = texts.Select(t => t.Length).ToList();
            var keyLength = lengths[keyIndex];
            var others = lengths.Where((_, index) => index != keyIndex).ToList();
            var mean = lengths.Average();
            facts.LengthMeasured = true;
            facts.KeyStrictlyLongest = keyLength > others.Max();
            facts.KeyNearMean = mean > 0 && Math.Abs(keyLength - mean) <= tolerance * mean;
            if (facts.KeyStrictlyLongest && CountWords(texts[keyIndex]) >= minWords && keyLength >= muchLonger * others.Average())
            {
                facts.Reasons.Add("key_much_longer");
            }

            facts.Hedge = MeasureWords(hedge, texts, keyIndex, minWords);
            facts.Absolute = MeasureWords(absolute, texts, keyIndex, minWords);
            if (facts.Hedge.KeyConsidered && facts.Hedge.KeyHit && facts.Hedge.OthersConsidered >= 2 && facts.Hedge.OthersHit == 0)
            {
                facts.Reasons.Add("hedge_cue");
            }
            if (facts.Absolute.KeyConsidered && !facts.Absolute.KeyHit && facts.Absolute.OthersHit >= 2)
            {
                facts.Reasons.Add("absolute_cue");
            }
        }

        facts.FormInconsistent = FormInconsistent(texts);
        if (facts.FormInconsistent) facts.Reasons.Add("form_inconsistent");
        return facts;
    }

    /// <summary>Does the key, and do the other options, contain a word of the pattern? Only options with enough
    /// words are read, so a one-word grammar option never counts.</summary>
    private static WordStats MeasureWords(Regex? pattern, IReadOnlyList<string> texts, int keyIndex, int minWords)
    {
        var stats = new WordStats();
        if (pattern == null || keyIndex < 0) return stats;
        for (var index = 0; index < texts.Count; index++)
        {
            var text = texts[index];
            if (CountWords(text) < minWords) continue;
            var hit = pattern.IsMatch(text);
            if (index == keyIndex)
            {
                stats.KeyConsidered = true;
                stats.KeyHit = hit;
            }
            else
            {
                stats.OthersConsidered++;
                if (hit) stats.OthersHit++;
            }
        }
        return stats;
    }

    /// <summary>Heuristic: the options do not all start with a capital (or all with a small letter) or do not all end
    /// with a full stop (or all without). "I" is always a capital, so it is left out of the first comparison.</summary>
    private static bool FormInconsistent(IReadOnlyList<string> texts)
    {
        var filled = texts.Where(t => t.Length > 0).ToList();
        if (filled.Count < 2) return false;

        var capitals = filled
            .Where(t => char.IsLetter(t[0]) && !IsPronounI(t))
            .Select(t => char.IsUpper(t[0]))
            .Distinct()
            .Count();
        var endings = filled
            .Select(t => ".!?".IndexOf(t[t.Length - 1]) >= 0)
            .Distinct()
            .Count();
        return capitals > 1 || endings > 1;
    }

    private static bool IsPronounI(string text) =>
        text == "I"
        || text.StartsWith("I ", StringComparison.Ordinal)
        || text.StartsWith("I'", StringComparison.Ordinal)
        || text.StartsWith("I’", StringComparison.Ordinal);

    private static string NormaliseOption(string text) =>
        new string(text.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static int CountWords(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    private static Regex? WordPattern(IReadOnlyList<string> words)
    {
        var parts = words
            .Where(w => !string.IsNullOrWhiteSpace(w))
            .Select(w => Regex.Escape(w.Trim()))
            .ToList();
        if (parts.Count == 0) return null;
        // Whole words only; "can't" is not "can".
        return new Regex(
            @"\b(?:" + string.Join("|", parts) + @")\b(?!['’])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));
    }

    private const int StructuralWeight = 3;

    /// <summary>A broken item outranks an answer cue when the list is cut to the top items.</summary>
    private static int ReasonWeight(string reason) => reason switch
    {
        "no_key" or "key_not_in_options" or "duplicate_options" or "option_count_out_of_range" => StructuralWeight,
        _ => 1,
    };

    // ── Summaries (one module, or one band of a module) ──────────────────────

    private static double Rate(int part, int whole) =>
        whole == 0 ? 0.0 : Math.Round((double)part / whole, 3);

    private static object WordSummary(List<Facts> rows, Func<Facts, WordStats> pick)
    {
        var keysConsidered = rows.Count(r => pick(r).KeyConsidered);
        var keysWithWord = rows.Count(r => pick(r).KeyConsidered && pick(r).KeyHit);
        var othersConsidered = rows.Sum(r => pick(r).OthersConsidered);
        var othersWithWord = rows.Sum(r => pick(r).OthersHit);
        return new
        {
            keys_considered = keysConsidered,
            keys_with_word = keysWithWord,
            key_rate = Rate(keysWithWord, keysConsidered),
            distractors_considered = othersConsidered,
            distractors_with_word = othersWithWord,
            distractor_rate = Rate(othersWithWord, othersConsidered),
        };
    }

    private static object Summarise(string module, string? band, List<Facts> rows, double slotShare, int slotMinItems)
    {
        var keyed = rows.Where(r => r.KeySlot > 0).ToList();

        var optionCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var group in rows.GroupBy(r => r.OptionCount).OrderBy(g => g.Key))
        {
            optionCounts[group.Key.ToString(CultureInfo.InvariantCulture)] = group.Count();
        }

        var slotCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var widest = rows.Count == 0 ? 0 : Math.Min(rows.Max(r => r.OptionCount), 8);
        var topSlot = 0;
        var topCount = 0;
        for (var slot = 1; slot <= widest; slot++)
        {
            var count = keyed.Count(r => r.KeySlot == slot);
            slotCounts[slot.ToString(CultureInfo.InvariantCulture)] = count;
            if (count > topCount)
            {
                topCount = count;
                topSlot = slot;
            }
        }
        var topShare = keyed.Count == 0 ? 0.0 : (double)topCount / keyed.Count;
        // What a fair spread would give that slot: an item with n options puts the key there 1 time in n.
        var expectedShare = keyed.Count == 0 || topSlot == 0
            ? 0.0
            : keyed.Sum(r => r.OptionCount >= topSlot ? 1.0 / r.OptionCount : 0.0) / keyed.Count;

        var measured = rows.Where(r => r.LengthMeasured).ToList();
        var longest = measured.Count(r => r.KeyStrictlyLongest);
        var nearMean = measured.Count(r => r.KeyNearMean);
        var muchLonger = rows.Count(r => r.Reasons.Contains("key_much_longer"));

        return new
        {
            module,
            band,
            items = rows.Count,
            items_with_key = rows.Count(r => r.HasKey),
            option_counts = optionCounts,
            key_slots = new
            {
                counts = slotCounts,
                keyed = keyed.Count,
                max_slot = topSlot,
                max_share = Math.Round(topShare, 3),
                expected_share = Math.Round(expectedShare, 3),
                // Only judged once enough items back the figure.
                flagged = keyed.Count >= slotMinItems && topShare > slotShare,
            },
            key_length = new
            {
                measured = measured.Count,
                longest,
                longest_rate = Rate(longest, measured.Count),
                // A fair spread makes the key the longest option 1 time in n.
                longest_expected_rate = measured.Count == 0 ? 0.0 : Math.Round(measured.Average(r => 1.0 / r.OptionCount), 3),
                much_longer = muchLonger,
                much_longer_rate = Rate(muchLonger, measured.Count),
                near_mean = nearMean,
                near_mean_rate = Rate(nearMean, measured.Count),
            },
            hedge = WordSummary(rows, r => r.Hedge),
            absolute = WordSummary(rows, r => r.Absolute),
            form_inconsistent = rows.Count(r => r.FormInconsistent),
            // Items that break the bank's own rules: no recorded key, a key that is not an option, a duplicated
            // option, or fewer than 3 / more than 5 options. Each item counts once.
            structural_problems = rows.Count(r => r.Reasons.Any(reason => ReasonWeight(reason) >= StructuralWeight)),
            missing_rationale = rows.Count(r => r.MissingRationale),
            missing_tag = rows.Count(r => r.MissingTag),
        };
    }
}
