using System.Text.Json;
using System.Text.RegularExpressions;
using OetLearner.Api.Contracts;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// An order bought for ANOTHER candidate (owner brief 13 Nov 2026: "a buyer may also be purchasing for a friend ... record the
/// intended beneficiary or safely hold items for explicit Admin assignment. Never silently give a friend's purchase to the wrong
/// account"). The order is quoted, paid, receipted and shown to admins like any other, but NOTHING is granted to the buyer's
/// account: no subscription is activated, no credit, balance or add-on is applied. An admin assigns the items to the right
/// candidate with the existing grant tools. The beneficiary lives in the quote snapshot's <c>validation</c> bag
/// (<c>forOtherCandidate</c>, <c>beneficiary</c>), so it is immutable once the order is priced and needs no table.
/// </summary>
public static class CartBeneficiary
{
    public sealed record Details(string Name, string Email, string? Note);

    private static readonly Regex EmailShape = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

    /// <summary>Validates what the buyer typed. Null when the order is for the buyer; throws a plain validation error otherwise.</summary>
    public static Details? Validate(CartBeneficiaryInput? input, string? buyerEmail)
    {
        if (input is null || (string.IsNullOrWhiteSpace(input.Name) && string.IsNullOrWhiteSpace(input.Email)))
        {
            return null;
        }

        var name = input.Name?.Trim() ?? string.Empty;
        var email = input.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        if (name.Length < 2 || name.Length > 120 || !EmailShape.IsMatch(email) || email.Length > 200)
        {
            throw ApiException.Validation(
                "beneficiary_details_required",
                "To buy for another candidate, enter their full name and e-mail address.",
                [new ApiFieldError("beneficiaryEmail", "required", "Enter the candidate's name and a valid e-mail address, or untick \"This order is for another candidate\".")]);
        }

        // The buyer's own address means the order is simply theirs.
        if (!string.IsNullOrWhiteSpace(buyerEmail) && string.Equals(email, buyerEmail.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var note = input.Note?.Trim();
        if (note is { Length: > 500 }) note = note[..500];
        return new Details(name, email, string.IsNullOrWhiteSpace(note) ? null : note);
    }

    /// <summary>The beneficiary saved on a priced order, or null when the order is for the buyer.</summary>
    public static Details? FromQuote(BillingQuote? quote)
    {
        if (quote is null || string.IsNullOrWhiteSpace(quote.SnapshotJson)) return null;
        try
        {
            using var document = JsonDocument.Parse(quote.SnapshotJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var top in document.RootElement.EnumerateObject())
            {
                if (!string.Equals(top.Name, "validation", StringComparison.OrdinalIgnoreCase) || top.Value.ValueKind != JsonValueKind.Object) continue;
                foreach (var field in top.Value.EnumerateObject())
                {
                    if (!string.Equals(field.Name, "beneficiary", StringComparison.OrdinalIgnoreCase) || field.Value.ValueKind != JsonValueKind.Object) continue;
                    string? Read(string key)
                    {
                        foreach (var part in field.Value.EnumerateObject())
                        {
                            if (string.Equals(part.Name, key, StringComparison.OrdinalIgnoreCase) && part.Value.ValueKind == JsonValueKind.String)
                            {
                                return part.Value.GetString();
                            }
                        }

                        return null;
                    }

                    var name = Read("name");
                    var email = Read("email");
                    return string.IsNullOrWhiteSpace(email) ? null : new Details(name ?? email, email, Read("note"));
                }
            }
        }
        catch (JsonException)
        {
            // An unreadable snapshot is treated as "for the buyer"; the order then fails closed on the quote elsewhere.
        }

        return null;
    }

    public static bool IsForOther(BillingQuote? quote) => FromQuote(quote) is not null;
}
