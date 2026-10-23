using System.ComponentModel.DataAnnotations;

namespace OetLearner.Api.Domain;

/// <summary>
/// The Free Sami Trial ledger (owner order D-016, 19 Oct 2026): one row per learner who has used the introductory,
/// lifetime, TEXT-ONLY allowance of <see cref="DefaultLimit"/> messages while on no paid package.
///
/// <para>
/// This is a commercial trial entitlement, exactly like <see cref="FreeSampleClaim"/>. It counts the LEARNER's
/// submitted messages (one each; Sami's reply costs nothing). It is not a token quota: it never touches
/// <c>AiQuotaCounter</c>, <c>MonthlyTokenCap</c> or <c>DailyTokenCap</c>, and usage is still recorded in
/// <c>AiUsageRecord</c> for reporting only.
/// </para>
///
/// <para>
/// The row is created on the first trial message. <see cref="ConvertedAt"/> is stamped lazily, the first time the
/// access resolver sees a package that includes Sami; conversion ends the restriction but never deletes the row, so
/// the admin view can show "Converted" and which package did it. Purged with the account by
/// <c>UserHardDeleteService</c> (the column is named <c>UserId</c>).
/// </para>
/// </summary>
public class CompanionFreeTrial
{
    /// <summary>The introductory allowance: 10 learner messages, once, for life. Admin tunable
    /// <c>sami.free_trial_messages</c>; a learner's own row keeps the limit it was created with.</summary>
    public static int DefaultLimit => OetLearner.Api.Services.TunableConfig.Tunables.SamiFreeTrialMessages.Value;

    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    /// <summary>References <see cref="LearnerUser.Id"/>. Unique: one trial per learner.</summary>
    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    /// <summary>Learner messages counted so far (never above <see cref="MessageLimit"/>).</summary>
    public int MessagesUsed { get; set; }

    public int MessageLimit { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? FirstMessageAt { get; set; }

    /// <summary>When the last free message was used. Cleared if a refund brings the count back under the limit.</summary>
    public DateTimeOffset? ExhaustedAt { get; set; }

    /// <summary>When a package that includes Sami was first seen on the account.</summary>
    public DateTimeOffset? ConvertedAt { get; set; }

    [MaxLength(64)]
    public string? ConvertedPlanCode { get; set; }

    [MaxLength(128)]
    public string? ConvertedPlanName { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Optimistic-concurrency token, bumped on every counted message.</summary>
    [ConcurrencyCheck]
    public int Version { get; set; }
}
