namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Learner engagement, mock/readiness and expert review-operations tunables (backlog OT-*). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaEngagement = "Engagement";

    // ── Streaks, daily plans, adaptive difficulty (OT-01) ────────────────────────────────────────────────────────────

    public static readonly Tunable<int> EngagementReadingStreakMinQuestions = Int(
        "engagement.reading_streak_min_questions", AreaEngagement, "Reading streak: questions per day",
        "Reading questions a learner must answer in a day for that day to count towards the Reading streak.",
        8, 1, 200, "questions");

    public static readonly Tunable<int> EngagementReadingDailyPlanMaxTasks = Int(
        "engagement.reading_daily_plan_max_tasks", AreaEngagement, "Reading daily plan: tasks per day",
        "Most tasks the Reading daily plan puts on one day.",
        4, 1, 20, "tasks");

    public static readonly Tunable<int> EngagementReadingDailyPlanCarryOverCap = Int(
        "engagement.reading_daily_plan_carry_over_cap", AreaEngagement, "Reading daily plan: carried-over tasks",
        "Most unfinished tasks from earlier days that may be carried into today's Reading plan.",
        6, 0, 50, "tasks");

    public static readonly Tunable<int> EngagementListeningDailyPlanMaxTasks = Int(
        "engagement.listening_daily_plan_max_tasks", AreaEngagement, "Listening daily plan: tasks per day",
        "Most tasks the Listening daily plan puts on one day.",
        4, 1, 20, "tasks");

    public static readonly Tunable<double> EngagementEloKFactor = Decimal(
        "engagement.elo_k_factor", AreaEngagement, "Adaptive difficulty: rating step (K-factor)",
        "How far one correct or wrong answer moves a learner's (and a question's) difficulty rating. Higher adapts faster but is noisier.",
        32.0, 1.0, 100.0, "points");

    // ── Mock bookings and readiness (OT-02) ──────────────────────────────────────────────────────────────────────────

    public static readonly Tunable<int> EngagementMockMaxReschedules = Int(
        "engagement.mock_max_reschedules", AreaEngagement, "Mock booking: reschedules allowed",
        "How many times a learner may reschedule one mock booking.",
        2, 0, 10, "times");

    public static readonly Tunable<int> EngagementMockMinLeadHours = Int(
        "engagement.mock_min_lead_hours", AreaEngagement, "Mock booking: minimum notice",
        "A mock booking or reschedule must start at least this many hours from now.",
        12, 0, 168, "hours");

    public static readonly Tunable<int> EngagementReadinessSnapshotHours = Int(
        "engagement.readiness_snapshot_hours", AreaEngagement, "Readiness snapshot lifetime",
        "How long a computed readiness snapshot is reused before it expires.",
        24, 1, 168, "hours");

    public static readonly Tunable<int> EngagementReadinessDebounceSeconds = Int(
        "engagement.readiness_debounce_seconds", AreaEngagement, "Readiness recompute debounce",
        "A readiness snapshot younger than this is reused instead of being recomputed.",
        60, 5, 3600, "seconds");

    // ── Expert review operations (OT-03) ─────────────────────────────────────────────────────────────────────────────

    public static readonly Tunable<int> ExpertSlaQueueStandardHours = Int(
        "engagement.expert_sla_queue_standard_hours", AreaEngagement, "Expert review SLA: standard (queue and metrics)",
        "Hours after a standard review request is created before the queue shows it as due or overdue.",
        48, 1, 336, "hours");

    public static readonly Tunable<int> ExpertSlaQueueExpressHours = Int(
        "engagement.expert_sla_queue_express_hours", AreaEngagement, "Expert review SLA: express (queue and metrics)",
        "Hours after an express review request is created before the queue shows it as due or overdue.",
        24, 1, 168, "hours");

    public static readonly Tunable<int> ExpertSlaSubmitStandardHours = Int(
        "engagement.expert_sla_submit_standard_hours", AreaEngagement, "Expert review SLA: standard (on submit)",
        "Hours after assignment within which a standard review counts as on time when the expert submits it.",
        48, 1, 336, "hours");

    public static readonly Tunable<int> ExpertSlaSubmitExpressHours = Int(
        "engagement.expert_sla_submit_express_hours", AreaEngagement, "Expert review SLA: express (on submit)",
        "Hours after assignment within which an express review counts as on time when the expert submits it.",
        12, 1, 168, "hours");
}
