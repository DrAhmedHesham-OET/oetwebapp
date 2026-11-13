using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.AiCommandCentre.Playground;

/// <summary>One kind of personal or candidate data the scan found. Only masked samples and character offsets are kept: the value itself is
/// never copied into a result, a log or an audit entry.</summary>
public sealed record AiccPgPrivacyHit(string Kind, string Group, int Count, IReadOnlyList<string> MaskedSamples, IReadOnlyList<int> Positions);

public sealed record AiccPgPrivacyScan(IReadOnlyList<AiccPgPrivacyHit> Hits, bool Incomplete)
{
    public bool HasPersonal => Hits.Any(h => h.Group == AiccPgPrivacyGate.GroupPersonal);

    public bool HasCandidateIdentifiers => Hits.Any(h => h.Group == AiccPgPrivacyGate.GroupCandidate);

    /// <summary>An email address or a phone number: someone's contact details. Never waived by the anonymised declaration alone.</summary>
    public bool HasContactDetails => Hits.Any(h => h.Kind is AiccPgPrivacyGate.KindEmail or AiccPgPrivacyGate.KindPhone);

    /// <summary>A payment-card-like or national-ID-like number. These are never allowed in the Playground, with or without a declaration or an approval.</summary>
    public bool HasForbidden => Hits.Any(h => h.Kind is AiccPgPrivacyGate.KindCard or AiccPgPrivacyGate.KindNationalId);

    /// <summary>Candidate identifiers and contact details need a current Super Admin approval bound to the exact input, on top of the anonymised declaration.</summary>
    public bool NeedsApproval => HasCandidateIdentifiers || HasContactDetails;
}

/// <summary>What the gate decided. <c>Allowed</c> false always carries the error code and a plain-language message that says what to do.</summary>
public sealed record AiccPgPrivacyDecision(bool Allowed, bool CandidateData, bool NeedsAnonymisedConfirmation, bool NeedsSuperAdminApproval, string? Code, string Message);

/// <summary>
/// The pure half of the Playground privacy rule (spec section 12 and AT-X1): candidate scripts, recordings and personal information must not
/// feed the Playground or any dataset without anonymisation, consent and Super Admin approval.
///
/// The scan looks for patterns only (email addresses, phone numbers, long digit strings, national-ID-like numbers, payment-card-like numbers and
/// candidate or attempt identifiers). It cannot recognise a name or a free-text story, so it is a safety net behind the administrator's own
/// declaration, never a replacement for it. No input text is stored anywhere: a run keeps its ledger entry and a SHA-256 fingerprint of the input.
/// </summary>
public static class AiccPgPrivacyGate
{
    public const string GroupPersonal = "personal";
    public const string GroupCandidate = "candidate_identifier";

    public const string KindEmail = "email_address";
    public const string KindPhone = "phone_number";
    public const string KindLongDigits = "long_digit_string";
    public const string KindNationalId = "national_id_like";
    public const string KindCard = "payment_card_like";
    public const string KindIdDocument = "id_document_like";
    public const string KindAttemptId = "attempt_identifier";

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);

    private static readonly Regex EmailPattern = new(
        @"[A-Za-z0-9._%+\-]{1,64}@[A-Za-z0-9\-]{1,63}(?:\.[A-Za-z0-9\-]{1,63}){1,5}", RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex PhoneInternationalPattern = new(
        @"\+\d[\d \-().]{7,18}\d", RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex PhoneGroupedPattern = new(
        @"(?<![\w.\-+@])\(?\d{2,5}\)?[ \-]\d{3,5}[ \-]\d{3,6}(?![\w@])", RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex LongDigitsPattern = new(
        @"(?<![\w.\-+@])\d{9,}(?![\w@])", RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex UkNationalInsurancePattern = new(
        @"\b[A-CEGHJ-PR-TW-Z]{2}\s?\d{2}\s?\d{2}\s?\d{2}\s?[A-D]\b", RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex UsSocialSecurityPattern = new(
        @"(?<![\w\-])\d{3}-\d{2}-\d{4}(?![\w\-])", RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex IdDocumentPattern = new(
        @"\b[A-Z]{1,2}\d{7,9}\b", RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex DashedGuidPattern = new(
        @"\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b", RegexOptions.CultureInvariant, MatchTimeout);

    // Attempt ids on this platform look like "wa-" or "la-" followed by 32 hex characters.
    private static readonly Regex PrefixedAttemptIdPattern = new(
        @"\b[a-z]{1,4}-[0-9a-f]{32}\b", RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex KeywordIdPattern = new(
        @"\b(?:attempt|learner|candidate|submission|user|account)[ _\-]?(?:id|identifier|no|number|ref)\b\s*[:=#]?\s*(?=[A-Za-z0-9\-_]*\d)[A-Za-z0-9\-_]{6,}",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, MatchTimeout);

    /// <summary>Scans text. With <paramref name="flagIdentifiers"/> false the candidate or attempt identifier patterns are skipped (used for QA case text,
    /// where an asset or version id is legitimate and only personal data must be refused).</summary>
    public static AiccPgPrivacyScan Scan(string? text, bool flagIdentifiers = true)
    {
        if (string.IsNullOrEmpty(text)) return new AiccPgPrivacyScan(Array.Empty<AiccPgPrivacyHit>(), false);

        var (found, incomplete) = Collect(text, flagIdentifiers);
        var hits = new List<AiccPgPrivacyHit>();
        foreach (var pair in found.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var group = pair.Key == KindAttemptId ? GroupCandidate : GroupPersonal;
            var samples = pair.Value.Select(v => Mask(v.Value)).Distinct(StringComparer.Ordinal).Take(3).ToList();
            var positions = pair.Value.Select(v => v.Key).OrderBy(i => i).Take(5).ToList();
            hits.Add(new AiccPgPrivacyHit(pair.Key, group, pair.Value.Count, samples, positions));
        }

        return new AiccPgPrivacyScan(hits, incomplete);
    }

    /// <summary>True when <paramref name="output"/> holds a personal-data or candidate-identifier match whose exact value does not also appear in <paramref name="approvedInput"/>
    /// (or when the scan of the output could not finish). A model output reviewed under an approval that covers only the task must not smuggle in new personal data. The matched
    /// values are compared in memory and never copied into a result, a log or an audit entry.</summary>
    public static bool HasUnseenData(string? output, string? approvedInput)
    {
        if (string.IsNullOrEmpty(output)) return false;
        var (found, incomplete) = Collect(output, flagIdentifiers: true);
        if (incomplete) return true;
        var known = approvedInput ?? "";
        return found.Values.Any(list => list.Any(v => known.IndexOf(v.Value, StringComparison.Ordinal) < 0));
    }

    private static (Dictionary<string, List<KeyValuePair<int, string>>> Found, bool Incomplete) Collect(string text, bool flagIdentifiers)
    {
        var found = new Dictionary<string, List<KeyValuePair<int, string>>>(StringComparer.Ordinal);
        var incomplete = false;

        void Record(string kind, Match match)
        {
            if (!found.TryGetValue(kind, out var list))
            {
                list = new List<KeyValuePair<int, string>>();
                found[kind] = list;
            }

            list.Add(new KeyValuePair<int, string>(match.Index, match.Value));
        }

        try
        {
            foreach (Match email in EmailPattern.Matches(text)) Record(KindEmail, email);
            foreach (Match intl in PhoneInternationalPattern.Matches(text))
                if (LooksLikePhone(intl.Value)) Record(KindPhone, intl);
            foreach (Match grouped in PhoneGroupedPattern.Matches(text))
                if (LooksLikePhone(grouped.Value)) Record(KindPhone, grouped);
            foreach (Match digits in LongDigitsPattern.Matches(text)) Record(ClassifyDigits(digits.Value), digits);
            foreach (Match nino in UkNationalInsurancePattern.Matches(text)) Record(KindNationalId, nino);
            foreach (Match ssn in UsSocialSecurityPattern.Matches(text)) Record(KindNationalId, ssn);
            foreach (Match idDoc in IdDocumentPattern.Matches(text)) Record(KindIdDocument, idDoc);

            if (flagIdentifiers)
            {
                // Several patterns can match the same identifier ("attempt id: <guid>"), so overlapping matches count once.
                var identifiers = new List<Match>();
                foreach (Match dashed in DashedGuidPattern.Matches(text)) identifiers.Add(dashed);
                foreach (Match prefixed in PrefixedAttemptIdPattern.Matches(text)) identifiers.Add(prefixed);
                foreach (Match keyword in KeywordIdPattern.Matches(text)) identifiers.Add(keyword);

                var coveredUntil = -1;
                foreach (var identifier in identifiers.OrderBy(x => x.Index).ThenByDescending(x => x.Length))
                {
                    if (identifier.Index < coveredUntil) continue;
                    Record(KindAttemptId, identifier);
                    coveredUntil = identifier.Index + identifier.Length;
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            incomplete = true;
        }

        return (found, incomplete);
    }

    /// <summary>Joins the scans of several texts into one (kinds are summed; samples and offsets are taken from the first texts).</summary>
    public static AiccPgPrivacyScan ScanAll(IEnumerable<string?> texts, bool flagIdentifiers = true)
        => Scan(string.Join('\n', texts.Where(t => !string.IsNullOrEmpty(t))), flagIdentifiers);

    /// <summary>The rule. Payment-card-like and national-ID-like numbers are never allowed. Other personal-data patterns, candidate identifiers or a declaration of candidate
    /// material block the run unless the administrator confirms the input is anonymised. Candidate data (identifiers, email addresses, phone numbers or a declaration) also needs
    /// a current Super Admin approval bound to this exact input.</summary>
    public static AiccPgPrivacyDecision Decide(AiccPgPrivacyScan scan, bool declaredAnonymised, bool declaredCandidateMaterial, bool hasApprovedApproval)
    {
        var candidate = scan.NeedsApproval || declaredCandidateMaterial;
        var found = scan.Hits.Count == 0
            ? "none"
            : string.Join(", ", scan.Hits.Select(h => $"{Describe(h.Kind)} x{h.Count}"));

        if (scan.Incomplete)
        {
            return new AiccPgPrivacyDecision(false, candidate, false, false, "aicc_pg_scan_incomplete",
                "The privacy scan could not finish on this input (it took too long). Shorten the input or split it, then try again. Nothing was sent to a provider.");
        }

        if (scan.HasForbidden)
        {
            return new AiccPgPrivacyDecision(false, candidate, false, false, "aicc_pg_privacy_never_allowed",
                $"The input contains a payment-card-like or national-ID-like number ({found}). These are never allowed in the Playground, even when the input is declared anonymised or approved. " +
                "Remove them and try again. Nothing was sent to a provider.");
        }

        if ((scan.Hits.Count > 0 || declaredCandidateMaterial) && !declaredAnonymised)
        {
            var why = scan.Hits.Count > 0
                ? $"The input looks as if it contains personal or candidate data ({found})."
                : "You declared that the input contains candidate material.";
            return new AiccPgPrivacyDecision(false, candidate, true, false, "aicc_pg_privacy_unanonymised",
                why + " Candidate scripts, recordings and personal information must not be used in the Playground unless they are anonymised. " +
                "Remove or replace the data, then confirm 'this input is anonymised'. Nothing was sent to a provider.");
        }

        if (candidate && !hasApprovedApproval)
        {
            return new AiccPgPrivacyDecision(false, true, false, true, "aicc_pg_candidate_data_needs_approval",
                "This input is candidate data (even though it is anonymised), so a Super Admin must approve using it first. " +
                "Request approval below, state the consent and anonymisation basis, and run again once it is approved. Nothing was sent to a provider.");
        }

        var note = scan.Hits.Count > 0 ? $" Found: {found}; you confirmed the input is anonymised." : "";
        return new AiccPgPrivacyDecision(true, candidate, false, false, null, "The privacy gate allows this input." + note);
    }

    public static string Describe(string kind) => kind switch
    {
        KindEmail => "email address",
        KindPhone => "phone number",
        KindLongDigits => "long number that could be an identifier",
        KindNationalId => "national-ID-like number",
        KindCard => "payment-card-like number",
        KindIdDocument => "ID-document-like code",
        KindAttemptId => "candidate or attempt identifier",
        _ => kind,
    };

    public static string Mask(string value)
    {
        var v = value.Trim();
        if (v.Length <= 4) return new string('*', v.Length);
        var keep = v.Length >= 12 ? 2 : 1;
        return v[..keep] + new string('*', Math.Min(8, v.Length - keep * 2)) + v[^keep..];
    }

    private static bool LooksLikePhone(string value)
    {
        var digits = value.Count(char.IsDigit);
        return value.StartsWith('+') ? digits is >= 9 and <= 15 : digits is >= 10 and <= 14;
    }

    private static string ClassifyDigits(string digits)
    {
        if (digits.Length == 14 && (digits[0] == '2' || digits[0] == '3')) return KindNationalId;
        if (digits.Length is >= 13 and <= 19 && Luhn(digits)) return KindCard;
        return KindLongDigits;
    }

    private static bool Luhn(string digits)
    {
        var sum = 0;
        var doubleIt = false;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var n = digits[i] - '0';
            if (doubleIt)
            {
                n *= 2;
                if (n > 9) n -= 9;
            }

            sum += n;
            doubleIt = !doubleIt;
        }

        return sum % 10 == 0;
    }
}
