namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Placement question-bank audit tunables (Free Placement Test specification Q-01 / Q-02, 1 Dec 2026). The audit is a
/// read-only admin report (<c>PlacementKeyAudit</c>, part of the admin inventory); these are the thresholds and word lists
/// it applies. They change nothing a candidate sees. One file per area; see <see cref="Tunables"/>.
/// </summary>
public static partial class Tunables
{
    private const string AreaPlacementKeyAudit = "Placement";

    public static readonly Tunable<int> PlacementKeyAuditSlotSharePct = Int(
        "placement.key_audit_slot_share_pct", AreaPlacementKeyAudit, "Question audit: key position limit",
        "The question bank audit flags a module or band when one option position holds more than this share of the correct answers. Measured in the stored option order; every candidate sees the options in a different, shuffled order. Default 40, valid range 20 to 100.",
        40, 20, 100, "%");

    public static readonly Tunable<int> PlacementKeyAuditSlotMinItems = Int(
        "placement.key_audit_slot_min_items", AreaPlacementKeyAudit, "Question audit: items needed for the position check",
        "The key position check is only applied to a module or band with at least this many keyed items; a smaller group says nothing reliable. Default 12, valid range 4 to 500.",
        12, 4, 500, "items");

    public static readonly Tunable<int> PlacementKeyAuditLengthTolerancePct = Int(
        "placement.key_audit_length_tolerance_pct", AreaPlacementKeyAudit, "Question audit: comparable length",
        "The correct answer counts as a similar length to the other options when it is within this share of the average option length. Default 10, valid range 1 to 50.",
        10, 1, 50, "%");

    public static readonly Tunable<int> PlacementKeyAuditMuchLongerPct = Int(
        "placement.key_audit_much_longer_pct", AreaPlacementKeyAudit, "Question audit: much longer key",
        "An item is flagged when its correct answer is the longest option and at least this much longer than the average of the other options. Default 30, valid range 5 to 300.",
        30, 5, 300, "%");

    public static readonly Tunable<int> PlacementKeyAuditMinOptionWords = Int(
        "placement.key_audit_min_option_words", AreaPlacementKeyAudit, "Question audit: shortest option the cue checks read",
        "The length and word-list cue checks only read options with at least this many words, so single-word grammar options are not compared. Default 4, valid range 1 to 20.",
        4, 1, 20, "words");

    public static readonly Tunable<int> PlacementKeyAuditFlagCap = Int(
        "placement.key_audit_flag_cap", AreaPlacementKeyAudit, "Question audit: flagged items listed",
        "How many of the most flagged items the audit lists by id. The totals always count every flagged item. Default 40, valid range 5 to 500.",
        40, 5, 500, "items");

    public static readonly Tunable<IReadOnlyList<string>> PlacementKeyAuditHedgeWords = Csv(
        "placement.key_audit_hedge_words", AreaPlacementKeyAudit, "Question audit: hedge words",
        "Comma-separated words and phrases that make a statement cautious. The audit compares how often the correct answer and the wrong answers contain one; a correct answer that is the only hedged option is a cue.",
        "may,might,can,could,often,usually,sometimes,tend,tends,generally,partly,somewhat,likely,perhaps,possibly,probably,appear,appears,seem,seems,rather,mostly,typically,not always,not necessarily");

    public static readonly Tunable<IReadOnlyList<string>> PlacementKeyAuditAbsoluteWords = Csv(
        "placement.key_audit_absolute_words", AreaPlacementKeyAudit, "Question audit: absolute words",
        "Comma-separated words and phrases that make a statement extreme. A correct answer without one while two or more wrong answers have one is a cue.",
        "always,never,all,every,everyone,everything,everywhere,nobody,nothing,none,no one,completely,entirely,totally,only,clearly,immediately,impossible");
}
