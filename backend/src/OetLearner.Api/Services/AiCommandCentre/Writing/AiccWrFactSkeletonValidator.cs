using System.Globalization;
using System.Text.RegularExpressions;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

/// <summary>WRITE-CN-02: the deterministic checks on a fact skeleton before case notes are rendered from it: date order, age against date of
/// birth, treatment chronology, dose + unit + frequency presence, the writer's professional scope and duplicate identifiers. Pure and fast.
/// Every finding is an engine integrity check on the generated data (AUTHORING_INTEGRITY), not a marking rule.</summary>
public static class AiccWrFactSkeletonValidator
{
    public static readonly IReadOnlySet<string> AllowedDoseUnits = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "mg", "mcg", "µg", "μg", "ug", "g", "kg", "mL", "ml", "L", "units", "unit", "IU", "%", "mmol", "drops", "puffs", "tablets", "tablet", "mg/kg", "mcg/kg",
    };

    private static readonly string[] PlannedKinds = ["planned", "appointment", "follow_up", "followup", "scheduled", "future", "referral_appointment"];

    private static readonly Dictionary<string, string[]> RoleKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Medicine"] = ["doctor", "physician", "registrar", "resident", "general practitioner", "gp", "consultant", "surgeon", "intern", "medical officer", "dr "],
        ["Nursing"] = ["nurse", "midwife", "nursing"],
        ["Pharmacy"] = ["pharmacist", "pharmacy"],
        ["Physiotherapy"] = ["physiotherapist", "physio", "physical therapist"],
        ["Dentistry"] = ["dentist", "dental", "orthodontist"],
        // The other professions of the QA review (6 Dec 2026): without a row the writer's role was never checked for them. A word is matched inside the role, so each is a stem.
        ["Radiography"] = ["radiographer", "radiography", "sonographer"],
        ["Dietetics"] = ["dietitian", "dietician", "dietetic"],
        ["OccupationalTherapy"] = ["occupational therap"],
        ["Optometry"] = ["optometrist", "optometry", "optician"],
        ["Podiatry"] = ["podiatrist", "podiatry", "chiropodist"],
        ["SpeechPathology"] = ["speech patholog", "speech and language", "speech language", "speech therap"],
        ["Veterinary"] = ["veterinar", "vet "],
    };

    // Long-interval dosing ("every three months", "monthly") is a real frequency the glossary, built for daily dosing, does not list.
    private static readonly Regex LongInterval = new(
        @"\b(?:fortnightly|monthly|quarterly|annually|yearly|(?:every|each)\s+(?:(?:other|\d{1,2}|[a-z]+)\s+)?(?:weeks?|months?|years?))\b", RegexOptions.IgnoreCase);

    public static bool TryDate(string? value, out DateOnly date)
        => DateOnly.TryParseExact(value?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    // A medicine date is only as precise as the record: yyyy-mm or yyyy is a real date, and forcing a day made the generator invent one.
    private static bool TryPeriod(string value, out DateOnly first, out DateOnly last)
    {
        foreach (var (format, months) in new[] { ("yyyy-MM-dd", 0), ("yyyy-MM", 1), ("yyyy", 12) })
        {
            if (!DateOnly.TryParseExact(value.Trim(), format, CultureInfo.InvariantCulture, DateTimeStyles.None, out first)) continue;
            last = months == 0 ? first : first.AddMonths(months).AddDays(-1);
            return true;
        }
        first = last = default;
        return false;
    }

    public static int AgeOn(DateOnly dateOfBirth, DateOnly on)
    {
        var age = on.Year - dateOfBirth.Year;
        if (on < dateOfBirth.AddYears(age)) age--;
        return age;
    }

    private static AiccValidationIssue Issue(string severity, string category, string anchor, string quote, string message)
        => new(severity, category, anchor, quote, AiccWrConstants.Tag(AiccWrConstants.ClassIntegrity, message));

    public static IReadOnlyList<AiccValidationIssue> Validate(AiccWrSkeleton? skeleton, string? letterType, string? profession, string? writerRoleFallback = null)
    {
        var issues = new List<AiccValidationIssue>();
        if (skeleton is null)
        {
            issues.Add(Issue(AiccSeverities.High, "inconsistency", "factSkeleton", "", "The fact skeleton is missing, so no date, age or dose can be checked."));
            return issues;
        }

        // Duplicate identifiers across every list: one identifier names one fact.
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        void CheckId(string id, string anchor)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                issues.Add(Issue(AiccSeverities.High, "inconsistency", anchor, "", "An item has no id."));
                return;
            }

            if (!seen.TryAdd(id, anchor))
                issues.Add(Issue(AiccSeverities.High, "inconsistency", anchor, id, $"The id '{id}' is used twice (first at {seen[id]})."));
        }

        for (var i = 0; i < skeleton.Events.Count; i++) CheckId(skeleton.Events[i].Id, $"factSkeleton.events[{i}].id");
        for (var i = 0; i < skeleton.Medications.Count; i++) CheckId(skeleton.Medications[i].Id, $"factSkeleton.medications[{i}].id");
        for (var i = 0; i < skeleton.Findings.Count; i++) CheckId(skeleton.Findings[i].Id, $"factSkeleton.findings[{i}].id");

        DateOnly? letterDate = null;
        if (string.IsNullOrWhiteSpace(skeleton.LetterDate))
            issues.Add(Issue(AiccSeverities.Medium, "inconsistency", "factSkeleton.letterDate", "", "There is no letter date (yyyy-mm-dd), so ages and event order cannot be checked against it."));
        else if (TryDate(skeleton.LetterDate, out var ld)) letterDate = ld;
        else issues.Add(Issue(AiccSeverities.High, "inconsistency", "factSkeleton.letterDate", skeleton.LetterDate!, "The letter date is not a valid yyyy-mm-dd date."));

        // Events: valid dates, chronological order, nothing documented after the letter date unless it is planned.
        DateOnly? previous = null;
        DateOnly? admission = null;
        DateOnly? discharge = null;
        var latestDocumented = (DateOnly?)null;
        for (var i = 0; i < skeleton.Events.Count; i++)
        {
            var e = skeleton.Events[i];
            var anchor = $"factSkeleton.events[{i}].date";
            if (string.IsNullOrWhiteSpace(e.Date))
            {
                issues.Add(Issue(AiccSeverities.Medium, "inconsistency", anchor, "", $"Event {e.Id} has no date."));
                continue;
            }

            if (!TryDate(e.Date, out var d))
            {
                issues.Add(Issue(AiccSeverities.High, "inconsistency", anchor, e.Date!, $"Event {e.Id} has a date that is not a valid yyyy-mm-dd date."));
                continue;
            }

            var planned = PlannedKinds.Any(k => e.Kind.Contains(k, StringComparison.Ordinal));
            if (!planned)
            {
                if (letterDate is { } l && d > l)
                    issues.Add(Issue(AiccSeverities.High, "inconsistency", anchor, e.Date!, $"Event {e.Id} is dated after the letter date ({skeleton.LetterDate}) but is not a planned event."));
                if (previous is { } p && d < p)
                    issues.Add(Issue(AiccSeverities.Medium, "inconsistency", anchor, e.Date!, $"Event {e.Id} is earlier than the event before it: the timeline is not in date order."));
                previous = d;
                if (latestDocumented is null || d > latestDocumented) latestDocumented = d;
            }

            if (e.Kind.Contains("admission", StringComparison.Ordinal) && admission is null) admission = d;
            if (e.Kind.Contains("discharge", StringComparison.Ordinal) && discharge is null) discharge = d;
        }

        if (admission is { } a && discharge is { } dis && dis < a)
            issues.Add(Issue(AiccSeverities.High, "inconsistency", "factSkeleton.events", "", "The discharge is dated before the admission."));
        if (skeleton.Events.Count == 0)
            issues.Add(Issue(AiccSeverities.Medium, "inconsistency", "factSkeleton.events", "", "There is no event timeline."));
        if (string.Equals(letterType, WritingLetterTypeTaxonomy.Discharge, StringComparison.OrdinalIgnoreCase) && (admission is null || discharge is null))
            issues.Add(Issue(AiccSeverities.Medium, "inconsistency", "factSkeleton.events", "",
                "A discharge letter needs both an admission and a discharge event; without them the letter type does not match the facts."));

        // Patient identity and age against the date of birth at the letter date.
        var reference = letterDate ?? latestDocumented;
        var p0 = skeleton.Patient;
        if (string.IsNullOrWhiteSpace(p0.DateOfBirth) && p0.Age is null)
            issues.Add(Issue(AiccSeverities.Medium, "inconsistency", "factSkeleton.patient", "", "The patient has neither a date of birth nor an age."));
        DateOnly? dob = null;
        if (!string.IsNullOrWhiteSpace(p0.DateOfBirth))
        {
            if (TryDate(p0.DateOfBirth, out var parsedDob)) dob = parsedDob;
            else issues.Add(Issue(AiccSeverities.High, "inconsistency", "factSkeleton.patient.dateOfBirth", p0.DateOfBirth!, "The date of birth is not a valid yyyy-mm-dd date."));
        }

        if (p0.Age is { } stated && (stated < 0 || stated > 120))
            issues.Add(Issue(AiccSeverities.High, "inconsistency", "factSkeleton.patient.age", stated.ToString(CultureInfo.InvariantCulture), "The age is outside 0 to 120."));
        if (dob is { } birth && reference is { } onDate)
        {
            if (birth > onDate)
                issues.Add(Issue(AiccSeverities.High, "inconsistency", "factSkeleton.patient.dateOfBirth", p0.DateOfBirth!, "The date of birth is after the letter date."));
            else if (p0.Age is { } given && given != AgeOn(birth, onDate))
                issues.Add(Issue(AiccSeverities.High, "inconsistency", "factSkeleton.patient.age", given.ToString(CultureInfo.InvariantCulture),
                    $"The stated age ({given}) does not match the date of birth ({p0.DateOfBirth}) on {onDate:yyyy-MM-dd}, which gives {AgeOn(birth, onDate)}."));
        }

        // Treatment chronology and the dose + unit + frequency of every medicine.
        for (var i = 0; i < skeleton.Medications.Count; i++)
        {
            var m = skeleton.Medications[i];
            var at = $"factSkeleton.medications[{i}]";
            if (string.IsNullOrWhiteSpace(m.Name)) issues.Add(Issue(AiccSeverities.High, "inconsistency", $"{at}.name", "", "A medicine has no name."));

            if (string.IsNullOrWhiteSpace(m.Dose))
                issues.Add(Issue(AiccSeverities.High, "inconsistency", $"{at}.dose", m.Name, $"{m.Name} has no dose."));
            else if (!decimal.TryParse(m.Dose.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var dose) || dose <= 0)
                issues.Add(Issue(AiccSeverities.High, "inconsistency", $"{at}.dose", m.Dose!, $"The dose of {m.Name} is not a positive number."));

            if (string.IsNullOrWhiteSpace(m.Unit))
                issues.Add(Issue(AiccSeverities.High, "inconsistency", $"{at}.unit", m.Name, $"The dose of {m.Name} has no unit."));
            else if (!AllowedDoseUnits.Contains(m.Unit.Trim()))
                issues.Add(Issue(AiccSeverities.Medium, "inconsistency", $"{at}.unit", m.Unit!, $"The unit '{m.Unit}' for {m.Name} is not a recognised dose unit."));

            if (string.IsNullOrWhiteSpace(m.Frequency))
                issues.Add(Issue(AiccSeverities.High, "inconsistency", $"{at}.frequency", m.Name, $"{m.Name} has no frequency."));
            else if (ClinicalAbbreviationGlossary.FindFrequencies(m.Frequency).Count == 0 && !LongInterval.IsMatch(m.Frequency))
                issues.Add(Issue(AiccSeverities.Medium, "inconsistency", $"{at}.frequency", m.Frequency!, $"The frequency '{m.Frequency}' for {m.Name} is not one the clinical glossary recognises."));

            DateOnly? start = null;
            DateOnly? stop = null;
            if (!string.IsNullOrWhiteSpace(m.StartDate))
            {
                if (TryPeriod(m.StartDate, out var sd, out _)) start = sd;
                else issues.Add(Issue(AiccSeverities.High, "inconsistency", $"{at}.startDate", m.StartDate!, $"The start date of {m.Name} is not a valid yyyy-mm-dd, yyyy-mm or yyyy date."));
            }

            if (!string.IsNullOrWhiteSpace(m.StopDate))
            {
                if (TryPeriod(m.StopDate, out _, out var ed)) stop = ed;
                else issues.Add(Issue(AiccSeverities.High, "inconsistency", $"{at}.stopDate", m.StopDate!, $"The stop date of {m.Name} is not a valid yyyy-mm-dd, yyyy-mm or yyyy date."));
            }

            if (start is { } s0 && stop is { } e0 && e0 < s0)
                issues.Add(Issue(AiccSeverities.High, "inconsistency", $"{at}.stopDate", m.StopDate!, $"{m.Name} is stopped before it was started."));
            if (start is { } s1 && letterDate is { } l1 && s1 > l1 && m.Status != "planned")
                issues.Add(Issue(AiccSeverities.High, "inconsistency", $"{at}.startDate", m.StartDate!, $"{m.Name} starts after the letter date but is not marked as planned."));
            if (m.Status == "stopped" && stop is null)
                issues.Add(Issue(AiccSeverities.Low, "inconsistency", $"{at}.stopDate", m.Name, $"{m.Name} is marked stopped but has no stop date."));
            if (m.Status is "current" or "new" && stop is { } e1 && letterDate is { } l2 && e1 < l2)
                issues.Add(Issue(AiccSeverities.Medium, "inconsistency", $"{at}.status", m.Name, $"{m.Name} is marked {m.Status} but was stopped before the letter date."));
        }

        for (var i = 0; i < skeleton.Findings.Count; i++)
        {
            var f = skeleton.Findings[i];
            var at = $"factSkeleton.findings[{i}]";
            if (!string.IsNullOrWhiteSpace(f.Date) && !TryDate(f.Date, out _))
                issues.Add(Issue(AiccSeverities.High, "inconsistency", $"{at}.date", f.Date!, $"The date of finding {f.Id} is not a valid yyyy-mm-dd date."));
            if (!string.IsNullOrWhiteSpace(f.Value) && string.IsNullOrWhiteSpace(f.Unit) && decimal.TryParse(f.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                issues.Add(Issue(AiccSeverities.Medium, "inconsistency", $"{at}.unit", f.Value!, $"Finding {f.Id} has a value but no unit."));
        }

        // Role and professional scope: the writer's role must belong to the profession the task is for.
        var role = skeleton.WriterRole ?? writerRoleFallback;
        var canonical = AiccWrContentReader.CanonicalProfession(profession);
        if (string.IsNullOrWhiteSpace(role))
        {
            issues.Add(Issue(AiccSeverities.Low, "inconsistency", "factSkeleton.writer.role", "", "The writer's role is not stated, so the professional scope cannot be checked."));
        }
        else if (canonical is not null && RoleKeywords.TryGetValue(canonical, out var own))
        {
            var lowered = role.ToLowerInvariant();
            var ownHit = own.Any(k => lowered.Contains(k, StringComparison.Ordinal));
            var otherHit = RoleKeywords.Where(kv => !string.Equals(kv.Key, canonical, StringComparison.OrdinalIgnoreCase))
                .Any(kv => kv.Value.Any(k => lowered.Contains(k, StringComparison.Ordinal) && k.Length > 3));
            if (!ownHit && otherHit)
                issues.Add(Issue(AiccSeverities.High, "inconsistency", "factSkeleton.writer.role", role, $"The writer's role ('{role}') belongs to a different profession than {canonical}."));
            else if (!ownHit)
                issues.Add(Issue(AiccSeverities.Low, "inconsistency", "factSkeleton.writer.role", role, $"The writer's role ('{role}') does not name a {canonical} role."));
        }

        return issues;
    }
}
