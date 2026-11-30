using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Recalls;

/// <summary>
/// Owner brief 9 Nov 2026 ("Recalls: British English + duplicate cleanup"). One on-demand, admin-only
/// tool that audits every live Recall word and, when told to apply, fixes it:
/// <list type="number">
/// <item>American spellings become the one approved UK form (Term, synonyms, collocations, related terms,
/// definition and example text); the American form is kept only in the admin-side AmericanSpelling note.</item>
/// <item>Entries that are the same word (hyphen / space / case / American-vs-British variants, see
/// <see cref="RecallCanonicalSpelling.DuplicateKey"/>) are merged into ONE entry: per-set occurrence counts
/// are added together, source links and history are kept, learner progress, favourites and Review Mistakes
/// are moved onto the surviving entry, and the merged-away rows are archived (never deleted).</item>
/// <item>Owner brief 30 Nov 2026: singular/plural and other same-word variants (the rule is in
/// <see cref="RecallCanonicalSpelling"/>) are listed as candidates and merged
/// the same way, but only the pairs the admin sends. The form recalled most often is kept with its own audio
/// (a tie keeps the singular), so only that spelling is accepted afterwards.</item>
/// <item>The stored frequency invariants (ExamFrequencyCount = sum of the per-set map; set codes = map keys)
/// are re-established.</item>
/// <item>A verification pass runs the real grading rule over every surviving word.</item>
/// </list>
/// Preview and apply run the SAME code inside one transaction: preview rolls it back, so the report can never
/// promise something apply does not do. Apply is idempotent (a second run changes nothing). It calls no AI
/// provider, runs only on an admin click and never in CI.
/// </summary>
public sealed class RecallCanonicalAuditService(LearnerDbContext db)
{
    private const int MaxChangesInResponse = 600;
    private const int MaxMergesInResponse = 400;
    private static readonly string[] MasteryOrder = ["new", "learning", "reviewing", "mastered"];
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    // Word lists keep apostrophes and accents readable instead of numeric escapes.
    private static readonly JsonSerializerOptions ListJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly System.Text.RegularExpressions.Regex NamesAmericanUsage = new(
        @"\b(American|North American|U\.?S\.?A?)\b", System.Text.RegularExpressions.RegexOptions.Compiled);

    public async Task<RecallAuditReport> RunAsync(
        bool apply, string adminId, string adminName, CancellationToken ct, IReadOnlyList<RecallAuditPair>? mergePairs = null)
    {
        var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            var run = await ExecuteAsync(mergePairs ?? [], ct);
            // Nothing is committed unless every check passes: the transaction is rolled back when it is disposed.
            if (apply && !run.Verification.Passed)
                throw ApiException.Conflict("RECALL_AUDIT_NOT_CLEAN",
                    $"Nothing was changed because a check failed: {string.Join("; ", run.Verification.Failures.Take(10))}");
            if (apply)
            {
                db.AuditEvents.Add(new AuditEvent
                {
                    Id = $"AUD-{Guid.NewGuid():N}",
                    OccurredAt = DateTimeOffset.UtcNow,
                    ActorId = adminId,
                    ActorAuthAccountId = adminId,
                    ActorName = adminName,
                    Action = "Recalls canonical cleanup",
                    ResourceType = "VocabularyTerm",
                    ResourceId = "recalls-canonical-2026-11-09",
                    Details = JsonSerializer.Serialize(new { run.Summary, run.Verification, run.Sets, run.Merges, run.Changes }, JsonOptions),
                });
                await db.SaveChangesAsync(ct);
                if (tx is not null) await tx.CommitAsync(ct);
            }
            else if (tx is not null)
            {
                await tx.RollbackAsync(ct);
            }

            db.ChangeTracker.Clear();
            return new RecallAuditReport(
                DateTimeOffset.UtcNow,
                apply,
                run.Summary,
                run.Verification,
                run.Merges.Take(MaxMergesInResponse).ToList(),
                run.Changes.Take(MaxChangesInResponse).ToList(),
                run.Changes.Count,
                run.Merges.Count,
                run.Sets,
                run.Candidates);
        }
        finally
        {
            if (tx is not null) await tx.DisposeAsync();
        }
    }

    private sealed record Run(
        RecallAuditSummary Summary,
        RecallAuditVerification Verification,
        List<RecallAuditMerge> Merges,
        List<RecallAuditChange> Changes,
        List<RecallAuditSetCount> Sets,
        List<RecallAuditCandidate> Candidates);

    private sealed class Member
    {
        public required VocabularyTerm T { get; init; }
        public required Dictionary<string, int> Occ { get; init; }
        public required IReadOnlyList<string> Tokens { get; init; }
        public int Cards { get; set; }
        public int Bookmarks { get; set; }
        public int Mistakes { get; set; }
        public int Total => Occ.Values.Sum();
        public bool HasAudio => !string.IsNullOrWhiteSpace(T.AudioMediaAssetId) || !string.IsNullOrWhiteSpace(T.AudioUrl);
        public bool HasRealDefinition => !Blank(T.Definition);
        public int Progress => Cards + Bookmarks + Mistakes;
    }

    private async Task<Run> ExecuteAsync(IReadOnlyList<RecallAuditPair> mergePairs, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var changes = new List<RecallAuditChange>();
        var merges = new List<RecallAuditMerge>();

        void Log(string termId, string field, string? before, string? after, string reason)
        {
            if (string.Equals(before, after, StringComparison.Ordinal)) return;
            changes.Add(new RecallAuditChange(termId, field, Clip(before), Clip(after), reason));
        }

        // ── 1. Every live Recall word ──────────────────────────────────────
        var rows = await db.VocabularyTerms
            .Where(t => t.Status != "archived"
                        && t.RecallSetCodesJson != null && t.RecallSetCodesJson != "" && t.RecallSetCodesJson != "[]")
            .ToListAsync(ct);

        var members = rows.Select(t => new Member
        {
            T = t,
            Occ = EffectiveOccurrences(t),
            Tokens = RecallCanonicalSpelling.VariantTokens(t.Term),
        }).ToList();
        var frequencyBefore = rows.Sum(t => (long)t.ExamFrequencyCount);
        // Captured before anything changes: what learners see now, and every set's total occurrences.
        var wordsBefore = CountWords(members.Where(m => m.T.Status == "active").Select(m => m.Occ.Keys.AsEnumerable()));
        var occurrencesBefore = SumOccurrences(members.Select(m => m.Occ));

        var found = FindVariantPairs(members);
        var selected = new List<VariantPair>();
        foreach (var pair in mergePairs)
        {
            var match = found.FirstOrDefault(c =>
                (c.Keep.T.Id == pair.FirstId && c.Other.T.Id == pair.SecondId)
                || (c.Keep.T.Id == pair.SecondId && c.Other.T.Id == pair.FirstId));
            if (match is null)
                throw ApiException.Validation("RECALL_AUDIT_PAIR_INVALID",
                    $"The words {pair.FirstId} and {pair.SecondId} are not offered for merging. Run the audit again.");
            selected.Add(match);
        }

        // One merge group per set of entries joined by the same duplicate key or by a selected variant pair.
        var parent = members.ToDictionary(m => m.T.Id, m => m.T.Id, StringComparer.Ordinal);
        string Root(string id) => parent[id] == id ? id : parent[id] = Root(parent[id]);
        void Join(Member a, Member b) => parent[Root(a.T.Id)] = Root(b.T.Id);
        foreach (var same in members
                     .GroupBy(m => (Exam: Part(m.T.ExamTypeCode), Key: RecallCanonicalSpelling.DuplicateKey(m.T.Term)))
                     .Where(g => g.Key.Key.Length > 0))
            foreach (var m in same.Skip(1)) Join(m, same.First());
        foreach (var pair in selected) Join(pair.Keep, pair.Other);
        var variantRoots = selected.Select(p => Root(p.Keep.T.Id)).ToHashSet(StringComparer.Ordinal);
        var mergeGroups = members.GroupBy(m => Root(m.T.Id), StringComparer.Ordinal).Where(g => g.Count() > 1).ToList();

        // ── 2. Learner data of the words that will be merged ───────────────
        var mergeIds = mergeGroups.SelectMany(g => g.Select(m => m.T.Id)).ToList();
        var cards = new List<LearnerVocabulary>();
        var bookmarks = new List<RecallBookmark>();
        var mistakes = new List<RecallSpellingMistake>();
        var studiedTerms = new List<RecallStudiedTerm>();
        var places = new List<RecallStudyProgress>();
        if (mergeIds.Count > 0)
        {
            cards = await db.LearnerVocabularies.Where(c => mergeIds.Contains(c.TermId)).ToListAsync(ct);
            bookmarks = await db.RecallBookmarks.Where(b => mergeIds.Contains(b.VocabularyTermId)).ToListAsync(ct);
            mistakes = await db.RecallSpellingMistakes.Where(x => mergeIds.Contains(x.VocabularyTermId)).ToListAsync(ct);
            studiedTerms = await db.RecallStudiedTerms.Where(x => mergeIds.Contains(x.TermId)).ToListAsync(ct);
            places = await db.RecallStudyProgress
                .Where(p => mergeIds.Contains(p.LastTermId!) || mergeIds.Contains(p.BookmarkTermId!) || mergeIds.Contains(p.BookmarkPreviousTermId!))
                .ToListAsync(ct);
        }
        var byId = members.ToDictionary(m => m.T.Id, StringComparer.Ordinal);
        foreach (var c in cards) byId[c.TermId].Cards++;
        foreach (var b in bookmarks) byId[b.VocabularyTermId].Bookmarks++;
        foreach (var x in mistakes) byId[x.VocabularyTermId].Mistakes++;

        // ── 3. Merge duplicates ────────────────────────────────────────────
        var movedCards = 0; var movedBookmarks = 0; var movedMistakes = 0; var movedPlaces = 0;
        var spellingFixes = 0; var textFixes = 0; var invariantFixes = 0;
        var cardDeletes = new List<LearnerVocabulary>();
        var bookmarkDeletes = new List<RecallBookmark>();
        var mistakeDeletes = new List<RecallSpellingMistake>();
        var cardRepoints = new List<(LearnerVocabulary Card, string TermId)>();
        var bookmarkRepoints = new List<(RecallBookmark Row, string TermId)>();
        var mistakeRepoints = new List<(RecallSpellingMistake Row, string TermId)>();
        var studiedDeletes = new List<RecallStudiedTerm>();
        var studiedRepoints = new List<(RecallStudiedTerm Row, string TermId)>();
        var rowsMergedAway = 0;
        var mergedAway = new HashSet<string>(StringComparer.Ordinal);
        var audioLost = new List<string>();

        foreach (var g in mergeGroups)
        {
            var list = g.ToList();
            var variant = variantRoots.Contains(g.Key);
            var survivor = variant ? VariantSurvivor(list) : ByQuality(list).First();
            var losers = list.Where(m => !ReferenceEquals(m, survivor))
                .OrderByDescending(m => m.HasRealDefinition).ThenByDescending(m => m.HasAudio).ThenByDescending(m => m.Total)
                .ThenBy(m => m.T.Id, StringComparer.Ordinal)
                .ToList();

            var display = variant ? RecallCanonicalSpelling.Canonical(survivor.T.Term) : DisplayFor(list, survivor);
            var before = new RecallAuditMergeMember[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                var m = list[i];
                before[i] = new RecallAuditMergeMember(
                    m.T.Id, m.T.Term, m.T.ProfessionId, m.T.Status, m.T.ExamFrequencyCount,
                    OccurrenceText(m.Occ), m.Cards, m.Bookmarks, m.Mistakes, ReferenceEquals(m, survivor));
            }

            // Occurrence counts are ADDED TOGETHER per recall set.
            var summed = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var m in list)
                foreach (var (code, n) in m.Occ) summed[code] = summed.GetValueOrDefault(code) + n;

            var s = survivor.T;
            Log(s.Id, "Term", s.Term, display, RecallCanonicalSpelling.NeedsBritishFix(s.Term) ? "american_to_british" : "canonical_form");
            if (!string.Equals(s.Term, display, StringComparison.Ordinal)) spellingFixes++;
            var originalTerms = list.Select(m => m.T.Term).ToList();
            var americanSource = originalTerms.FirstOrDefault(RecallCanonicalSpelling.NeedsBritishFix);
            s.Term = display;
            if (Blank(s.AmericanSpelling) && americanSource is not null) s.AmericanSpelling = Clip(americanSource, 128);

            // Keep the best content: fill what the survivor lacks from the merged-away rows.
            foreach (var l in losers)
            {
                if (Blank(s.Definition) && !Blank(l.T.Definition)) { Log(s.Id, "Definition", s.Definition, l.T.Definition, "filled_from_merged"); s.Definition = l.T.Definition; }
                if (Blank(s.ExampleSentence) && !Blank(l.T.ExampleSentence)) { Log(s.Id, "ExampleSentence", s.ExampleSentence, l.T.ExampleSentence, "filled_from_merged"); s.ExampleSentence = l.T.ExampleSentence; }
                if (Blank(s.ContextNotes) && !Blank(l.T.ContextNotes)) s.ContextNotes = l.T.ContextNotes;
                if (Blank(s.IpaPronunciation) && !Blank(l.T.IpaPronunciation)) s.IpaPronunciation = l.T.IpaPronunciation;
                if (Blank(s.ImageUrl) && !Blank(l.T.ImageUrl)) s.ImageUrl = l.T.ImageUrl;
                if (IsPlaceholderCategory(s.Category) && !IsPlaceholderCategory(l.T.Category)) s.Category = l.T.Category;
                // Audio is never borrowed from another form of the word: it would pronounce the wrong spelling.
                var sameForm = !variant || string.Equals(RecallCanonicalSpelling.Canonical(l.T.Term), display, StringComparison.OrdinalIgnoreCase);
                if (sameForm && !survivor.HasAudio && l.HasAudio)
                {
                    s.AudioUrl = l.T.AudioUrl; s.AudioSlowUrl = l.T.AudioSlowUrl; s.AudioSentenceUrl = l.T.AudioSentenceUrl;
                    s.AudioMediaAssetId = l.T.AudioMediaAssetId; s.AudioProvider = l.T.AudioProvider; s.AudioVoice = l.T.AudioVoice;
                    s.AudioModelVariant = l.T.AudioModelVariant; s.AudioGeneratedAt = l.T.AudioGeneratedAt; s.AudioBatchId = l.T.AudioBatchId;
                    Log(s.Id, "Audio", null, l.T.AudioMediaAssetId ?? l.T.AudioUrl, "audio_kept_from_merged");
                }
            }

            if (!survivor.HasAudio && losers.Any(l => l.HasAudio)) audioLost.Add(display);

            s.SynonymsJson = UnionJson(list.Select(m => m.T.SynonymsJson));
            s.CollocationsJson = UnionJson(list.Select(m => m.T.CollocationsJson));
            s.RelatedTermsJson = UnionJson(list.Select(m => m.T.RelatedTermsJson));
            s.CommonMistakesJson = UnionJson(list.Select(m => m.T.CommonMistakesJson));
            s.SimilarSoundingJson = UnionJson(list.Select(m => m.T.SimilarSoundingJson));
            s.IsFreePreview = list.Any(m => m.T.IsFreePreview);
            s.IsCompoundWord = list.Any(m => m.T.IsCompoundWord);
            if (list.Any(m => m.T.Status == "active")) s.Status = "active";
            var professions = list.Select(m => m.T.ProfessionId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (professions.Count > 1) s.ProfessionId = null; // recalled across professions: a general word
            var provenance = MergeProvenance(survivor, losers);
            if (provenance.Length > 0) s.SourceProvenance = provenance;

            var oldOcc = OccurrenceText(survivor.Occ);
            ApplyOccurrences(s, summed);
            Log(s.Id, "ExamFrequencyCount", $"{survivor.Total} ({oldOcc})", $"{s.ExamFrequencyCount} ({OccurrenceText(summed)})", "frequencies_added");
            s.UpdatedAt = now;

            // Learner progress moves onto the survivor.
            var ids = list.Select(m => m.T.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var userGroup in cards.Where(c => ids.Contains(c.TermId)).GroupBy(c => c.UserId, StringComparer.Ordinal))
            {
                var userCards = userGroup.ToList();
                var lead = userCards
                    .OrderByDescending(c => Array.IndexOf(MasteryOrder, c.Mastery))
                    .ThenByDescending(c => c.ReviewCount)
                    .ThenByDescending(c => c.LastReviewedAt ?? DateTimeOffset.MinValue)
                    .First();
                var keep = userCards.FirstOrDefault(c => c.TermId == s.Id) ?? lead;
                if (userCards.Count > 1)
                {
                    keep.ReviewCount = userCards.Sum(c => c.ReviewCount);
                    keep.CorrectCount = userCards.Sum(c => c.CorrectCount);
                    keep.Mastery = lead.Mastery; keep.EaseFactor = lead.EaseFactor; keep.IntervalDays = lead.IntervalDays;
                    keep.NextReviewDate = lead.NextReviewDate; keep.LastErrorTypeCode = lead.LastErrorTypeCode ?? keep.LastErrorTypeCode;
                    keep.SourceRef = keep.SourceRef ?? lead.SourceRef;
                    keep.LastReviewedAt = userCards.Max(c => c.LastReviewedAt);
                    keep.AddedAt = userCards.Min(c => c.AddedAt);
                    var starred = userCards.FirstOrDefault(c => c.Starred);
                    keep.Starred = starred is not null; keep.StarReason = starred?.StarReason ?? keep.StarReason;
                    cardDeletes.AddRange(userCards.Where(c => !ReferenceEquals(c, keep)));
                }

                if (keep.TermId != s.Id) cardRepoints.Add((keep, s.Id));
                if (userCards.Count > 1 || keep.TermId != s.Id) movedCards++;
            }

            foreach (var userGroup in bookmarks.Where(b => ids.Contains(b.VocabularyTermId)).GroupBy(b => b.UserId, StringComparer.Ordinal))
            {
                var keep = userGroup.FirstOrDefault(b => b.VocabularyTermId == s.Id) ?? userGroup.OrderBy(b => b.CreatedAt).First();
                bookmarkDeletes.AddRange(userGroup.Where(b => !ReferenceEquals(b, keep)));
                if (keep.VocabularyTermId != s.Id) bookmarkRepoints.Add((keep, s.Id));
                if (userGroup.Count() > 1 || keep.VocabularyTermId != s.Id) movedBookmarks++;
            }

            foreach (var userGroup in mistakes.Where(x => ids.Contains(x.VocabularyTermId)).GroupBy(x => x.UserId, StringComparer.Ordinal))
            {
                var userMistakes = userGroup.ToList();
                var keep = userMistakes.FirstOrDefault(x => x.VocabularyTermId == s.Id) ?? userMistakes.OrderBy(x => x.CreatedAt).First();
                if (userMistakes.Count > 1)
                {
                    keep.WrongAttemptCount = userMistakes.Sum(x => x.WrongAttemptCount);
                    keep.LastWrongAt = userMistakes.Max(x => x.LastWrongAt);
                    keep.CreatedAt = userMistakes.Min(x => x.CreatedAt);
                    mistakeDeletes.AddRange(userMistakes.Where(x => !ReferenceEquals(x, keep)));
                }

                if (keep.VocabularyTermId != s.Id) mistakeRepoints.Add((keep, s.Id));
                if (userMistakes.Count > 1 || keep.VocabularyTermId != s.Id) movedMistakes++;
            }

            // Resume Learning: studied words (one per learner + set) and saved places follow the survivor.
            foreach (var userGroup in studiedTerms.Where(x => ids.Contains(x.TermId)).GroupBy(x => (x.UserId, x.SetCode)))
            {
                var userStudied = userGroup.ToList();
                var keep = userStudied.FirstOrDefault(x => x.TermId == s.Id) ?? userStudied.OrderBy(x => x.FirstStudiedAt).First();
                if (userStudied.Count > 1)
                {
                    keep.FirstStudiedAt = userStudied.Min(x => x.FirstStudiedAt);
                    studiedDeletes.AddRange(userStudied.Where(x => !ReferenceEquals(x, keep)));
                }

                if (keep.TermId != s.Id) studiedRepoints.Add((keep, s.Id));
            }

            foreach (var place in places)
            {
                var moved = false;
                // A bookmark may no longer take "its" studied mark back on Undo when the merge folds a real study of
                // the other form into that same mark.
                if (place.BookmarkAddedStudy && place.BookmarkTermId is { } bookmarked && ids.Contains(bookmarked)
                    && studiedTerms.Count(x => x.UserId == place.UserId && x.SetCode == place.SetCode && ids.Contains(x.TermId)) > 1)
                {
                    place.BookmarkAddedStudy = false;
                    moved = true;
                }

                if (place.LastTermId is { } lastId && lastId != s.Id && ids.Contains(lastId))
                {
                    place.LastTermId = s.Id; place.LastTermSortKey = display; moved = true;
                }

                if (place.BookmarkTermId is { } markId && markId != s.Id && ids.Contains(markId))
                {
                    place.BookmarkTermId = s.Id; moved = true;
                }

                if (place.BookmarkPreviousTermId is { } previousId && previousId != s.Id && ids.Contains(previousId))
                {
                    place.BookmarkPreviousTermId = s.Id; place.BookmarkPreviousSortKey = display; moved = true;
                }

                if (moved) { place.Version++; movedPlaces++; }
            }

            foreach (var l in losers)
            {
                var t = l.T;
                t.SourceProvenance = Clip($"merged-into:{s.Id}; {t.SourceProvenance}", 512);
                t.Status = "archived";
                t.RecallSetCodesJson = "[]";
                t.RecallSetOccurrencesJson = "{}";
                t.ExamFrequencyCount = 1;
                t.IsFreePreview = false;
                t.IsCompoundWord = false;
                t.UpdatedAt = now;
                mergedAway.Add(t.Id);
                rowsMergedAway++;
                Log(t.Id, "Status", "active/draft", "archived", $"merged_into:{s.Id}");
            }

            merges.Add(new RecallAuditMerge(
                RecallCanonicalSpelling.DuplicateKey(display), display, s.Id, before.ToList(), OccurrenceText(summed), s.ExamFrequencyCount));
        }

        // Learner rows: delete the extras first, then move what is left (unique (user, term) indexes).
        db.LearnerVocabularies.RemoveRange(cardDeletes);
        db.RecallBookmarks.RemoveRange(bookmarkDeletes);
        db.RecallSpellingMistakes.RemoveRange(mistakeDeletes);
        db.RecallStudiedTerms.RemoveRange(studiedDeletes);
        await db.SaveChangesAsync(ct);
        foreach (var (card, termId) in cardRepoints) card.TermId = termId;
        foreach (var (row, termId) in bookmarkRepoints) row.VocabularyTermId = termId;
        foreach (var (row, termId) in mistakeRepoints) row.VocabularyTermId = termId;
        foreach (var (row, termId) in studiedRepoints) row.TermId = termId;

        // ── 4. Every remaining live word: UK form, free text, frequency invariants ──
        var live = members.Where(m => !mergedAway.Contains(m.T.Id)).ToList();
        var mergeMembers = mergeGroups.SelectMany(g => g).ToHashSet();
        foreach (var m in live)
        {
            var t = m.T;
            var inMerge = mergeMembers.Contains(m);
            if (!inMerge)
            {
                var canonical = RecallCanonicalSpelling.Canonical(t.Term);
                if (!string.Equals(canonical, t.Term, StringComparison.Ordinal))
                {
                    var american = RecallCanonicalSpelling.NeedsBritishFix(t.Term);
                    Log(t.Id, "Term", t.Term, canonical, american ? "american_to_british" : "canonical_form");
                    if (american && Blank(t.AmericanSpelling)) t.AmericanSpelling = Clip(t.Term, 128);
                    t.Term = canonical;
                    t.UpdatedAt = now;
                    spellingFixes++;
                }

                if (OccurrencesNeedRepair(t, m.Occ))
                {
                    Log(t.Id, "ExamFrequencyCount", $"{t.ExamFrequencyCount} ({OccurrenceText(ParseMap(t.RecallSetOccurrencesJson))})", $"{m.Total} ({OccurrenceText(m.Occ)})", "frequency_invariant");
                    ApplyOccurrences(t, m.Occ);
                    t.UpdatedAt = now;
                    invariantFixes++;
                }
            }

            var changedText = false;
            changedText |= FoldText(t, "Definition", t.Definition, v => t.Definition = v, Log);
            changedText |= FoldText(t, "ExampleSentence", t.ExampleSentence, v => t.ExampleSentence = v, Log);
            changedText |= FoldText(t, "ContextNotes", t.ContextNotes, v => t.ContextNotes = v, Log);
            changedText |= FoldList(t, "SynonymsJson", t.SynonymsJson, v => t.SynonymsJson = v, Log, dropAmericanSelf: true);
            changedText |= FoldList(t, "CollocationsJson", t.CollocationsJson, v => t.CollocationsJson = v, Log, dropAmericanSelf: false);
            changedText |= FoldList(t, "RelatedTermsJson", t.RelatedTermsJson, v => t.RelatedTermsJson = v, Log, dropAmericanSelf: false);
            if (changedText) { t.UpdatedAt = now; textFixes++; }
        }

        await db.SaveChangesAsync(ct);

        // ── 5. Verification of the outcome ─────────────────────────────────
        var liveRows = live.Select(m => m.T).ToList();
        var occurrencesAfter = SumOccurrences(liveRows.Select(t => ParseMap(t.RecallSetOccurrencesJson)));
        // Read the merged rows afresh: a kept entry now carries the combined sets of every entry merged into it.
        var remainingVariants = FindVariantPairs(liveRows.Select(t => new Member
        {
            T = t,
            Occ = ParseMap(t.RecallSetOccurrencesJson),
            Tokens = RecallCanonicalSpelling.VariantTokens(t.Term),
        }).ToList()).Count(c => c.Recommended);
        var verification = await VerifyAsync(
            liveRows, mergedAway, occurrencesBefore, occurrencesAfter, remainingVariants, audioLost, ct);

        var candidates = found.Select(c => c.ToResponse(selected.Contains(c))).ToList();
        var frequencyAfter = liveRows.Sum(t => (long)t.ExamFrequencyCount);
        var summary = new RecallAuditSummary(
            RecallWordsScanned: rows.Count,
            RecallWordsLive: liveRows.Count,
            SpellingFixes: spellingFixes,
            DuplicateGroups: mergeGroups.Count,
            RowsMergedAway: rowsMergedAway,
            FrequencyTotalBefore: frequencyBefore,
            FrequencyTotalAfter: frequencyAfter,
            FrequencyInvariantFixes: invariantFixes,
            LearnerCardsMerged: movedCards,
            FavouritesMerged: movedBookmarks,
            ReviewMistakesMerged: movedMistakes,
            StudiedWordsMerged: studiedDeletes.Count + studiedRepoints.Count,
            SavedPlacesMoved: movedPlaces,
            FreeTextFixes: textFixes,
            VariantCandidates: candidates.Count);
        return new Run(
            summary, verification, merges.OrderByDescending(x => x.FrequencyAfter).ToList(), changes,
            BuildSetCounts(wordsBefore, occurrencesBefore, occurrencesAfter, liveRows), candidates);
    }

    // ── Same-word variants ─────────────────────────────────────────────────

    // Text and category are captured when the pair is found, so the report shows the words as they were.
    private sealed record VariantPair(
        Member Keep, Member Other, string KeepTerm, string OtherTerm, string KeepCategory, string OtherCategory,
        IReadOnlyList<string> SharedSets)
    {
        // The owner's rule (30 Nov 2026): the learner sees both in the same recall set and category.
        public bool Recommended => SharedSets.Count > 0 && string.Equals(KeepCategory, OtherCategory, StringComparison.Ordinal);

        public RecallAuditCandidate ToResponse(bool selected) => new(
            Keep.T.Id, KeepTerm, Keep.Total, KeepCategory, Other.T.Id, OtherTerm, Other.Total, OtherCategory,
            SharedSets, Recommended, selected);
    }

    private static List<VariantPair> FindVariantPairs(IReadOnlyList<Member> members)
    {
        var distinct = Tunables.RecallDistinctWordPairs.Value
            .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Split('=', 2, StringSplitOptions.TrimEntries))
            .Where(p => p.Length == 2)
            .Select(p => PairKey(p[0], p[1]))
            .ToHashSet(StringComparer.Ordinal);
        var found = new List<VariantPair>();
        // Variants share their first letter once a leading article is gone, so only those are compared.
        foreach (var block in members.Where(m => m.Tokens.Count > 0).GroupBy(m => (Part(m.T.ExamTypeCode), m.Tokens[0][0])))
        {
            var list = block.ToList();
            for (var i = 0; i < list.Count; i++)
            {
                for (var j = i + 1; j < list.Count; j++)
                {
                    var (a, b) = (list[i], list[j]);
                    if (!RecallCanonicalSpelling.IsSameWordVariant(a.Tokens, b.Tokens)) continue;
                    // Same duplicate key = a plain duplicate, merged without being asked for.
                    if (RecallCanonicalSpelling.DuplicateKey(a.T.Term) == RecallCanonicalSpelling.DuplicateKey(b.T.Term)) continue;
                    if (distinct.Contains(PairKey(a.T.Term, b.T.Term))) continue;
                    var keep = VariantSurvivor([a, b]);
                    var other = ReferenceEquals(keep, a) ? b : a;
                    found.Add(new VariantPair(
                        keep, other, keep.T.Term, other.T.Term, keep.T.Category, other.T.Category,
                        keep.Occ.Keys.Intersect(other.Occ.Keys, StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal).ToList()));
                }
            }
        }

        return found.OrderByDescending(c => c.Recommended).ThenBy(c => c.KeepTerm, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string PairKey(string first, string second)
    {
        var a = RecallCanonicalSpelling.Canonical(first).ToLowerInvariant();
        var b = RecallCanonicalSpelling.Canonical(second).ToLowerInvariant();
        return string.CompareOrdinal(a, b) <= 0 ? $"{a}={b}" : $"{b}={a}";
    }

    // The form recalled most often wins; a tie keeps the singular, then the form without an article or brackets.
    // A form learners cannot see yet (a draft) never replaces one they can.
    private static Member VariantSurvivor(IReadOnlyList<Member> list)
    {
        var pool = list.Any(m => m.T.Status == "active") ? list.Where(m => m.T.Status == "active") : list;
        var forms = pool
            .GroupBy(m => RecallCanonicalSpelling.Canonical(m.T.Term).ToLowerInvariant(), StringComparer.Ordinal)
            .ToList();
        var top = forms.Max(f => f.Sum(m => m.Total));
        var tied = forms.Where(f => f.Sum(m => m.Total) == top).ToList();
        var winner = tied
            .OrderBy(f => tied.Any(o => o.Key != f.Key && RecallCanonicalSpelling.IsPluralOf(o.Key, f.Key)) ? 1 : 0)
            .ThenBy(f => StartsWithArticle(f.Key) ? 1 : 0)
            .ThenBy(f => f.Key.Contains('(') ? 1 : 0)
            .ThenBy(f => f.Key, StringComparer.Ordinal)
            .First();
        return ByQuality(winner).First();
    }

    private static bool StartsWithArticle(string term)
        => term.StartsWith("a ", StringComparison.Ordinal) || term.StartsWith("an ", StringComparison.Ordinal)
           || term.StartsWith("the ", StringComparison.Ordinal);

    private static IOrderedEnumerable<Member> ByQuality(IEnumerable<Member> list) => list
        .OrderByDescending(m => m.T.Status == "active")
        .ThenByDescending(m => m.HasRealDefinition)
        .ThenByDescending(m => m.HasAudio)
        .ThenByDescending(m => m.Progress)
        .ThenByDescending(m => m.Total)
        .ThenByDescending(m => string.Equals(m.T.Term, RecallCanonicalSpelling.Canonical(m.T.Term), StringComparison.Ordinal))
        .ThenBy(m => m.T.CreatedAt)
        .ThenBy(m => m.T.Id, StringComparer.Ordinal);

    // ── Counts for the report ──────────────────────────────────────────────

    private const string AllSetsCode = "all";

    private static Dictionary<string, int> CountWords(IEnumerable<IEnumerable<string>> setsPerWord)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal) { [AllSetsCode] = 0 };
        foreach (var codes in setsPerWord)
        {
            counts[AllSetsCode]++;
            foreach (var code in codes) counts[code] = counts.GetValueOrDefault(code) + 1;
        }

        return counts;
    }

    private static Dictionary<string, long> SumOccurrences(IEnumerable<Dictionary<string, int>> maps)
    {
        var sums = new Dictionary<string, long>(StringComparer.Ordinal) { [AllSetsCode] = 0 };
        foreach (var map in maps)
        {
            foreach (var (code, n) in map)
            {
                sums[code] = sums.GetValueOrDefault(code) + n;
                sums[AllSetsCode] += n;
            }
        }

        return sums;
    }

    private static List<RecallAuditSetCount> BuildSetCounts(
        Dictionary<string, int> wordsBefore, Dictionary<string, long> occurrencesBefore,
        Dictionary<string, long> occurrencesAfter, List<VocabularyTerm> live)
    {
        var active = live.Where(t => t.Status == "active")
            .Select(t => (Codes: ParseCodes(t.RecallSetCodesJson), Lists: RecallWordTags.Of(t.Term, t.IsCompoundWord)))
            .ToList();
        return wordsBefore.Keys.Union(occurrencesBefore.Keys, StringComparer.Ordinal)
            .OrderBy(code => code == AllSetsCode ? 0 : 1).ThenByDescending(code => code, StringComparer.Ordinal)
            .Select(code =>
            {
                var inSet = active.Where(w => code == AllSetsCode || w.Codes.Contains(code)).ToList();
                return new RecallAuditSetCount(
                    code,
                    wordsBefore.GetValueOrDefault(code),
                    inSet.Count,
                    occurrencesBefore.GetValueOrDefault(code),
                    occurrencesAfter.GetValueOrDefault(code),
                    inSet.Count(w => w.Lists.Contains(RecallWordTags.Compound)),
                    inSet.Count(w => w.Lists.Contains(RecallWordTags.Hyphenated)));
            })
            .ToList();
    }

    // ── Verification ───────────────────────────────────────────────────────

    private async Task<RecallAuditVerification> VerifyAsync(
        List<VocabularyTerm> live, HashSet<string> mergedAway, Dictionary<string, long> occurrencesBefore,
        Dictionary<string, long> occurrencesAfter, int remainingVariants, List<string> audioLost, CancellationToken ct)
    {
        var failures = audioLost.Select(term => $"kept_word_without_audio: {term}").ToList();
        var remainingDuplicateGroups = live
            .GroupBy(t => (Part(t.ExamTypeCode), RecallCanonicalSpelling.DuplicateKey(t.Term)))
            .Count(g => g.Key.Item2.Length > 0 && g.Count() > 1);
        var americanLeft = live.Where(t => RecallCanonicalSpelling.NeedsBritishFix(t.Term)).ToList();
        foreach (var t in americanLeft.Take(10)) failures.Add($"american_spelling_left: {t.Term}");

        var gradingOk = 0; var gradingBad = 0;
        foreach (var t in live)
        {
            var ok = RecallCanonicalSpelling.Matches(t.Term, t.Term);
            // Any keyboard hyphen glyph must be accepted; the American form of a word must not be.
            if (t.Term.Contains('-')) ok &= RecallCanonicalSpelling.Matches(t.Term, t.Term.Replace('-', '–'));
            if (!Blank(t.AmericanSpelling) && RecallCanonicalSpelling.NeedsBritishFix(t.AmericanSpelling)
                && RecallCanonicalSpelling.Matches(t.Term, t.AmericanSpelling)) ok = false;
            if (ok) gradingOk++;
            else { gradingBad++; if (failures.Count < 25) failures.Add($"grading_rule_failed: {t.Term}"); }
        }

        var invariantBroken = live.Count(t =>
        {
            var map = ParseMap(t.RecallSetOccurrencesJson);
            var codes = ParseCodes(t.RecallSetCodesJson).OrderBy(c => c, StringComparer.Ordinal).ToList();
            return map.Values.Sum() != t.ExamFrequencyCount
                   || !map.Keys.OrderBy(c => c, StringComparer.Ordinal).SequenceEqual(codes, StringComparer.Ordinal);
        });
        if (invariantBroken > 0) failures.Add($"frequency_invariant_broken: {invariantBroken} word(s)");

        var mergedList = mergedAway.ToList();
        var orphanProgress = mergedList.Count == 0
            ? 0
            : await db.LearnerVocabularies.CountAsync(c => mergedList.Contains(c.TermId), ct)
              + await db.RecallBookmarks.CountAsync(b => mergedList.Contains(b.VocabularyTermId), ct)
              + await db.RecallSpellingMistakes.CountAsync(x => mergedList.Contains(x.VocabularyTermId), ct)
              + await db.RecallStudiedTerms.CountAsync(x => mergedList.Contains(x.TermId), ct)
              + await db.RecallStudyProgress.CountAsync(p => mergedList.Contains(p.LastTermId!) || mergedList.Contains(p.BookmarkTermId!), ct);
        if (orphanProgress > 0) failures.Add($"progress_left_on_merged_rows: {orphanProgress}");
        if (remainingDuplicateGroups > 0) failures.Add($"duplicate_groups_remaining: {remainingDuplicateGroups}");
        // Merging moves occurrences, never adds or drops one: every set's total must be unchanged.
        foreach (var code in occurrencesBefore.Keys.Union(occurrencesAfter.Keys, StringComparer.Ordinal))
        {
            var (was, now) = (occurrencesBefore.GetValueOrDefault(code), occurrencesAfter.GetValueOrDefault(code));
            if (was != now) failures.Add($"set_frequency_changed: {code} {was} -> {now}");
        }

        var approved = RecallCanonicalSpelling.ApprovedDisplayForms
            .Select(form => new RecallAuditApprovedForm(form, live.Count(t => string.Equals(t.Term, form, StringComparison.Ordinal))))
            .ToList();

        return new RecallAuditVerification(
            Passed: failures.Count == 0,
            RemainingDuplicateGroups: remainingDuplicateGroups,
            AmericanSpellingsRemaining: americanLeft.Count,
            GradingRuleChecked: gradingOk + gradingBad,
            GradingRuleFailed: gradingBad,
            FrequencyInvariantBroken: invariantBroken,
            ProgressLeftOnMergedRows: orphanProgress,
            RecommendedVariantsRemaining: remainingVariants,
            ApprovedForms: approved,
            Failures: failures);
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    // Most-recalled form wins (case differences never outvote a hyphen/space difference); the letter case
    // comes from the surviving entry, else from the most-recalled member of the winning form.
    private static string DisplayFor(List<Member> list, Member survivor)
    {
        var best = list.GroupBy(m => RecallCanonicalSpelling.Canonical(m.T.Term).ToLowerInvariant(), StringComparer.Ordinal)
            .OrderByDescending(x => x.Sum(m => m.Total))
            .ThenByDescending(x => x.Any(m => ReferenceEquals(m, survivor)))
            .ThenBy(x => x.Key, StringComparer.Ordinal)
            .First();
        var pick = best.FirstOrDefault(m => ReferenceEquals(m, survivor))
                   ?? best.OrderByDescending(m => m.Total).ThenBy(m => m.T.Id, StringComparer.Ordinal).First();
        return RecallCanonicalSpelling.Canonical(pick.T.Term);
    }

    private static bool FoldText(VocabularyTerm t, string field, string? value, Action<string> set, Action<string, string, string?, string?, string> log)
    {
        if (string.IsNullOrEmpty(value) || NamesAmericanUsage.IsMatch(value)) return false; // "the US spelling is ..." stays true
        var folded = RecallCanonicalSpelling.ToBritish(value, skipMidSentenceCapitals: true);
        if (string.Equals(folded, value, StringComparison.Ordinal)) return false;
        log(t.Id, field, value, folded, "american_to_british_text");
        set(folded);
        return true;
    }

    private static bool FoldList(VocabularyTerm t, string field, string json, Action<string> set, Action<string, string, string?, string?, string> log, bool dropAmericanSelf)
    {
        var items = ParseList(json);
        if (items.Count == 0) return false;
        var ownKey = RecallCanonicalSpelling.DuplicateKey(t.Term);
        var folded = new List<string>();
        foreach (var item in items)
        {
            var british = RecallCanonicalSpelling.ToBritish(item, skipMidSentenceCapitals: false);
            // A synonym that is only the American spelling of the word itself is not a synonym, so it leaves the list.
            // (An entry that already equals the word, e.g. a collocation, is left alone.)
            if (dropAmericanSelf && !string.Equals(british, item, StringComparison.Ordinal)
                && RecallCanonicalSpelling.DuplicateKey(british) == ownKey) continue;
            folded.Add(british);
        }

        folded = folded.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var next = JsonSerializer.Serialize(folded, ListJson);
        if (string.Equals(next, JsonSerializer.Serialize(items, ListJson), StringComparison.Ordinal)) return false;
        log(t.Id, field, json, next, "american_to_british_list");
        set(next);
        return true;
    }

    /// <summary>Map as stored, else rebuilt from the codes (legacy rows): the stored count is preserved.</summary>
    private static Dictionary<string, int> EffectiveOccurrences(VocabularyTerm t)
    {
        var map = ParseMap(t.RecallSetOccurrencesJson);
        var codes = ParseCodes(t.RecallSetCodesJson);
        if (map.Count == 0)
        {
            var ordered = codes.OrderBy(c => c, StringComparer.Ordinal).ToList();
            var first = true;
            foreach (var code in ordered)
            {
                map[code] = first ? Math.Max(1, t.ExamFrequencyCount - (ordered.Count - 1)) : 1;
                first = false;
            }
        }
        else
        {
            foreach (var code in codes) if (!map.ContainsKey(code)) map[code] = 1;
        }

        return map.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
    }

    private static bool OccurrencesNeedRepair(VocabularyTerm t, Dictionary<string, int> effective)
    {
        var stored = ParseMap(t.RecallSetOccurrencesJson);
        var codes = ParseCodes(t.RecallSetCodesJson).OrderBy(c => c, StringComparer.Ordinal).ToList();
        return t.ExamFrequencyCount != effective.Values.Sum()
               || stored.Count != effective.Count
               || effective.Any(kv => stored.GetValueOrDefault(kv.Key) != kv.Value)
               || !effective.Keys.OrderBy(c => c, StringComparer.Ordinal).SequenceEqual(codes, StringComparer.Ordinal);
    }

    private static void ApplyOccurrences(VocabularyTerm t, Dictionary<string, int> map)
    {
        var clean = map.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        t.RecallSetOccurrencesJson = JsonSerializer.Serialize(clean);
        t.RecallSetCodesJson = JsonSerializer.Serialize(clean.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
        t.ExamFrequencyCount = Math.Max(1, clean.Values.Sum());
    }

    private static Dictionary<string, int> ParseMap(string? json)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json) || json == "{}") return map;
        try
        {
            foreach (var (k, v) in JsonSerializer.Deserialize<Dictionary<string, int>>(json) ?? new Dictionary<string, int>())
                if (!string.IsNullOrWhiteSpace(k)) map[k.Trim().ToLowerInvariant()] = map.GetValueOrDefault(k.Trim().ToLowerInvariant()) + v;
        }
        catch (JsonException) { /* malformed legacy JSON: rebuilt from the codes */ }
        return map;
    }

    private static List<string> ParseCodes(string? json)
    {
        try { return (JsonSerializer.Deserialize<List<string>>(json ?? "[]") ?? []).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim().ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToList(); }
        catch (JsonException) { return []; }
    }

    private static List<string> ParseList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json == "[]") return [];
        try { return (JsonSerializer.Deserialize<List<string>>(json) ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).ToList(); }
        catch (JsonException) { return []; }
    }

    private static string UnionJson(IEnumerable<string?> jsons)
        => JsonSerializer.Serialize(jsons.SelectMany(ParseList)
            .Select(s => RecallCanonicalSpelling.ToBritish(s, skipMidSentenceCapitals: false))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList(), ListJson);

    private static string MergeProvenance(Member survivor, List<Member> losers)
    {
        var tokens = new[] { survivor }.Concat(losers).Select(m => m.T.SourceProvenance?.Trim())
            .Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.Ordinal).ToList();
        var joined = string.Join("; ", tokens);
        return joined.Length <= 512
            ? joined
            : Clip($"{tokens.FirstOrDefault()}; +{tokens.Count - 1} merged source(s), full list in the audit log", 512)!;
    }

    private static string OccurrenceText(Dictionary<string, int> map)
        => map.Count == 0 ? "none" : string.Join(", ", map.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}:{kv.Value}"));

    private static bool Blank(string? s) => string.IsNullOrWhiteSpace(s) || s.StartsWith("(pending", StringComparison.OrdinalIgnoreCase);
    private static bool IsPlaceholderCategory(string? c) => string.IsNullOrWhiteSpace(c) || c is "recall_term" or "recall-term" or "general";
    private static string Part(string? v) => string.IsNullOrWhiteSpace(v) ? string.Empty : v.Trim().ToLowerInvariant();
    private static string? Clip(string? s, int max = 300) => s is null || s.Length <= max ? s : s[..max];
}

// ── DTOs ────────────────────────────────────────────────────────────────────

public sealed record RecallAuditReport(
    DateTimeOffset GeneratedAt,
    bool Applied,
    RecallAuditSummary Summary,
    RecallAuditVerification Verification,
    IReadOnlyList<RecallAuditMerge> Merges,
    IReadOnlyList<RecallAuditChange> Changes,
    int TotalChanges,
    int TotalMerges,
    IReadOnlyList<RecallAuditSetCount> Sets,
    IReadOnlyList<RecallAuditCandidate> Candidates);

/// <summary>Variant pairs the admin chose to merge. Only pairs the audit itself offers are accepted.</summary>
public sealed record RecallAuditRequest(IReadOnlyList<RecallAuditPair>? MergePairs);

public sealed record RecallAuditPair(string FirstId, string SecondId);

/// <summary>Active words and total occurrences of one recall set ("all" = whole bank), before and after.</summary>
public sealed record RecallAuditSetCount(
    string Code,
    int WordsBefore,
    int WordsAfter,
    long OccurrencesBefore,
    long OccurrencesAfter,
    int CompoundWords,
    int HyphenatedWords);

/// <summary>Two entries that are one word in another form. "Keep" is the form that would survive a merge.</summary>
public sealed record RecallAuditCandidate(
    string KeepId,
    string KeepTerm,
    int KeepFrequency,
    string KeepCategory,
    string OtherId,
    string OtherTerm,
    int OtherFrequency,
    string OtherCategory,
    IReadOnlyList<string> SharedSets,
    bool Recommended,
    bool Selected);

public sealed record RecallAuditSummary(
    int RecallWordsScanned,
    int RecallWordsLive,
    int SpellingFixes,
    int DuplicateGroups,
    int RowsMergedAway,
    long FrequencyTotalBefore,
    long FrequencyTotalAfter,
    int FrequencyInvariantFixes,
    int LearnerCardsMerged,
    int FavouritesMerged,
    int ReviewMistakesMerged,
    int StudiedWordsMerged,
    int SavedPlacesMoved,
    int FreeTextFixes,
    int VariantCandidates);

public sealed record RecallAuditVerification(
    bool Passed,
    int RemainingDuplicateGroups,
    int AmericanSpellingsRemaining,
    int GradingRuleChecked,
    int GradingRuleFailed,
    int FrequencyInvariantBroken,
    int ProgressLeftOnMergedRows,
    int RecommendedVariantsRemaining,
    IReadOnlyList<RecallAuditApprovedForm> ApprovedForms,
    IReadOnlyList<string> Failures);

public sealed record RecallAuditApprovedForm(string Form, int LiveWords);

public sealed record RecallAuditMerge(
    string Key,
    string CanonicalTerm,
    string SurvivorId,
    IReadOnlyList<RecallAuditMergeMember> Members,
    string OccurrencesAfter,
    int FrequencyAfter);

public sealed record RecallAuditMergeMember(
    string TermId,
    string Term,
    string? ProfessionId,
    string Status,
    int FrequencyBefore,
    string OccurrencesBefore,
    int LearnerCards,
    int Favourites,
    int ReviewMistakes,
    bool IsSurvivor);

public sealed record RecallAuditChange(string TermId, string Field, string? Before, string? After, string Reason);
