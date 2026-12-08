using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

/// <summary>
/// The future digital-access entitlement of the Tutor Book "Digital edition coming soon" offer (owner brief
/// OET_Mock_Exams_and_Tutor_Book_Final_Implementation_v1.2, section 05, 8 Dec 2026). Written once, when a £45 Tutor Book
/// (plan <c>tutor-book</c>) order placed FROM THIS OFFER is paid, and kept locked until the owner releases the digital edition
/// (tunable <c>tutor_book.digital_released</c>). One row per learner (<see cref="UserId"/> is unique), so a learner can never
/// hold two. It grants nothing today: no reader, no AI, no credits; the paper Tutor Book access of the purchase is unchanged.
/// Earlier Tutor Book buyers are not given one (a separate owner decision).
/// </summary>
[Index(nameof(UserId), IsUnique = true)]
[Index(nameof(QuoteId))]
[Index(nameof(CreatedAt))]
public class TutorBookDigitalReservation
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    /// <summary>The paid order (quote) that recorded the entitlement.</summary>
    [MaxLength(64)]
    public string QuoteId { get; set; } = default!;

    /// <summary>The Tutor Book subscription of that order, when known.</summary>
    [MaxLength(64)]
    public string? SubscriptionId { get; set; }

    [MaxLength(64)]
    public string PlanCode { get; set; } = default!;

    /// <summary>The offer the order came from: always <c>tutorbook-digital</c> today.</summary>
    [MaxLength(64)]
    public string OfferCode { get; set; } = default!;

    /// <summary>What the order charged in <see cref="Currency"/> (the quote total), for the admin list.</summary>
    public decimal AmountPaid { get; set; }

    [MaxLength(8)]
    public string Currency { get; set; } = "GBP";

    /// <summary>reserved (locked until launch). The digital release itself is the tunable, not a per-row change.</summary>
    [MaxLength(24)]
    public string Status { get; set; } = "reserved";

    public DateTimeOffset CreatedAt { get; set; }
}
