using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

/// <summary>
/// The kind of a credit/promotional grant. The dashboard reports API credits and Cloud Session Credits
/// <b>separately</b> and never mixes them (owner directive 2026-10-15): an <see cref="ApiCredit"/> grant is
/// spendable on paid API calls and drives the runtime credit guard; a <see cref="SessionCredit"/> grant is a
/// distinct balance that must never enter the API-credit total or the guard.
/// </summary>
public static class AiCreditGrantKinds
{
    /// <summary>Spendable paid-API credit (e.g. the $200 monthly Anthropic API credit on Max 20x).</summary>
    public const string ApiCredit = "api_credit";

    /// <summary>Cloud Session Credits (e.g. the separate $250 Claude Cloud Session Credits). Never mixed into API credits.</summary>
    public const string SessionCredit = "session_credit";

    public static bool IsKnown(string? kind) => kind is ApiCredit or SessionCredit;
}

/// <summary>
/// A manually-entered credit/promotional grant for one AI provider (owner directive 2026-10-09,
/// phase 2; extended 2026-10-15 with kind, expiry and renewal).
/// Providers do not expose prepaid balances over an API (Anthropic and OpenAI both have
/// no balance endpoint — verified 2026-10-09), so the operator types the grant here when credits
/// arrive (e.g. "$200 monthly Anthropic API credit" or the separate "$250 Claude Cloud Session Credits")
/// and the dashboard computes
/// <c>remaining = GrantUsd − internally-tracked spend on that provider since StartsAt</c>.
///
/// <para>This is deliberately a computed figure: the dashboard labels it "computed internally",
/// never "verified by the provider". Deleting a row is part of the audit trail via
/// <c>AuditEvents</c>; rows are never silently edited — corrections add a new row.</para>
///
/// <para><see cref="Kind"/> keeps API credits and Cloud Session Credits apart. <see cref="ExpiresAt"/> and
/// <see cref="RenewalMonths"/> describe a recurring allocation (e.g. $200/month): the renewal worker rolls the
/// allocation forward, and the dashboard shows the next verified renewal/expiry date.</para>
/// </summary>
[Index(nameof(ProviderCode), nameof(Kind), nameof(StartsAt))]
public class AiCreditGrant
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    /// <summary><see cref="AiProvider.Code"/> the grant belongs to (e.g. <c>anthropic</c>).</summary>
    [MaxLength(64)]
    public string ProviderCode { get; set; } = default!;

    /// <summary>
    /// <see cref="AiCreditGrantKinds"/>: <c>api_credit</c> (default) or <c>session_credit</c>. API credits and
    /// Cloud Session Credits are reported separately and are never summed together.
    /// </summary>
    [MaxLength(32)]
    public string Kind { get; set; } = AiCreditGrantKinds.ApiCredit;

    /// <summary>Credit amount in USD as entered by the operator.</summary>
    public decimal GrantUsd { get; set; }

    /// <summary>Spend on the provider before this instant does not count against the grant.</summary>
    public DateTimeOffset StartsAt { get; set; }

    /// <summary>
    /// When this allocation expires, if the operator knows it. <c>null</c> = no expiry entered; the dashboard
    /// shows "Unknown" rather than inventing a date. Never provider-verified.
    /// </summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    /// <summary>
    /// For a recurring allocation (e.g. the $200/month Max 20x API credit), the number of months between
    /// renewals. <c>null</c> = one-off grant. The renewal worker rolls the allocation forward on this cadence.
    /// </summary>
    public int? RenewalMonths { get; set; }

    /// <summary>The Claude Console organization this grant was confirmed in (operator-entered, never fetched).</summary>
    [MaxLength(128)]
    public string? ConsoleOrganization { get; set; }

    /// <summary>The Claude Console workspace/project the production key belongs to (operator-entered).</summary>
    [MaxLength(128)]
    public string? ConsoleProject { get; set; }

    /// <summary>The grant's own reference as shown in the Console, when it shows one (operator-entered).</summary>
    [MaxLength(128)]
    public string? ConsoleGrantRef { get; set; }

    /// <summary>
    /// The organization-credit balance an operator read in the Claude Console at <see cref="ConsoleBalanceAt"/>. The
    /// only provider-confirmed figure we can hold: once set, the remaining balance is this reading minus the ledger's usage
    /// since it, instead of the grant minus every call since the grant began.
    /// </summary>
    public decimal? ConsoleBalanceUsd { get; set; }

    public DateTimeOffset? ConsoleBalanceAt { get; set; }

    [MaxLength(512)]
    public string? Note { get; set; }

    [MaxLength(64)]
    public string? CreatedByAdminId { get; set; }

    [MaxLength(128)]
    public string? CreatedByAdminName { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
