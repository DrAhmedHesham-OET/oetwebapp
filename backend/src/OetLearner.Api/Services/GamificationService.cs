using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services;

public class GamificationService(LearnerDbContext db)
{
    // ── XP ──────────────────────────────────────────────────────────────

    public async Task<object> GetXpAsync(string userId, CancellationToken ct)
    {
        var xp = await EnsureXpAsync(userId, ct);
        var readingTotal = await GetReadingTotalXpAsync(userId, ct);
        var mergedTotal = xp.TotalXP + readingTotal;
        return MapXp(xp, mergedTotal, ComputeLevel(mergedTotal));
    }

    public async Task<object> AwardXpAsync(string userId, int amount, string reason, CancellationToken ct)
    {
        if (amount <= 0) throw ApiException.Validation("INVALID_XP_AMOUNT", "XP amount must be positive.");

        var xp = await EnsureXpAsync(userId, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // Reset weekly/monthly buckets if periods have rolled over
        if (xp.WeekStartDate < today.AddDays(-(int)today.DayOfWeek))
        {
            xp.WeeklyXP = 0;
            xp.WeekStartDate = today.AddDays(-(int)today.DayOfWeek);
        }
        if (xp.MonthStartDate.Month != today.Month || xp.MonthStartDate.Year != today.Year)
        {
            xp.MonthlyXP = 0;
            xp.MonthStartDate = new DateOnly(today.Year, today.Month, 1);
        }

        xp.TotalXP += amount;
        xp.WeeklyXP += amount;
        xp.MonthlyXP += amount;
        xp.Level = ComputeLevel(xp.TotalXP);

        await db.SaveChangesAsync(ct);

        // This used to queue a JobType.AchievementCheck row here (one per XP award,
        // i.e. one per answered Reading question) and save a second time. No handler
        // ever existed for it, so each row was claimed, run as a silent no-op and
        // completed: pure queue and write load. Achievements are evaluated inline by
        // CheckAndAwardAchievementsAsync.

        return new { awarded = amount, reason, xp = MapXp(xp) };
    }

    // ── Streaks ──────────────────────────────────────────────────────────

    public async Task<object> GetStreakAsync(string userId, CancellationToken ct)
    {
        var streak = await EnsureStreakAsync(userId, ct);
        var reading = await GetLatestStreakRecordAsync(userId, ct);
        var engagement = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.CurrentStreak, u.LongestStreak, u.LastPracticeDate })
            .SingleOrDefaultAsync(ct);

        var mergedCurrent = Math.Max(streak.CurrentStreak, Math.Max(reading?.CurrentStreak ?? 0, engagement?.CurrentStreak ?? 0));
        var mergedLongest = Math.Max(streak.LongestStreak, Math.Max(reading?.LongestStreak ?? 0, engagement?.LongestStreak ?? 0));

        var lastActive = streak.LastActiveDate;
        if (reading is not null && reading.HasActivity && reading.Date > lastActive)
            lastActive = reading.Date;
        if (engagement?.LastPracticeDate is { } lastPractice)
        {
            var practiceDate = DateOnly.FromDateTime(lastPractice.UtcDateTime);
            if (practiceDate > lastActive) lastActive = practiceDate;
        }

        return MapStreak(streak, mergedCurrent, mergedLongest, lastActive);
    }

    public async Task<object> RecordActivityAsync(string userId, CancellationToken ct)
    {
        var streak = await EnsureStreakAsync(userId, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var yesterday = today.AddDays(-1);

        if (streak.LastActiveDate == today)
            return new { updated = false, streak = MapStreak(streak) };

        if (streak.LastActiveDate == yesterday)
        {
            streak.CurrentStreak++;
        }
        else if (streak.LastActiveDate < yesterday)
        {
            // Streak broken — check freeze
            if (streak.StreakFreezeCount > streak.StreakFreezeUsedCount && streak.LastActiveDate == today.AddDays(-2))
            {
                streak.StreakFreezeUsedCount++;
                streak.LastFreezeUsedDate = today;
                streak.CurrentStreak++;
            }
            else
            {
                streak.CurrentStreak = 1;
            }
        }

        if (streak.CurrentStreak > streak.LongestStreak)
            streak.LongestStreak = streak.CurrentStreak;

        streak.LastActiveDate = today;
        await db.SaveChangesAsync(ct);

        return new { updated = true, streak = MapStreak(streak) };
    }

    // ── Achievements ────────────────────────────────────────────────────

    public async Task<object> GetAchievementsAsync(string userId, CancellationToken ct)
    {
        var all = await db.Achievements.Where(a => a.Status == "active")
            .OrderBy(a => a.SortOrder).ToListAsync(ct);

        var unlocked = await db.LearnerAchievements
            .Where(la => la.UserId == userId)
            .ToDictionaryAsync(la => la.AchievementId, ct);

        return all.Select(a => new
        {
            id = a.Id,
            code = a.Code,
            label = a.Label,
            description = a.Description,
            category = a.Category,
            iconUrl = a.IconUrl,
            xpReward = a.XPReward,
            sortOrder = a.SortOrder,
            unlocked = unlocked.TryGetValue(a.Id, out var la),
            unlockedAt = unlocked.TryGetValue(a.Id, out var la2) ? la2.UnlockedAt : (DateTimeOffset?)null,
            // False means this achievement's criteria are NOT measured yet, so it can never be
            // awarded. Surfaced explicitly rather than leaving it looking permanently locked:
            // a "locked" badge and a "not implemented" badge are different things to a learner,
            // and only one of them is true. See EvaluableCriteriaTypes.
            evaluable = IsEvaluable(a)
        });
    }

    public async Task CheckAndAwardAchievementsAsync(string userId, string trigger, CancellationToken ct)
    {
        var candidates = await db.Achievements
            .AsNoTracking()
            .Where(a =>
                a.Status == "active" &&
                !db.LearnerAchievements.Any(la =>
                    la.UserId == userId &&
                    la.AchievementId == a.Id))
            .ToListAsync(ct);

        // Drop anything this service cannot evaluate before doing the prerequisite queries.
        // Without this filter MeetsCriteria returns false for them on every call forever, so
        // they would sit in the candidate set for the life of the account and be re-parsed on
        // every trigger. Every seeded criterion type is covered today; this guard remains
        // for unparseable or unknown criteria, which read as not evaluable.
        candidates = candidates.Where(IsEvaluable).ToList();

        if (candidates.Count == 0)
            return;

        var prerequisites = await (
            from user in db.Users
            where user.Id == userId
            join learnerXp in db.LearnerXPs on user.Id equals learnerXp.UserId into xpRows
            from xpRow in xpRows.DefaultIfEmpty()
            join learnerStreak in db.LearnerStreaks on user.Id equals learnerStreak.UserId into streakRows
            from streak in streakRows.DefaultIfEmpty()
            select new
            {
                Xp = xpRow,
                CurrentStreak = (int?)streak.CurrentStreak ?? 0,
                EngagementCurrentStreak = user.CurrentStreak,
                // Completed attempts only: the seeded criteria read "Complete N
                // practice attempts", and only the authoritative evaluation
                // transitions an attempt to Completed — an InProgress/Paused/
                // Abandoned row has finished nothing and must not satisfy a
                // completion badge.
                AttemptCount = db.Attempts.Count(a =>
                    a.UserId == user.Id &&
                    a.State == AttemptState.Completed),
                VocabAdded = db.LearnerVocabularies.Count(v => v.UserId == user.Id),
                VocabMastered = db.LearnerVocabularies.Count(v =>
                    v.UserId == user.Id &&
                    v.Mastery == "mastered"),
                ForumPosts = db.ForumThreads.Count(t => t.AuthorUserId == user.Id)
                    + db.ForumReplies.Count(r => r.AuthorUserId == user.Id),
                // A referral counts only once actually converted: the apply
                // endpoint writes a "pending" row and immediately calls
                // TryAwardSafeAsync for the referrer, so counting every row
                // awarded conversion badges for registrations that never
                // converted. "credited" is the step beyond converted (reward
                // paid) and implies it.
                ReferralsConverted = db.Referrals.Count(r =>
                    r.ReferrerUserId == user.Id &&
                    (r.Status == "converted" || r.Status == "credited")),
                PronunciationDrills = db.PronunciationAttempts.Count(p =>
                    p.UserId == user.Id && p.Status == "completed")
            })
            .SingleOrDefaultAsync(ct);

        var readingTotal = await GetReadingTotalXpAsync(userId, ct);
        var latestReadingStreak = await GetLatestStreakRecordAsync(userId, ct);

        var xp = prerequisites?.Xp;
        var mergedTotalXp = (xp?.TotalXP ?? 0) + readingTotal;
        var mergedStreak = Math.Max(prerequisites?.CurrentStreak ?? 0,
            Math.Max(latestReadingStreak?.CurrentStreak ?? 0, prerequisites?.EngagementCurrentStreak ?? 0));

        // Extended evidence (F-120): grades, sessions and standings are loaded
        // only when a candidate actually needs them, so the common triggers
        // (XP, streak, vocabulary) pay for none of these queries. Every source
        // counts only authoritative completed transitions — completed attempts,
        // graded/released results, finished sessions — never starts or drafts.
        var neededTypes = new HashSet<string>(
            candidates.Select(CriteriaTypeOf).Where(t => t is not null).Select(t => t!), StringComparer.Ordinal);

        IReadOnlyList<GradeResult> grades = [];
        if (neededTypes.Contains("first_grade") || neededTypes.Contains("all_subtests_grade") ||
            neededTypes.Contains("consecutive_improvement"))
        {
            grades = await LoadGradeResultsAsync(userId, ct);
        }

        var reviewSessions = neededTypes.Contains("review_sessions")
            ? await db.ReviewItems.AsNoTracking()
                .Where(r => r.UserId == userId)
                .SumAsync(r => (int?)r.ReviewCount, ct) ?? 0
            : 0;

        var conversationSessions = neededTypes.Contains("conversation_sessions")
            ? await db.ConversationSessions.AsNoTracking()
                .CountAsync(c => c.UserId == userId && (c.State == "completed" || c.State == "evaluated"), ct)
            : 0;

        var grammarLessonsCompleted = neededTypes.Contains("grammar_lessons_completed")
            ? await db.LearnerGrammarProgress.AsNoTracking()
                .CountAsync(p => p.UserId == userId && p.Status == "completed", ct)
            : 0;

        var mockExams = neededTypes.Contains("mock_exams")
            ? await db.MockAttempts.AsNoTracking()
                .CountAsync(m => m.UserId == userId
                    && m.MockType == "full"
                    && m.State == AttemptState.Completed, ct)
            : 0;

        Dictionary<string, int?> leaderboardRanksByPeriod = [];
        if (neededTypes.Contains("leaderboard_rank"))
        {
            var periods = candidates
                .Where(a => CriteriaTypeOf(a) == "leaderboard_rank")
                .Select(LeaderboardPeriodOf)
                .Distinct()
                .ToList();
            foreach (var period in periods)
            {
                var ranked = await BuildRankedLeaderboardAsync(null, period, ct);
                leaderboardRanksByPeriod[period] = ranked.FirstOrDefault(r => r.UserId == userId)?.Rank;
            }
        }

        var evidence = new LearnerEvidence(
            MergedTotalXp: mergedTotalXp,
            CurrentStreak: mergedStreak,
            AttemptCount: prerequisites?.AttemptCount ?? 0,
            VocabAdded: prerequisites?.VocabAdded ?? 0,
            VocabMastered: prerequisites?.VocabMastered ?? 0,
            ForumPosts: prerequisites?.ForumPosts ?? 0,
            ReferralsConverted: prerequisites?.ReferralsConverted ?? 0,
            PronunciationDrills: prerequisites?.PronunciationDrills ?? 0,
            Grades: grades,
            ReviewSessions: reviewSessions,
            ConversationSessions: conversationSessions,
            GrammarLessonsCompleted: grammarLessonsCompleted,
            LeaderboardRanksByPeriod: leaderboardRanksByPeriod,
            MockExams: mockExams);

        var toAward = new List<Achievement>();
        foreach (var ach in candidates)
        {
            if (MeetsCriteria(ach, evidence))
                toAward.Add(ach);
        }

        if (toAward.Count == 0) return;

        foreach (var ach in toAward)
        {
            db.LearnerAchievements.Add(new LearnerAchievement
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                AchievementId = ach.Id,
                UnlockedAt = DateTimeOffset.UtcNow,
                Notified = false
            });
            if (ach.XPReward > 0 && xp != null)
            {
                xp.TotalXP += ach.XPReward;
                xp.WeeklyXP += ach.XPReward;
                xp.MonthlyXP += ach.XPReward;
                xp.Level = ComputeLevel(xp.TotalXP);
            }
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Fire-and-forget-safe wrapper around <see cref="CheckAndAwardAchievementsAsync"/>: an
    /// achievement evaluation must never break the learner flow that triggered it.
    /// </summary>
    public async Task TryAwardSafeAsync(string userId, string trigger, CancellationToken ct)
    {
        try
        {
            await CheckAndAwardAchievementsAsync(userId, trigger, ct);
        }
        catch
        {
            // Deliberately swallowed: a gamification failure must not fail a vocabulary
            // word, a forum post, a referral apply or a pronunciation attempt.
        }
    }

    // ── Leaderboard ──────────────────────────────────────────────────────

    public async Task<object> GetLeaderboardAsync(string? examTypeCode, string period, CancellationToken ct)
    {
        var ranked = await BuildRankedLeaderboardAsync(examTypeCode, period, ct);

        return ranked.Take(100).Select(r => new
        {
            rank = r.Rank,
            displayName = r.DisplayName,
            xp = r.Xp,
            // Additive aliases — same value as `xp`/the learner's level, exposed
            // under the names the leaderboard UI reads. `xp` is retained so the
            // existing wire contract is unchanged.
            totalXp = r.Xp,
            level = r.Level,
            examTypeCode = r.ExamTypeCode,
            period = NormalisePeriod(period),
            periodStart = PeriodStart(period)
        });
    }

    public async Task<object> GetLeaderboardPositionAsync(string userId, string? examTypeCode, string period, CancellationToken ct)
    {
        var ranked = await BuildRankedLeaderboardAsync(examTypeCode, period, ct);
        var mine = ranked.FirstOrDefault(r => r.UserId == userId);

        if (mine is null)
        {
            // Not opted in (or no XP row yet) — no rank to report. Surface the
            // learner's own XP anyway so the UI can show progress before opt-in.
            var ownXp = await db.LearnerXPs.AsNoTracking()
                .FirstOrDefaultAsync(x => x.UserId == userId, ct);
            var own = ownXp is null ? 0L : PeriodXp(ownXp, period);
            return new { rank = (int?)null, xp = own, totalXp = own, level = ownXp?.Level ?? 1, optedIn = false };
        }

        return new { rank = (int?)mine.Rank, xp = mine.Xp, totalXp = mine.Xp, level = mine.Level, optedIn = true };
    }

    /// <summary>
    /// Builds the live leaderboard ordered by the requested period's XP.
    /// <para>
    /// <see cref="LeaderboardEntry"/> is used purely as the opt-in registry —
    /// its own XP/Rank columns are never maintained (rows are only ever written
    /// by <see cref="SetLeaderboardOptInAsync"/>), so the standings are computed
    /// from <see cref="LearnerXP"/>, which is the table
    /// <see cref="AwardXpAsync"/> actually updates. Opt-in is a single
    /// learner-level choice, so <c>Period</c> is deliberately not part of the
    /// gate — otherwise "monthly"/"alltime" would always be empty, because
    /// opt-in only ever writes a "weekly" row.
    /// </para>
    /// </summary>
    private async Task<List<RankedLeaderboardRow>> BuildRankedLeaderboardAsync(
        string? examTypeCode, string period, CancellationToken ct)
    {
        var registry = db.LeaderboardEntries.AsNoTracking().Where(e => e.OptedIn);
        if (!string.IsNullOrEmpty(examTypeCode))
            registry = registry.Where(e => e.ExamTypeCode == examTypeCode);

        var joined = await (from e in registry
                            join x in db.LearnerXPs.AsNoTracking() on e.UserId equals x.UserId
                            select new
                            {
                                e.UserId,
                                e.DisplayName,
                                e.ExamTypeCode,
                                Xp = x,
                            }).ToListAsync(ct);

        var periodIsAllTime = string.Equals(NormalisePeriod(period), "alltime", StringComparison.OrdinalIgnoreCase);
        Dictionary<string, long> readingXpByUser = [];
        if (periodIsAllTime && joined.Count > 0)
        {
            var userIds = joined.Select(r => r.UserId).ToHashSet();
            readingXpByUser = await db.LearnerXps.AsNoTracking()
                .Where(x => userIds.Contains(x.UserId))
                .ToDictionaryAsync(x => x.UserId, x => (long)x.TotalXp, ct);
        }

        return joined
            // A learner may hold more than one registry row (one per exam type);
            // collapse to a single standing so they cannot occupy two ranks.
            .GroupBy(r => r.UserId)
            .Select(g => g.First())
            .Select(r =>
            {
                var reading = readingXpByUser.GetValueOrDefault(r.UserId);
                var total = periodIsAllTime ? r.Xp.TotalXP + reading : PeriodXp(r.Xp, period);
                return new RankedLeaderboardRow(
                    r.UserId,
                    r.DisplayName,
                    r.ExamTypeCode,
                    total,
                    periodIsAllTime ? ComputeLevel(r.Xp.TotalXP + reading) : r.Xp.Level,
                    0);
            })
            .OrderByDescending(r => r.Xp)
            .ThenBy(r => r.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select((r, i) => r with { Rank = i + 1 })
            .ToList();
    }

    private sealed record RankedLeaderboardRow(
        string UserId, string DisplayName, string ExamTypeCode, long Xp, int Level, int Rank);

    private static string NormalisePeriod(string? period) =>
        (period ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "monthly" => "monthly",
            "alltime" => "alltime",
            _ => "weekly",
        };

    /// <summary>
    /// Reads the bucket for the requested period, treating a bucket whose
    /// period has already rolled over as zero. <see cref="AwardXpAsync"/> resets
    /// the weekly/monthly buckets lazily (only when XP is next awarded), so a
    /// learner who has been inactive since last week still carries last week's
    /// <c>WeeklyXP</c> on their row — counting it would rank stale scores.
    /// </summary>
    private static long PeriodXp(LearnerXP xp, string period)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return NormalisePeriod(period) switch
        {
            "alltime" => xp.TotalXP,
            "monthly" => xp.MonthStartDate.Year == today.Year && xp.MonthStartDate.Month == today.Month
                ? xp.MonthlyXP
                : 0L,
            _ => xp.WeekStartDate >= today.AddDays(-(int)today.DayOfWeek) ? xp.WeeklyXP : 0L,
        };
    }

    private static DateOnly PeriodStart(string period)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return NormalisePeriod(period) switch
        {
            "alltime" => DateOnly.MinValue,
            "monthly" => new DateOnly(today.Year, today.Month, 1),
            _ => today.AddDays(-(int)today.DayOfWeek),
        };
    }

    /// <summary>
    /// Records the learner's leaderboard opt-in choice. The row acts purely as
    /// the opt-in registry (see <see cref="BuildRankedLeaderboardAsync"/>): the
    /// <c>XP</c>, <c>Rank</c> and <c>PeriodStart</c> columns are vestigial —
    /// nothing maintains them and no read path consults them. Standings come
    /// from <see cref="LearnerXP"/>.
    /// </summary>
    public async Task<object> SetLeaderboardOptInAsync(string userId, bool optedIn, CancellationToken ct)
    {
        var entries = await db.LeaderboardEntries.Where(e => e.UserId == userId).ToListAsync(ct);
        foreach (var e in entries) e.OptedIn = optedIn;
        if (entries.Count == 0)
        {
            var user = await db.Users.FindAsync([userId], ct);
            db.LeaderboardEntries.Add(new LeaderboardEntry
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                DisplayName = user?.DisplayName ?? "Learner",
                ExamTypeCode = OetLearner.Api.Services.Common.ExamCodes.DefaultCode,
                Period = "weekly",
                PeriodStart = DateOnly.FromDateTime(DateTime.UtcNow),
                XP = 0,
                Rank = 0,
                OptedIn = optedIn
            });
        }
        await db.SaveChangesAsync(ct);

        // Opting in is what makes a leaderboard_rank criteria evaluable for this
        // learner, so evaluate immediately rather than waiting for the next
        // unrelated trigger.
        await TryAwardSafeAsync(userId, "leaderboard_optin", ct);

        return new { optedIn };
    }

    // ── Private helpers ──────────────────────────────────────────────────

    private async Task<LearnerXP> EnsureXpAsync(string userId, CancellationToken ct)
    {
        var xp = await db.LearnerXPs.FindAsync([userId], ct);
        if (xp != null) return xp;

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        xp = new LearnerXP
        {
            UserId = userId,
            TotalXP = 0,
            WeeklyXP = 0,
            MonthlyXP = 0,
            Level = 1,
            WeekStartDate = today.AddDays(-(int)today.DayOfWeek),
            MonthStartDate = new DateOnly(today.Year, today.Month, 1)
        };
        db.LearnerXPs.Add(xp);
        await db.SaveChangesAsync(ct);
        return xp;
    }

    private async Task<LearnerStreak> EnsureStreakAsync(string userId, CancellationToken ct)
    {
        var streak = await db.LearnerStreaks.FindAsync([userId], ct);
        if (streak != null) return streak;

        streak = new LearnerStreak
        {
            UserId = userId,
            CurrentStreak = 0,
            LongestStreak = 0,
            LastActiveDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1),
            StreakFreezeCount = 1,
            StreakFreezeUsedCount = 0
        };
        db.LearnerStreaks.Add(streak);
        await db.SaveChangesAsync(ct);
        return streak;
    }

    /// <summary>
    /// XP and streaks are also written by the Reading pathway (LearnerXp /
    /// StreakRecord) and the engagement mirror on Users. Merge those sources at
    /// read time so the top-bar badges, /achievements and the leaderboard
    /// reflect all learner activity, not just grammar/study-plan awards.
    /// </summary>
    private async Task<long> GetReadingTotalXpAsync(string userId, CancellationToken ct) =>
        await db.LearnerXps.AsNoTracking()
            .Where(x => x.UserId == userId)
            .Select(x => (long?)x.TotalXp)
            .SingleOrDefaultAsync(ct) ?? 0L;

    private async Task<StreakRecord?> GetLatestStreakRecordAsync(string userId, CancellationToken ct) =>
        await db.StreakRecords.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.Date)
            .FirstOrDefaultAsync(ct);

    private static int ComputeLevel(long totalXp)
    {
        // Level thresholds: 1=0, 2=100, 3=300, 4=600, 5=1000, 6=1500, 7=2100, 8=2800, ...
        // Formula: level = floor((1 + sqrt(1 + 8*xp/100)) / 2)
        if (totalXp <= 0) return 1;
        var level = (int)Math.Floor((1 + Math.Sqrt(1 + 8.0 * totalXp / 100)) / 2);
        return Math.Min(level, 100);
    }

    private static object MapXp(LearnerXP xp, long? totalXP = null, int? level = null)
    {
        var total = totalXP ?? xp.TotalXP;
        var lvl = level ?? xp.Level;
        return new
        {
            totalXP = total,
            weeklyXP = xp.WeeklyXP,
            monthlyXP = xp.MonthlyXP,
            level = lvl,
            nextLevelXP = ComputeLevelThreshold(lvl + 1),
            currentLevelXP = ComputeLevelThreshold(lvl)
        };
    }

    private static long ComputeLevelThreshold(int level)
    {
        if (level <= 1) return 0;
        return (long)(100 * level * (level - 1) / 2);
    }

    private static object MapStreak(LearnerStreak s, int? currentStreak = null, int? longestStreak = null, DateOnly? lastActiveDate = null) => new
    {
        currentStreak = currentStreak ?? s.CurrentStreak,
        longestStreak = longestStreak ?? s.LongestStreak,
        lastActiveDate = lastActiveDate ?? s.LastActiveDate,
        streakFreezesAvailable = s.StreakFreezeCount - s.StreakFreezeUsedCount
    };

    /// <summary>
    /// Criteria types this service can actually evaluate.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every seeded criterion type is covered: the counts (attempts, streaks,
    /// XP, vocabulary, forum, referrals, pronunciation) come from the
    /// prerequisite query, and the extended set (grades, all-subtests,
    /// consecutive improvement, review/conversation/grammar sessions,
    /// leaderboard rank, full mocks) is loaded from its authoritative store
    /// only when a candidate needs it. Nothing here counts an unfinished
    /// transition: an attempt must be <c>Completed</c>, a writing submission
    /// <c>graded</c>, a reading attempt scored and off admin-review hold, a
    /// conversation finished or evaluated.
    /// </para>
    /// <para>
    /// This set remains the honest description of what the evaluator covers:
    /// <see cref="GetAchievementsAsync"/> reports <c>evaluable: false</c> for
    /// anything outside it, so an unevaluable achievement shows as "not
    /// tracked" rather than permanently locked. Adding a criterion type here
    /// is only correct once <see cref="MeetsCriteria"/> genuinely evaluates it
    /// AND the evidence loader supplies its inputs.
    /// </para>
    /// </remarks>
    private static readonly HashSet<string> EvaluableCriteriaTypes = new(StringComparer.Ordinal)
    {
        "attempt_count",
        "streak_days",
        "total_xp",
        "vocab_added",
        "vocab_mastered",
        "forum_posts",
        "referrals_converted",
        "pronunciation_drills",
        "first_grade",
        "all_subtests_grade",
        "consecutive_improvement",
        "review_sessions",
        "conversation_sessions",
        "grammar_lessons_completed",
        "leaderboard_rank",
        "mock_exams",
    };

    /// <summary>
    /// True when this achievement's criteria can actually be evaluated today. Unparseable or
    /// unrecognised criteria read as not evaluable, matching <see cref="MeetsCriteria"/>'s
    /// fail-closed behaviour.
    /// </summary>
    private static bool IsEvaluable(Achievement ach) => CriteriaTypeOf(ach) is not null;

    private static string? CriteriaTypeOf(Achievement ach)
    {
        try
        {
            return System.Text.Json.JsonDocument.Parse(ach.CriteriaJson)
                .RootElement.GetProperty("type").GetString();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// The leaderboard period a leaderboard_rank criterion asks about, normalised;
    /// the seeded badge is weekly and that is the default.
    /// </summary>
    private static string LeaderboardPeriodOf(Achievement ach)
    {
        try
        {
            var criteria = System.Text.Json.JsonDocument.Parse(ach.CriteriaJson).RootElement;
            return criteria.TryGetProperty("period", out var period) && period.GetString() is { Length: > 0 } value
                ? NormalisePeriod(value)
                : "weekly";
        }
        catch
        {
            return "weekly";
        }
    }

    /// <summary>
    /// OET grade letters ordered A &gt; B &gt; C+ &gt; C &gt; D &gt; E. Comparison only —
    /// letter derivation stays in <see cref="OetScoring.OetGradeLetterFromScaled"/> and the
    /// writing grader's BandLabel; no threshold is duplicated here.
    /// </summary>
    private static readonly Dictionary<string, int> GradeRankByLetter = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A"] = 6,
        ["B"] = 5,
        ["C+"] = 4,
        ["C"] = 3,
        ["D"] = 2,
        ["E"] = 1,
    };

    private static int GradeRankOf(string? letter) =>
        letter is not null && GradeRankByLetter.TryGetValue(letter.Trim(), out var rank) ? rank : 0;

    private static bool MeetsCriteria(Achievement ach, LearnerEvidence evidence)
    {
        try
        {
            var criteria = System.Text.Json.JsonDocument.Parse(ach.CriteriaJson).RootElement;
            var type = criteria.GetProperty("type").GetString();
            return type switch
            {
                "attempt_count" => evidence.AttemptCount >= criteria.GetProperty("threshold").GetInt32(),
                "streak_days" => evidence.CurrentStreak >= criteria.GetProperty("threshold").GetInt32(),
                "total_xp" => evidence.MergedTotalXp >= criteria.GetProperty("threshold").GetInt64(),
                "vocab_added" => evidence.VocabAdded >= criteria.GetProperty("threshold").GetInt32(),
                "vocab_mastered" => evidence.VocabMastered >= criteria.GetProperty("threshold").GetInt32(),
                "forum_posts" => evidence.ForumPosts >= criteria.GetProperty("threshold").GetInt32(),
                "referrals_converted" => evidence.ReferralsConverted >= criteria.GetProperty("threshold").GetInt32(),
                "pronunciation_drills" => evidence.PronunciationDrills >= criteria.GetProperty("threshold").GetInt32(),
                "first_grade" => FirstGradeMet(criteria, evidence),
                "all_subtests_grade" => AllSubtestsGradeMet(criteria, evidence),
                "consecutive_improvement" => LongestImprovingRun(evidence.Grades) >= criteria.GetProperty("count").GetInt32(),
                "review_sessions" => evidence.ReviewSessions >= criteria.GetProperty("threshold").GetInt32(),
                "conversation_sessions" => evidence.ConversationSessions >= criteria.GetProperty("threshold").GetInt32(),
                "grammar_lessons_completed" => evidence.GrammarLessonsCompleted >= criteria.GetProperty("threshold").GetInt32(),
                "leaderboard_rank" => LeaderboardRankMet(criteria, evidence),
                "mock_exams" => evidence.MockExams >= criteria.GetProperty("threshold").GetInt32(),
                _ => false
            };
        }
        catch
        {
            return false;
        }
    }

    private static bool LeaderboardRankMet(System.Text.Json.JsonElement criteria, LearnerEvidence evidence)
    {
        var threshold = criteria.GetProperty("threshold").GetInt32();
        var period = criteria.TryGetProperty("period", out var requested) && requested.GetString() is { Length: > 0 } value
            ? NormalisePeriod(value)
            : "weekly";
        // Only an opted-in learner has a rank at all; the criteria ask for a
        // top-N standing on the requested period.
        return evidence.LeaderboardRanksByPeriod.TryGetValue(period, out var rank)
            && rank.HasValue
            && rank.Value <= threshold;
    }

    private static bool FirstGradeMet(System.Text.Json.JsonElement criteria, LearnerEvidence evidence)
    {
        var requiredRank = GradeRankOf(criteria.GetProperty("grade").GetString());
        string? subtest = null;
        if (criteria.TryGetProperty("subtest", out var sub) && sub.GetString() is { Length: > 0 } value)
            subtest = value;
        return evidence.Grades.Any(g => g.Rank >= requiredRank
            && (subtest is null || string.Equals(g.Subtest, subtest, StringComparison.OrdinalIgnoreCase)));
    }

    private static bool AllSubtestsGradeMet(System.Text.Json.JsonElement criteria, LearnerEvidence evidence)
    {
        var requiredRank = GradeRankOf(criteria.GetProperty("grade").GetString());
        var held = evidence.Grades
            .Where(g => g.Rank >= requiredRank)
            .Select(g => g.Subtest)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return held.IsSupersetOf(new[] { "listening", "reading", "writing", "speaking" });
    }

    /// <summary>
    /// Longest run of strictly improving results within one subtest, ordered by
    /// completion time. Runs never mix subtests: OET grades are only comparable
    /// against the same subtest's own scale.
    /// </summary>
    private static int LongestImprovingRun(IReadOnlyList<GradeResult> grades)
    {
        var best = 0;
        foreach (var group in grades.GroupBy(g => g.Subtest, StringComparer.OrdinalIgnoreCase))
        {
            var run = 0;
            var previousRank = 0;
            foreach (var grade in group.OrderBy(g => g.OccurredAt))
            {
                run = grade.Rank > previousRank ? run + 1 : 1;
                if (run > best) best = run;
                previousRank = grade.Rank;
            }
        }
        return best;
    }

    /// <summary>
    /// A released, completed assessment result at OET letter-grade granularity.
    /// Listening/Reading/Speaking letters derive from the canonical scaled score;
    /// Writing's is the grader's BandLabel.
    /// </summary>
    private sealed record GradeResult(string Subtest, string Letter, int Rank, DateTimeOffset OccurredAt);

    /// <summary>
    /// Everything <see cref="MeetsCriteria"/> may read. Loaded per evaluation;
    /// extended fields are zero/empty when no candidate needs them.
    /// </summary>
    private sealed record LearnerEvidence(
        long MergedTotalXp,
        int CurrentStreak,
        int AttemptCount,
        int VocabAdded,
        int VocabMastered,
        int ForumPosts,
        int ReferralsConverted,
        int PronunciationDrills,
        IReadOnlyList<GradeResult> Grades,
        int ReviewSessions,
        int ConversationSessions,
        int GrammarLessonsCompleted,
        Dictionary<string, int?> LeaderboardRanksByPeriod,
        int MockExams);

    /// <summary>
    /// Released grade evidence across the four subtests. Each stream reads its
    /// own authoritative store — attempts/evaluations for Listening and Speaking,
    /// the Reading attempt store, graded Writing submissions — and counts only
    /// finished results.
    /// </summary>
    private async Task<IReadOnlyList<GradeResult>> LoadGradeResultsAsync(string userId, CancellationToken ct)
    {
        var results = new List<GradeResult>();

        // Listening and Speaking share the Attempt/Evaluation store. A numeric
        // ScoreRange on a speaking evaluation is the canonical estimated scaled
        // score; ScaledScore is authoritative when present.
        var evaluationRows = await (
            from attempt in db.Attempts.AsNoTracking()
            join evaluation in db.Evaluations.AsNoTracking() on attempt.Id equals evaluation.AttemptId
            where attempt.UserId == userId
                && attempt.State == AttemptState.Completed
                && evaluation.State == AsyncState.Completed
                && (attempt.SubtestCode == "listening" || attempt.SubtestCode == "speaking")
            select new
            {
                Subtest = evaluation.SubtestCode ?? attempt.SubtestCode,
                evaluation.ScaledScore,
                evaluation.ScoreRange,
                OccurredAt = attempt.CompletedAt ?? evaluation.GeneratedAt ?? attempt.SubmittedAt
            }).ToListAsync(ct);

        foreach (var row in evaluationRows)
        {
            if (row.Subtest is not ("listening" or "speaking")) continue;
            int? scaled = row.ScaledScore;
            if (scaled is null
                && !string.IsNullOrWhiteSpace(row.ScoreRange)
                && int.TryParse(row.ScoreRange, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            {
                scaled = parsed;
            }
            if (scaled is null) continue;

            var letter = OetScoring.OetGradeLetterFromScaled(scaled.Value);
            results.Add(new GradeResult(row.Subtest, letter, GradeRankOf(letter), row.OccurredAt ?? DateTimeOffset.MinValue));
        }

        // Reading keeps its own attempt store: graded means Submitted with a
        // scaled score and not held for admin review.
        var readingRows = await db.ReadingAttempts.AsNoTracking()
            .Where(r => r.UserId == userId
                && r.Status == ReadingAttemptStatus.Submitted
                && r.ScaledScore != null
                && !r.RequiresAdminReview)
            .Select(r => new { r.ScaledScore, r.SubmittedAt })
            .ToListAsync(ct);

        foreach (var row in readingRows)
        {
            var letter = OetScoring.OetGradeLetterFromScaled(row.ScaledScore!.Value);
            results.Add(new GradeResult("reading", letter, GradeRankOf(letter), row.SubmittedAt ?? DateTimeOffset.MinValue));
        }

        // Writing: the grader's BandLabel is the canonical letter for a graded
        // submission ("awaiting_review" mock marking is not a released grade).
        var writingRows = await (
            from submission in db.WritingSubmissions.AsNoTracking()
            join grade in db.WritingGrades.AsNoTracking() on submission.Id equals grade.SubmissionId
            where submission.UserId == userId && submission.Status == WritingSubmissionStatuses.Graded
            select new { grade.BandLabel, grade.GradedAt }).ToListAsync(ct);

        foreach (var row in writingRows)
        {
            if (string.IsNullOrWhiteSpace(row.BandLabel)) continue;
            results.Add(new GradeResult("writing", row.BandLabel, GradeRankOf(row.BandLabel), row.GradedAt));
        }

        return results;
    }

    // ════════════════════════════════════════════
    //  Study Commitment
    // ════════════════════════════════════════════

    public async Task<object> GetStudyCommitmentAsync(string userId, CancellationToken ct)
    {
        var commitment = await db.StudyCommitments
            .AsNoTracking()
            .Where(c => c.UserId == userId && c.IsActive)
            .FirstOrDefaultAsync(ct);

        var streak = await db.LearnerStreaks
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.UserId == userId, ct);

        return new
        {
            hasCommitment = commitment is not null,
            dailyMinutes = commitment?.DailyMinutes ?? 0,
            freezeProtections = commitment?.FreezeProtections ?? 0,
            freezeProtectionsUsed = commitment?.FreezeProtectionsUsed ?? 0,
            currentStreak = streak?.CurrentStreak ?? 0,
            longestStreak = streak?.LongestStreak ?? 0
        };
    }

    public async Task<object> SetStudyCommitmentAsync(string userId, StudyCommitmentRequest request, CancellationToken ct)
    {
        if (request.DailyMinutes < 5 || request.DailyMinutes > 480)
            throw ApiException.Validation("invalid_minutes", "Daily minutes must be between 5 and 480.");

        var existing = await db.StudyCommitments
            .FirstOrDefaultAsync(c => c.UserId == userId && c.IsActive, ct);

        if (existing is not null)
        {
            existing.DailyMinutes = request.DailyMinutes;
            existing.FreezeProtections = 3;
        }
        else
        {
            db.StudyCommitments.Add(new StudyCommitment
            {
                Id = $"SC-{Guid.NewGuid():N}",
                UserId = userId,
                DailyMinutes = request.DailyMinutes,
                FreezeProtections = 3,
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow
            });
        }

        await db.SaveChangesAsync(ct);
        return new { dailyMinutes = request.DailyMinutes, active = true };
    }

    // ════════════════════════════════════════════
    //  Certificates
    // ════════════════════════════════════════════

    public async Task<object> GetCertificatesAsync(string userId, CancellationToken ct)
    {
        var certs = await db.LearnerCertificates
            .AsNoTracking()
            .Where(c => c.UserId == userId)
            .OrderByDescending(c => c.IssuedAt)
            .Select(c => new
            {
                id = c.Id,
                type = c.CertificateType,
                title = c.Title,
                description = c.Description,
                downloadUrl = c.DownloadUrl,
                issuedAt = c.IssuedAt
            })
            .ToListAsync(ct);

        return new { certificates = certs };
    }

    public async Task IssueCertificateAsync(string userId, string type, string title, string description, CancellationToken ct)
    {
        var existing = await db.LearnerCertificates
            .AnyAsync(c => c.UserId == userId && c.CertificateType == type, ct);
        if (existing) return;

        db.LearnerCertificates.Add(new LearnerCertificate
        {
            Id = $"CERT-{Guid.NewGuid():N}",
            UserId = userId,
            CertificateType = type,
            Title = title,
            Description = description,
            IssuedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }
}
