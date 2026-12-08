using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;

namespace OetLearner.Api.Services.Performance;

/// <summary>
/// Read-only audit of credits behind blank Reading and Listening papers (management review 8 Dec 2026, Study Plan decision 5:
/// "audit and correct any wrongly consumed credits"). It writes nothing and refunds nothing.
///
/// How a paper is charged: a learner's first start of a paper debits ONE objective-practice credit for that paper
/// (<see cref="CreditGateExtensions.ObjectivePaperReference"/>, idempotent), and every later attempt on the same paper is free.
/// So a blank paper never cost a second credit, and the learner can retake that paper with no new charge. Refunding the debit
/// would credit the learner twice (once as a balance, once as the free retake): the owner chose not to refund (8 Dec 2026) and to
/// stop blank papers counting toward the per-paper attempt limit instead (<see cref="BlankPapers"/>). This report shows the
/// scale and lists the learner-paper pairs whose only use of a paid paper credit so far is a blank submission, so Support can
/// point them to the free retake.
/// </summary>
public static class BlankPaperCreditAudit
{
    private const int MaxRows = 500;

    public static async Task<object> RunAsync(LearnerDbContext db, CancellationToken ct)
    {
        var reading = await db.ReadingAttempts.AsNoTracking()
            .Where(BlankPapers.ReadingSubmittedBlank)
            .Select(a => new BlankRow(a.Id, a.UserId, a.PaperId, a.SubmittedAt))
            .ToListAsync(ct);
        var listening = await db.ListeningAttempts.AsNoTracking()
            .Where(BlankPapers.ListeningSubmittedBlank)
            .Select(a => new BlankRow(a.Id, a.UserId, a.PaperId, a.SubmittedAt))
            .ToListAsync(ct);

        var readingRealPairs = new HashSet<(string, string)>();
        foreach (var chunk in reading.Select(r => r.UserId).Distinct().Chunk(500))
        {
            foreach (var r in await db.ReadingAttempts.AsNoTracking()
                         .Where(a => chunk.Contains(a.UserId) && a.Status == ReadingAttemptStatus.Submitted)
                         .Where(BlankPapers.ReadingNotSubmittedBlank)
                         .Select(a => new { a.UserId, a.PaperId })
                         .Distinct()
                         .ToListAsync(ct))
            {
                readingRealPairs.Add((r.UserId, r.PaperId));
            }
        }
        var listeningRealPairs = new HashSet<(string, string)>();
        foreach (var chunk in listening.Select(r => r.UserId).Distinct().Chunk(500))
        {
            foreach (var r in await db.ListeningAttempts.AsNoTracking()
                         .Where(a => chunk.Contains(a.UserId) && a.Status == ListeningAttemptStatus.Submitted)
                         .Where(BlankPapers.ListeningNotSubmittedBlank)
                         .Select(a => new { a.UserId, a.PaperId })
                         .Distinct()
                         .ToListAsync(ct))
            {
                listeningRealPairs.Add((r.UserId, r.PaperId));
            }
        }

        // Listening keys a promotional unit to the attempt itself, so its funding is known per attempt.
        var listeningIds = listening.Select(r => r.AttemptId).ToList();
        var listeningPromo = new HashSet<string>(StringComparer.Ordinal);
        foreach (var chunk in listeningIds.Chunk(500))
        {
            listeningPromo.UnionWith(await db.FreePracticeUsages.AsNoTracking()
                .Where(u => chunk.Contains(u.AttemptKey)
                    && u.FundingSource == FreePracticeFunding.Promo
                    && u.Outcome == FreePracticeOutcomes.Committed)
                .Select(u => u.AttemptKey)
                .ToListAsync(ct));
        }

        var readingSummary = await SummariseAsync(db, "reading", reading, readingRealPairs, ct);
        var listeningSummary = await SummariseAsync(db, "listening", listening, listeningRealPairs, ct);

        var paperIds = readingSummary.CreditOnlyOnBlank.Concat(listeningSummary.CreditOnlyOnBlank).Select(p => p.PaperId).Distinct().ToList();
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var chunk in paperIds.Chunk(500))
        {
            foreach (var p in await db.ContentPapers.AsNoTracking().Where(p => chunk.Contains(p.Id)).Select(p => new { p.Id, p.Title }).ToListAsync(ct))
            {
                titles[p.Id] = p.Title;
            }
        }

        var rows = readingSummary.CreditOnlyOnBlank.Select(p => (Subtest: "reading", Pair: p))
            .Concat(listeningSummary.CreditOnlyOnBlank.Select(p => (Subtest: "listening", Pair: p)))
            .OrderByDescending(x => x.Pair.LastBlankAt)
            .Take(MaxRows)
            .Select(x => new
            {
                subtest = x.Subtest,
                userId = x.Pair.UserId,
                paperId = x.Pair.PaperId,
                paperTitle = titles.GetValueOrDefault(x.Pair.PaperId) ?? x.Pair.PaperId,
                blankAttempts = x.Pair.BlankAttempts,
                lastBlankAt = x.Pair.LastBlankAt,
            })
            .ToList();

        return new
        {
            generatedAt = DateTimeOffset.UtcNow,
            blankPapersCountTowardLimits = !BlankPapers.ExcludedFromLimits,
            subtests = new object[]
            {
                readingSummary.ToDto(null),
                listeningSummary.ToDto(listening.Count(r => listeningPromo.Contains(r.AttemptId))),
            },
            creditOnlyOnBlank = rows,
            creditOnlyOnBlankTotal = readingSummary.CreditOnlyOnBlank.Count + listeningSummary.CreditOnlyOnBlank.Count,
            notes = new[]
            {
                "A paper is charged once per learner, at its first start: a blank paper never cost a second credit.",
                "Every later attempt on the same paper is free, so a learner listed below can retake that paper with no new charge.",
                "No refunds are made: a refund would credit the learner twice (balance plus the free retake). Owner decision, 8 Dec 2026.",
                "Blank papers no longer count toward the per-paper attempt limit or any score while the admin switch 'performance.count_blank_papers' is off (the default).",
            },
        };
    }

    private sealed record BlankRow(string AttemptId, string UserId, string PaperId, DateTimeOffset? SubmittedAt);

    private sealed record PairRow(string UserId, string PaperId, int BlankAttempts, DateTimeOffset? LastBlankAt);

    private sealed record SubtestSummary(
        string Subtest, int BlankAttempts, int Learners, int Pairs, int PairsWithPaidCredit, int PaidCreditLaterUsedForRealAttempt,
        List<PairRow> CreditOnlyOnBlank)
    {
        public object ToDto(int? fundedByFreePractice) => new
        {
            subtest = Subtest,
            blankAttempts = BlankAttempts,
            learners = Learners,
            learnerPaperPairs = Pairs,
            pairsWithPaidPaperCredit = PairsWithPaidCredit,
            paidCreditLaterUsedForRealAttempt = PaidCreditLaterUsedForRealAttempt,
            paidCreditUsedOnlyOnBlank = CreditOnlyOnBlank.Count,
            blankAttemptsFundedByFreePracticeUnit = fundedByFreePractice,
        };
    }

    private static async Task<SubtestSummary> SummariseAsync(
        LearnerDbContext db, string subtest, List<BlankRow> blanks, HashSet<(string, string)> realPairs, CancellationToken ct)
    {
        var pairs = blanks
            .GroupBy(b => (b.UserId, b.PaperId))
            .Select(g => new PairRow(g.Key.UserId, g.Key.PaperId, g.Count(), g.Max(b => b.SubmittedAt)))
            .ToList();

        var references = pairs.ToDictionary(p => CreditGateExtensions.ObjectivePaperReference(subtest, p.UserId, p.PaperId), p => p, StringComparer.Ordinal);
        var paid = new HashSet<string>(StringComparer.Ordinal);
        foreach (var chunk in references.Keys.Chunk(500))
        {
            paid.UnionWith(await db.AiPackageCreditTransactions.AsNoTracking()
                .Where(t => t.Reason == AiPackageCreditReason.ObjectivePracticeDeduct && t.ReferenceId != null && chunk.Contains(t.ReferenceId))
                .Select(t => t.ReferenceId!)
                .ToListAsync(ct));
        }

        var paidPairs = references.Where(kv => paid.Contains(kv.Key)).Select(kv => kv.Value).ToList();
        var laterReal = paidPairs.Count(p => realPairs.Contains((p.UserId, p.PaperId)));
        var onlyBlank = paidPairs.Where(p => !realPairs.Contains((p.UserId, p.PaperId))).ToList();

        return new SubtestSummary(
            subtest,
            blanks.Count,
            blanks.Select(b => b.UserId).Distinct().Count(),
            pairs.Count,
            paidPairs.Count,
            laterReal,
            onlyBlank);
    }
}
