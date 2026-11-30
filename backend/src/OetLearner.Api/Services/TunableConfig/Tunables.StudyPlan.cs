namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Learner study plan (30 Nov 2026 incident: empty plans and tasks that opened nothing).</summary>
public static partial class Tunables
{
    private const string AreaStudyPlan = "Study plan";

    public static readonly Tunable<bool> StudyPlanAutoRepair = Bool(
        "study_plan.auto_repair", AreaStudyPlan, "Build and repair study plans automatically",
        "On: saving goals builds the plan, and opening the Study Plan replaces tasks that can no longer be opened and rebuilds an empty or finished plan. Off: plans change only on a manual rebuild or after a graded attempt. Default on.",
        true);

    public static readonly Tunable<int> StudyPlanRepairCooldownHours = Int(
        "study_plan.repair_cooldown_hours", AreaStudyPlan, "Study-plan automatic rebuild cooldown",
        "An empty or finished plan is rebuilt when the learner opens it, at most once in this many hours.",
        24, 1, 720, "hours");

    public static readonly Tunable<int> StudyPlanMaxPlannedWeeks = Int(
        "study_plan.max_planned_weeks", AreaStudyPlan, "Longest stretch planned ahead",
        "A plan never schedules more weeks than this (or than its template's own maximum). An exam further away gets this stretch first, without the exam-week content.",
        16, 4, 52, "weeks");
}
