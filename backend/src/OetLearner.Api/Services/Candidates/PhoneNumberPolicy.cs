using PhoneNumbers;

namespace OetLearner.Api.Services.Candidates;

/// <summary>The one international number rule: parse with libphonenumber, store E.164 plus the ISO region.</summary>
public static class PhoneNumberPolicy
{
    private static readonly PhoneNumberUtil Util = PhoneNumberUtil.GetInstance();

    public sealed record ParsedPhone(string E164, string? CountryIso);

    /// <summary>Null when the text is not a valid number. <paramref name="defaultIso"/> only helps a number typed without a + sign.</summary>
    public static ParsedPhone? TryParse(string? raw, string? defaultIso)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try
        {
            var region = string.IsNullOrWhiteSpace(defaultIso) ? null : defaultIso.Trim().ToUpperInvariant();
            var number = Util.Parse(raw.Trim(), region);
            if (!Util.IsValidNumber(number)) return null;
            return new ParsedPhone(Util.Format(number, PhoneNumberFormat.E164), Util.GetRegionCodeForNumber(number));
        }
        catch (NumberParseException)
        {
            return null;
        }
    }
}
