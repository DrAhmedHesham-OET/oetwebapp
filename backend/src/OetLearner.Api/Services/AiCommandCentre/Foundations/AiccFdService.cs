using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Foundations;

public sealed record AiccFdCheck(string Name, bool Ok, string Detail);

public sealed record AiccFdRoundTripReport(
    string Skill, string AssetId, string VersionId, int VersionNumber, bool CreatedAsset, bool AddedVersion, bool Ok,
    IReadOnlyList<AiccFdCheck> Checks, AiccFdCounts Counts, DateTimeOffset RanAt, string Notice);

public sealed record AiccFdAgentInfo(string Id, string DisplayName, string Activation, string RuntimeBinding, IReadOnlyList<string> MissingDependencies, bool GenerationEnabled);

public sealed record AiccFdValidatorInfo(string Name, string Scope, bool Active, string Status);

public sealed record AiccFdRoleInfo(string Role, string Label, bool Built, string Status);

public sealed record AiccFdGate(string Id, string Name, string Status, string Note);

public sealed record AiccFdFixtureInfo(string AssetId, string VersionId, int VersionNumber, string Status, string ContentHash);

public sealed record AiccFdSkillReadiness(
    string Skill, string SchemaVersion, string Structure, bool PlatformStructureAgrees, AiccFdAgentInfo? Agent,
    IReadOnlyList<AiccFdValidatorInfo> Validators, IReadOnlyList<AiccFdRoleInfo> Roles, IReadOnlyList<AiccFdGate> Gates,
    AiccFdFixtureInfo? Fixture, AiccFdRoundTripReport? LastRoundTrip);

public sealed record AiccFdReadiness(IReadOnlyList<AiccFdSkillReadiness> Skills, string Notice);

public sealed record AiccFdVersionValidation(string VersionId, string AssetId, string Skill, AiccFdReport Report);

public sealed record AiccFdLeakReport(string VersionId, string Skill, int ChoiceItems, IReadOnlyList<AiccFdLeakSignal> Signals, string Notice);

/// <summary>
/// Reading and Listening foundations (owner specification v2.1, sections 08 and 09: READ-BASE-01 to 07, LISTEN-BASE-01 to 07, AT-R0, AT-L0). It never
/// generates or publishes anything. It saves ONE neutral fixture asset per skill and proves that it survives a save and a load, that the generic validators
/// pass it and catch deliberately broken copies, and that publication is disabled; it reports which agents, roles and validators are built and which are
/// PENDING SOURCE. Content-specific validators stay INACTIVE until the owner supplies and approves the rulebooks, blueprints and exemplars.
/// </summary>
public interface IAiccFdService
{
    Task<AiccFdReadiness> ReadinessAsync(CancellationToken ct);
    Task<AiccFdRoundTripReport> RoundTripAsync(string skill, AiccActor actor, CancellationToken ct);
    Task<AiccFdVersionValidation> ValidateVersionAsync(string versionId, CancellationToken ct);
    Task<AiccFdLeakReport> LeakCheckVersionAsync(string versionId, CancellationToken ct);
}

public sealed class AiccFdService(
    LearnerDbContext db,
    IAiccTransaction tx,
    IAiccAuditService audit,
    IAiccAssetService assets,
    IAiccRegistryService registry,
    IEnumerable<IAiccDynamicRoleRunner> runners) : IAiccFdService
{
    private const string Notice =
        "NEUTRAL SCHEMA FIXTURE - not exam content. Generic filler that only exercises the schema. Nothing was generated or published, and no expert-content test is validated (PENDING SOURCE).";

    private static string FactoryId(string skill) => skill == AiccSkills.Reading ? AiccAgentTypes.ReadingFactory : AiccAgentTypes.ListeningFactory;

    private static bool IsFoundationSkill(string skill) => skill is AiccSkills.Reading or AiccSkills.Listening;

    /// <summary>True when the platform's own published Reading shape (20/6/16) matches the neutral schema's, so the two can never drift apart unseen.</summary>
    private static bool ReadingPlatformAgrees()
    {
        var shape = OetLearner.Api.Services.Reading.ReadingStructureService.CanonicalShape;
        return shape.TryGetValue(ReadingPartCode.A, out var a) && shape.TryGetValue(ReadingPartCode.B, out var b) && shape.TryGetValue(ReadingPartCode.C, out var c)
               && a.Items == AiccFdConstants.ReadingPartA && b.Items == AiccFdConstants.ReadingPartB && c.Items == AiccFdConstants.ReadingPartC;
    }

    private static bool ListeningPlatformAgrees()
        => OetLearner.Api.Services.Listening.ListeningStructureService.CanonicalPartACount == AiccFdConstants.ListeningPartA
           && OetLearner.Api.Services.Listening.ListeningStructureService.CanonicalPartBCount == AiccFdConstants.ListeningPartB
           && OetLearner.Api.Services.Listening.ListeningStructureService.CanonicalPartCCount == AiccFdConstants.ListeningPartC;

    // ── Readiness (READ-BASE-07, LISTEN-BASE-07) ────────────────────────────

    public async Task<AiccFdReadiness> ReadinessAsync(CancellationToken ct)
    {
        var agents = await registry.ListAgentsAsync(ct);
        var skills = new List<AiccFdSkillReadiness>();
        foreach (var skill in new[] { AiccSkills.Reading, AiccSkills.Listening })
        {
            var agent = agents.FirstOrDefault(a => a.Id == FactoryId(skill));
            var agentInfo = agent is null
                ? null
                : new AiccFdAgentInfo(agent.Id, agent.DisplayName, agent.Activation, agent.RuntimeBinding, agent.MissingDependencies,
                    agent.Activation == AiccActivation.Active && Tunables.AiccGenerationEnabled.Value);

            var last = await LastRoundTripAsync(skill, ct);
            var fixtureAsset = await db.AiccAssets.AsNoTracking()
                .Where(a => a.Skill == skill && a.AssetType == AiccFdConstants.FixtureAssetType && !a.IsArchived).OrderBy(a => a.CreatedAt).FirstOrDefaultAsync(ct);
            AiccFdFixtureInfo? fixture = null;
            if (fixtureAsset?.CurrentVersionId is { } currentId)
            {
                var v = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == currentId, ct);
                if (v is not null) fixture = new AiccFdFixtureInfo(fixtureAsset.Id, v.Id, v.VersionNumber, v.Status, v.ContentHash);
            }

            var reading = skill == AiccSkills.Reading;
            skills.Add(new AiccFdSkillReadiness(
                skill, reading ? AiccFdConstants.ReadingSchemaVersion : AiccFdConstants.ListeningSchemaVersion,
                reading ? "Part A 20, Part B 6, Part C 16 = 42" : "Part A 24, Part B 6, Part C 12 = 42",
                reading ? ReadingPlatformAgrees() : ListeningPlatformAgrees(), agentInfo, Validators(reading), Roles(skill), Gates(skill, last), fixture, last));
        }

        var anyActive = skills.Any(x => x.Agent is { } a && a.Activation == AiccActivation.Active);
        var factoryNote = anyActive
            ? "A factory agent is registered as ACTIVE (the owner's decision); this module still never generates or publishes anything, and the content-specific rules below are still not approved. "
            : "Reading and Listening generation is NOT BUILT and stays disabled. ";
        return new AiccFdReadiness(skills,
            "Foundations only. " + factoryNote + "Every content-specific rule and every expert-content test is PENDING SOURCE until the owner supplies and approves the rulebooks, blueprints and exemplar exams. Nothing here is a rule the owner has approved.");
    }

    private async Task<AiccFdRoundTripReport?> LastRoundTripAsync(string skill, CancellationToken ct)
    {
        var doc = await db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == AiccDocumentKinds.FixtureRoundTrip && d.RefId == skill).OrderByDescending(d => d.CreatedAt).FirstOrDefaultAsync(ct);
        return doc is null ? null : JsonSupport.Deserialize<AiccFdRoundTripReport?>(doc.BodyJson, null);
    }

    private static IReadOnlyList<AiccFdValidatorInfo> Validators(bool reading)
    {
        const string active = "ACTIVE";
        const string pending = "INACTIVE - PENDING SOURCE";
        var list = new List<AiccFdValidatorInfo>
        {
            new("Schema version and required fields", "generic", true, active),
            new(reading ? "Exact structure: Part A 20, Part B 6, Part C 16 (42)" : "Exact structure: Part A 24, Part B 6, Part C 12 (42)", "generic", true, active),
            new("Unique ids and contiguous numbering", "generic", true, active),
            new("Option and key format (the key is one of the options)", "generic", true, active),
            new(reading ? "Evidence spans resolve to a text and match their quotation" : "Evidence spans resolve to a turn and match their quotation", "generic", true, active),
        };

        if (reading)
        {
            list.Add(new("Deterministic question-only leakage signals (longest option, echoed wording, qualifiers, answer-position run)", "generic heuristic", true, active));
            list.Add(new("Approved skill and item-type distribution", "content-specific", false, pending));
            list.Add(new("Length limits per part", "content-specific", false, pending));
            list.Add(new("Answer-position policy", "content-specific", false, pending));
            list.Add(new("Distractor design and style rules", "content-specific", false, pending));
            list.Add(new("Originality and duplicate screening against the bank", "content-specific", false, "INACTIVE - later milestone"));
        }
        else
        {
            list.Add(new("Speaker ids declared, voice ids present, preset links resolve", "generic", true, active));
            list.Add(new("Segment times: start before end, inside the total duration, no overlap for one speaker", "generic", true, active));
            list.Add(new("Evidence timestamps inside the audio of their turn", "generic", true, active));
            list.Add(new("Media references present and found in a supplied media list (placeholders are warned)", "generic", true, active));
            list.Add(new("Deterministic question-only leakage signals", "generic heuristic", true, active));
            list.Add(new("Self-correction variation and answer-position diversity", "content-specific", false, pending));
            list.Add(new("Distractor plausibility rules", "content-specific", false, pending));
            list.Add(new("Accent, pace and voice suitability", "content-specific", false, pending));
            list.Add(new("Medical pronunciation watchlist", "content-specific", false, pending));
            list.Add(new("Actual-audio QA (needs real recordings)", "content-specific", false, "INACTIVE - PENDING SOURCE (real audio)"));
        }

        return list;
    }

    private IReadOnlyList<AiccFdRoleInfo> Roles(string skill)
    {
        bool Registered(string role) => runners.Any(r => r.Role == role && r.AppliesTo(skill));
        const string untested = "No expert-content test has been validated (PENDING SOURCE).";
        var roles = new List<AiccFdRoleInfo>
        {
            new(AiccRoles.BlindSolver, AiccRoles.Label(AiccRoles.BlindSolver), Registered(AiccRoles.BlindSolver),
                (Registered(AiccRoles.BlindSolver) ? "Built and registered; runs only inside a review of a neutral-schema asset. " : "Not registered. ") + untested),
            new(AiccRoles.QuestionOnly, AiccRoles.Label(AiccRoles.QuestionOnly), Registered(AiccRoles.QuestionOnly),
                (Registered(AiccRoles.QuestionOnly) ? "Built and registered; runs only inside a review of a neutral-schema asset. " : "Not registered. ") + untested),
            new(AiccRoles.Adversarial, AiccRoles.Label(AiccRoles.Adversarial), true, "Built in the review engine as a shared model reviewer (Deep profile). " + untested),
        };

        if (skill == AiccSkills.Listening)
            roles.Add(new AiccFdRoleInfo(AiccRoles.AudioAuditor, AiccRoles.Label(AiccRoles.AudioAuditor), false,
                "NOT BUILT: needs real audio and the Listening activation (PENDING SOURCE). A Standard or Deep Listening review is therefore refused until it exists."));
        return roles;
    }

    private static IReadOnlyList<AiccFdGate> Gates(string skill, AiccFdRoundTripReport? last)
    {
        var reading = skill == AiccSkills.Reading;
        var p = reading ? "R" : "L";
        var gates = new List<AiccFdGate>
        {
            new($"AT-{p}0", reading ? "Neutral 42-item schema fixture round trip" : "Neutral audio-segment metadata round trip",
                last is null ? "NOT RUN" : last.Ok ? "PASSED (foundation)" : "FAILED",
                last is null
                    ? "Run the round trip. It needs no rulebook; it checks the schema round trip, that nothing is generated or published, that content-specific validators stay inactive and that the pending sources are listed."
                    : $"Last run {last.RanAt:u}: {last.Checks.Count(c => c.Ok)} of {last.Checks.Count} checks passed."),
        };

        if (reading)
        {
            gates.Add(new AiccFdGate("AT-R1", "Import an approved Reading exam; blind and question-only solvers", "PENDING SOURCE", "Executed when the owner supplies an approved representative exam."));
            gates.Add(new AiccFdGate("AT-R2", "Generate a full original exam with planted ambiguities", "PENDING SOURCE", "A factory activation gate: needs the owner's approved rulebook, blueprint and exemplars."));
            gates.Add(new AiccFdGate("AT-R3", "An item answerable from the question alone is flagged", "PENDING SOURCE", "Needs validated fixtures. The question-only solver and the deterministic signals exist but have not been validated against expert content."));
        }
        else
        {
            gates.Add(new AiccFdGate("AT-L1", "Import an approved Listening exam; click ten answers to their evidence", "PENDING SOURCE", "Executed when the owner supplies approved audio and scripts."));
            gates.Add(new AiccFdGate("AT-L2", "Generate a full script, items and audio; corrupt a segment", "PENDING SOURCE", "A factory activation gate; needs the approved rulebook and audio requirements."));
            gates.Add(new AiccFdGate("AT-L3", "A mispronounced medical term is flagged for listening", "PENDING SOURCE", "Needs real audio and the audio auditor."));
            gates.Add(new AiccFdGate("AT-L4", "Replace one audio segment and re-align", "PENDING SOURCE", "Needs real audio and rendering jobs."));
        }

        return gates;
    }

    // ── Round trip (AT-R0, AT-L0) ───────────────────────────────────────────

    public async Task<AiccFdRoundTripReport> RoundTripAsync(string skill, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Running the foundation round trip needs the Content Editor role.");
        if (!IsFoundationSkill(skill)) throw ApiException.Validation("aicc_fd_skill", "Choose reading or listening.");
        var reading = skill == AiccSkills.Reading;
        var checks = new List<AiccFdCheck>();
        void Check(string name, bool ok, string detail) => checks.Add(new AiccFdCheck(name, ok, detail));
        var tolerance = Tunables.AiccFdTimestampToleranceMs.Value;

        // 1. Build the neutral fixture and validate it before it is saved.
        AiccFdReadingExam? readingExam = null;
        AiccFdListeningExam? listeningExam = null;
        string json;
        AiccFdReport built;
        string title;
        if (reading)
        {
            readingExam = AiccFdFixtures.Reading();
            json = AiccFdJson.Serialize(readingExam);
            built = AiccFdValidators.ValidateReading(readingExam);
            title = readingExam.Title;
        }
        else
        {
            listeningExam = AiccFdFixtures.Listening();
            json = AiccFdJson.Serialize(listeningExam);
            var fileNames = listeningExam.AudioSegments.Select(s => s.AudioFileName).ToList();
            built = AiccFdValidators.ValidateListening(listeningExam, fileNames, tolerance);
            title = listeningExam.Title;
        }

        var c = built.Counts;
        var expectedCounts = reading
            ? c.PartA == AiccFdConstants.ReadingPartA && c.PartB == AiccFdConstants.ReadingPartB && c.PartC == AiccFdConstants.ReadingPartC
            : c.PartA == AiccFdConstants.ListeningPartA && c.PartB == AiccFdConstants.ListeningPartB && c.PartC == AiccFdConstants.ListeningPartC;
        Check("The fixture has the exact structure", expectedCounts && c.Total == AiccFdConstants.TotalItems, $"Part A {c.PartA}, Part B {c.PartB}, Part C {c.PartC}, total {c.Total}");
        Check("The fixture passes the generic validators before it is saved", built.Ok, $"{built.Errors} error(s), {built.Warnings} warning(s)");
        Check("The fixture is labelled as a neutral schema fixture, not exam content",
            title.Contains(AiccFdConstants.FixtureNotice, StringComparison.Ordinal) && json.Contains(AiccFdConstants.FixtureNotice, StringComparison.Ordinal), "title and notice field carry the label");

        // 2. Save: one fixture asset per skill; a new version only when the fixture itself changed.
        var existing = await db.AiccAssets.AsNoTracking()
            .Where(a => a.Skill == skill && a.AssetType == AiccFdConstants.FixtureAssetType && !a.IsArchived).OrderBy(a => a.CreatedAt).FirstOrDefaultAsync(ct);
        string assetId;
        string versionId;
        int versionNumber;
        var createdAsset = false;
        var addedVersion = false;
        if (existing is null)
        {
            var detail = await assets.CreateAssetAsync(new AiccCreateAssetRequest(skill, null, AiccFdConstants.FixtureAssetType, "Neutral schema fixture", null, title, json, null, null, false), actor, ct);
            assetId = detail.Asset.Id;
            versionId = detail.Asset.CurrentVersionId ?? throw ApiException.Conflict("aicc_fd_no_version", "The fixture asset was created without a version.");
            versionNumber = detail.Versions.First(v => v.Id == versionId).VersionNumber;
            createdAsset = true;
        }
        else
        {
            assetId = existing.Id;
            var current = existing.CurrentVersionId is null ? null : await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == existing.CurrentVersionId, ct);
            if (current is not null && current.ContentHash == AiccHash.Sha256Hex(json))
            {
                versionId = current.Id;
                versionNumber = current.VersionNumber;
            }
            else
            {
                var added = await assets.AddVersionAsync(existing.Id, json, null, null, null, actor, ct);
                versionId = added.Id;
                versionNumber = added.VersionNumber;
                addedVersion = true;
            }
        }

        Check($"Saved as an asset (skill {skill}, type {AiccFdConstants.FixtureAssetType})", true,
            createdAsset ? "a new fixture asset was created" : addedVersion ? "the fixture changed, so a new version was added" : "the existing fixture asset already holds this exact content");

        // 3. Load it back and prove it is the same document.
        var loaded = await assets.GetVersionAsync(versionId, ct);
        Check("Loaded back from the store with its content hash verified", loaded.HashVerified && loaded.ContentJson == json, loaded.HashVerified ? "hash matches" : "the stored hash does not match");

        AiccFdReport loadedReport;
        string? reserialised;
        if (reading)
        {
            var reread = AiccFdJson.TryRead<AiccFdReadingExam>(loaded.ContentJson);
            reserialised = reread is null ? null : AiccFdJson.Serialize(reread);
            loadedReport = AiccFdValidators.ValidateReading(reread);
        }
        else
        {
            var reread = AiccFdJson.TryRead<AiccFdListeningExam>(loaded.ContentJson);
            reserialised = reread is null ? null : AiccFdJson.Serialize(reread);
            loadedReport = AiccFdValidators.ValidateListening(reread, reread?.AudioSegments.Select(s => s.AudioFileName).ToList(), tolerance);
        }

        Check("The loaded content, read into the typed schema and written out again, is identical", reserialised == loaded.ContentJson, reserialised is null ? "it could not be read as the schema" : "byte for byte");
        Check("The loaded copy passes the generic validators", loadedReport.Ok, $"{loadedReport.Errors} error(s), {loadedReport.Warnings} warning(s)");

        // 4. Negative controls: the validators must catch deliberately broken copies, or a pass means nothing.
        if (reading)
        {
            var exam = AiccFdFixtures.Reading();
            var partsMissingItem = exam.Parts.Select((p, i) => i == 0 ? p with { Questions = p.Questions.Skip(1).ToList() } : p).ToList();
            Check("Negative control: a missing item is detected", Has(AiccFdValidators.ValidateReading(exam with { Parts = partsMissingItem }), "part_count"), "part A with 19 items => part_count");
            var partsBadKey = exam.Parts.Select((p, i) => i == 1 ? p with { Questions = p.Questions.Select((q, qi) => qi == 0 ? q with { Key = "Z" } : q).ToList() } : p).ToList();
            Check("Negative control: a key that is not one of the options is detected", Has(AiccFdValidators.ValidateReading(exam with { Parts = partsBadKey }), "key_not_option"), "key Z => key_not_option");
            var partsDuplicate = exam.Parts.Select((p, i) => i == 0 ? p with { Questions = p.Questions.Select((q, qi) => qi == 1 ? q with { ItemId = p.Questions[0].ItemId } : q).ToList() } : p).ToList();
            Check("Negative control: a repeated item id is detected", Has(AiccFdValidators.ValidateReading(exam with { Parts = partsDuplicate }), "duplicate_id"), "same id twice => duplicate_id");
            var partsBadSpan = exam.Parts.Select((p, i) => i == 0 ? p with { Questions = p.Questions.Select((q, qi) => qi == 0 ? q with { Evidence = [new AiccFdEvidenceSpan(q.Evidence![0].TextId, 0, 5, "not the words")] } : q).ToList() } : p).ToList();
            Check("Negative control: evidence that does not match its quotation is detected", Has(AiccFdValidators.ValidateReading(exam with { Parts = partsBadSpan }), "evidence_quote_mismatch"), "wrong quotation => evidence_quote_mismatch");
        }
        else
        {
            var exam = AiccFdFixtures.Listening();
            var built2 = listeningExam!;
            var reread = AiccFdJson.TryRead<AiccFdListeningExam>(loaded.ContentJson);
            var sameSegments = reread is not null && SegmentsEqual(built2.AudioSegments, reread.AudioSegments);
            Check("Audio-segment metadata survives the round trip (ids, speakers, voice ids, file names, start and end, alignment)", sameSegments,
                $"{built2.AudioSegments.Count} segment(s), {(reread?.AudioSegments.Count ?? 0)} read back");
            var sameEvidence = reread is not null && AiccFdJson.ManifestOf(reread).EvidenceTimestamps.SequenceEqual(AiccFdJson.ManifestOf(built2).EvidenceTimestamps);
            Check("Evidence timestamps survive the round trip", sameEvidence, $"{AiccFdJson.ManifestOf(built2).EvidenceTimestamps.Count} timestamp(s)");

            var mediaIds = exam.AudioSegments.Select(s => s.AudioFileName).ToList();
            var manifest = AiccFdJson.ManifestOf(exam);
            var placeholders = AiccFdValidators.ValidateAudioManifest(manifest, mediaIds, tolerance).Count(i => i.Code == "media_placeholder");
            Check("The manifest validates with the placeholder media references listed as available", !AiccFdValidators.ValidateAudioManifest(manifest, mediaIds, tolerance).Any(i => i.Severity == AiccFdValidators.Error),
                $"{placeholders} placeholder media reference(s) are warned, never accepted as real audio");

            Check("Negative control: a media file missing from the media list is detected", AiccFdValidators.ValidateAudioManifest(manifest, mediaIds.Skip(1).ToList(), tolerance).Any(i => i.Code == "media_not_found"), "one file removed => media_not_found");
            var reversed = manifest with { Segments = manifest.Segments.Select((s, i) => i == 0 ? s with { EndSeconds = s.StartSeconds } : s).ToList() };
            Check("Negative control: a segment that ends before it starts is detected", AiccFdValidators.ValidateAudioManifest(reversed, mediaIds, tolerance).Any(i => i.Code == "time_order"), "end = start => time_order");
            var stranger = manifest with { Segments = manifest.Segments.Select((s, i) => i == 1 ? s with { SpeakerId = "spk-unknown" } : s).ToList() };
            Check("Negative control: an undeclared speaker is detected", AiccFdValidators.ValidateAudioManifest(stranger, mediaIds, tolerance).Any(i => i.Code == "speaker_undeclared"), "unknown speaker => speaker_undeclared");
            var lateEvidence = manifest with { EvidenceTimestamps = manifest.EvidenceTimestamps.Select((e, i) => i == 0 ? e with { StartSeconds = e.StartSeconds + 1000, EndSeconds = e.EndSeconds + 1000 } : e).ToList() };
            Check("Negative control: an evidence timestamp outside the audio is detected", AiccFdValidators.ValidateAudioManifest(lateEvidence, mediaIds, tolerance).Any(i => i.Code is "beyond_duration" or "evidence_outside_segment"), "moved 1000 s => out of range");
            var partsMissingItem = exam.Parts.Select((p, i) => i == 2 ? p with { Items = p.Items.Skip(1).ToList() } : p).ToList();
            Check("Negative control: a missing item is detected", Has(AiccFdValidators.ValidateListening(exam with { Parts = partsMissingItem }, mediaIds, tolerance), "part_count"), "part C with 11 items => part_count");
        }

        // 5. Generation and publication are disabled; the content-specific validators are inactive; the pending sources are listed.
        var agents = await registry.ListAgentsAsync(ct);
        var agent = agents.FirstOrDefault(a => a.Id == FactoryId(skill));
        // Informational: whether the factory agent is planned or active is the owner's decision and may change later; it must never fail this proof.
        // What proves "no publication" is the publish gate check below, which does not depend on the agent.
        Check($"The {skill} factory agent's activation (informational)", true,
            agent is null ? "agent not registered" : $"activation = {agent.Activation}; this module never generates or publishes whatever the activation is");
        var assetRow = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == assetId, ct);
        var versionRow = await db.AiccAssetVersions.AsNoTracking().FirstAsync(v => v.Id == versionId, ct);
        var refusal = await new AiccFdPublishGate(db).CheckAsync(assetRow, versionRow, ct);
        var everPublished = await db.AiccPublications.AsNoTracking().AnyAsync(p => p.AssetVersionId == versionId, ct);
        Check("The fixture can never be published", refusal is not null && !everPublished, refusal is null ? "the publish gate did not refuse it" : "the publish gate refuses it, and no publication exists");
        var inactive = Validators(reading).Count(v => !v.Active);
        Check("Content-specific validators remain inactive (PENDING SOURCE)", inactive > 0 && Validators(reading).Where(v => v.Scope == "content-specific").All(v => !v.Active), $"{inactive} validator(s) inactive");
        Check("The pending sources are listed with their named dependencies (informational)", true,
            agent is null ? "no agent" : agent.MissingDependencies.Count > 0 ? $"{agent.MissingDependencies.Count} missing dependenc(ies) named" : "none recorded (the factory agent lists no missing dependency)");
        Check("The neutral schema agrees with the platform's published structure", reading ? ReadingPlatformAgrees() : ListeningPlatformAgrees(), reading ? "20/6/16" : "24/6/12");

        var ok = checks.All(x => x.Ok);
        var report = new AiccFdRoundTripReport(skill, assetId, versionId, versionNumber, createdAsset, addedVersion, ok, checks, built.Counts, DateTimeOffset.UtcNow, Notice);

        // 6. Keep the evidence: one document per run, one audit entry.
        await tx.RunAsync(async () =>
        {
            var now = AiccHash.NowMicros();
            db.AiccDocuments.Add(new AiccDocument
            {
                Id = Guid.NewGuid().ToString("N"), Kind = AiccDocumentKinds.FixtureRoundTrip, RefId = skill, Status = ok ? "passed" : "failed",
                BodyJson = JsonSupport.Serialize(report), CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
            });
            await audit.AppendAsync(actor, "foundation.round_trip", "asset", assetId, null,
                new { skill, ok, versionNumber, checks = checks.Count, failed = checks.Count(x => !x.Ok) }, "Neutral schema fixture round trip. Nothing was generated or published.", ct);
            await db.SaveChangesAsync(ct);
        }, ct);

        return report;
    }

    private static bool Has(AiccFdReport report, string code) => report.Issues.Any(i => i.Code == code && i.Severity == AiccFdValidators.Error);

    private static bool SegmentsEqual(IReadOnlyList<AiccFdAudioSegment> a, IReadOnlyList<AiccFdAudioSegment> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            var x = a[i];
            var y = b[i];
            var wx = x.Alignment ?? [];
            var wy = y.Alignment ?? [];
            if (x.SegmentId != y.SegmentId || x.PartId != y.PartId || x.TurnId != y.TurnId || x.SpeakerId != y.SpeakerId || x.VoiceId != y.VoiceId
                || x.AudioFileName != y.AudioFileName || x.StartSeconds != y.StartSeconds || x.EndSeconds != y.EndSeconds || wx.Count != wy.Count) return false;
            for (var w = 0; w < wx.Count; w++)
            {
                if (wx[w].Word != wy[w].Word || wx[w].StartSeconds != wy[w].StartSeconds || wx[w].EndSeconds != wy[w].EndSeconds) return false;
            }
        }

        return true;
    }

    // ── Checks on a stored version ──────────────────────────────────────────

    private async Task<(AiccAsset Asset, AiccAssetVersion Version)> LoadAsync(string versionId, CancellationToken ct)
    {
        var version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
        var asset = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == version.AssetId, ct);
        if (!IsFoundationSkill(asset.Skill))
            throw ApiException.Validation("aicc_fd_skill", "The generic structure checks apply to Reading and Listening assets only.");
        return (asset, version);
    }

    public async Task<AiccFdVersionValidation> ValidateVersionAsync(string versionId, CancellationToken ct)
    {
        var (asset, version) = await LoadAsync(versionId, ct);
        var report = asset.Skill == AiccSkills.Reading
            ? AiccFdValidators.ValidateReading(version.ContentJson)
            : AiccFdValidators.ValidateListening(version.ContentJson, null, Tunables.AiccFdTimestampToleranceMs.Value);
        return new AiccFdVersionValidation(versionId, asset.Id, asset.Skill, report);
    }

    public async Task<AiccFdLeakReport> LeakCheckVersionAsync(string versionId, CancellationToken ct)
    {
        var (asset, version) = await LoadAsync(versionId, ct);
        var settings = new AiccFdLeakSettings(Tunables.AiccFdLeakLongestMarginPercent.Value, Tunables.AiccFdLeakPositionRun.Value);
        IReadOnlyList<AiccFdLeakItem> items = [];
        if (asset.Skill == AiccSkills.Reading)
        {
            var exam = AiccFdJson.TryRead<AiccFdReadingExam>(version.ContentJson);
            if (exam is not null) items = AiccFdLeakCheck.ItemsOf(exam);
        }
        else
        {
            var exam = AiccFdJson.TryRead<AiccFdListeningExam>(version.ContentJson);
            if (exam is not null) items = AiccFdLeakCheck.ItemsOf(exam);
        }

        return new AiccFdLeakReport(versionId, asset.Skill, items.Count, AiccFdLeakCheck.CheckExam(items, settings),
            "Deterministic signals only. A signal never proves leakage and never blocks anything: it tells a person where to look. No expert-content test is validated (PENDING SOURCE).");
    }
}
