using System.Text.Json;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.AiCommandCentre;
using OetLearner.Api.Services.AiCommandCentre.Foundations;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Reading and Listening foundations of the AI Command Centre (owner specification v2.1, sections 08 and 09; AT-R0, AT-L0): readiness, the neutral
/// schemas, the generic structure and audio-manifest checks, deterministic leakage signals, and the neutral-fixture round trip. Nothing here generates or
/// publishes anything, calls a model or a voice provider, or touches a candidate-facing runtime. Reading is <c>AdminAiccReview</c>; the round trip
/// (it saves one neutral fixture asset per skill) is <c>AdminAiccEdit</c>.
/// </summary>
public static class AiccFoundationsEndpoints
{
    private const int MaxJsonChars = 2_000_000;

    public sealed record ValidateBody(string? ContentJson, string[]? MediaIds);
    public sealed record ManifestBody(string? ManifestJson, string[]? MediaIds);

    private static readonly JsonElement ReadingSchema = JsonSerializer.Deserialize<JsonElement>(AiccFdJsonSchemas.ReadingExamV1);
    private static readonly JsonElement ListeningSchema = JsonSerializer.Deserialize<JsonElement>(AiccFdJsonSchemas.ListeningExamV1);

    private static string RequireJson(string? json, string what)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxJsonChars)
            throw ApiException.Validation("aicc_fd_json", $"The {what} is required and may be at most {MaxJsonChars} characters.");
        return json;
    }

    public static RouteGroupBuilder MapAiccFoundations(this RouteGroupBuilder g)
    {
        var f = g.MapGroup("/foundations");

        f.MapGet("/readiness", async (IAiccFdService svc, CancellationToken ct) => Results.Ok(await svc.ReadinessAsync(ct)))
            .WithAdminRead("AdminAiccReview");

        // The neutral schemas as JSON Schema documents, plus the structure counts they stand for.
        f.MapGet("/schemas", () => Results.Ok(new
            {
                reading = new { version = AiccFdConstants.ReadingSchemaVersion, structure = "Part A 20, Part B 6, Part C 16 = 42", schema = ReadingSchema },
                listening = new { version = AiccFdConstants.ListeningSchemaVersion, structure = "Part A 24, Part B 6, Part C 12 = 42", schema = ListeningSchema },
                note = "Shape only. No blueprint, difficulty or style rule is encoded: those are PENDING SOURCE until the owner supplies and approves them.",
            }))
            .WithAdminRead("AdminAiccReview");

        // AT-R0 and AT-L0. Saves ONE neutral fixture asset per skill (never published), loads it back and reports PASS or FAIL per check.
        f.MapPost("/fixture-round-trip", async (string skill, HttpContext http, IAiccFdService svc, CancellationToken ct)
                => Results.Ok(await svc.RoundTripAsync(skill, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // Generic structure check of any pasted document. Writes nothing.
        f.MapPost("/validate", (string skill, ValidateBody body) =>
            {
                var json = RequireJson(body.ContentJson, "content");
                var tolerance = Tunables.AiccFdTimestampToleranceMs.Value;
                return skill switch
                {
                    AiccSkills.Reading => Results.Ok(AiccFdValidators.ValidateReading(json)),
                    AiccSkills.Listening => Results.Ok(AiccFdValidators.ValidateListening(json, body.MediaIds, tolerance)),
                    _ => throw ApiException.Validation("aicc_fd_skill", "Choose reading or listening."),
                };
            })
            .WithAdminWrite("AdminAiccReview");

        // Audio manifest check (LISTEN-BASE-02 and 05): speakers, voice ids, segment times, evidence timestamps and missing media against a supplied media list.
        f.MapPost("/audio-manifest/validate", (ManifestBody body) =>
            {
                var json = RequireJson(body.ManifestJson, "audio manifest");
                var manifest = AiccFdJson.TryRead<AiccFdAudioManifest>(json)
                               ?? throw ApiException.Validation("aicc_fd_manifest", "The audio manifest could not be read in the neutral schema.");
                var issues = AiccFdValidators.ValidateAudioManifest(manifest, body.MediaIds, Tunables.AiccFdTimestampToleranceMs.Value);
                return Results.Ok(new
                {
                    ok = issues.All(i => i.Severity != AiccFdValidators.Error),
                    errors = issues.Count(i => i.Severity == AiccFdValidators.Error),
                    warnings = issues.Count(i => i.Severity == AiccFdValidators.Warning),
                    issues,
                });
            })
            .WithAdminWrite("AdminAiccReview");

        // The same generic checks on a stored Reading or Listening asset version.
        f.MapGet("/versions/{versionId}/structure-check", async (string versionId, IAiccFdService svc, CancellationToken ct)
                => Results.Ok(await svc.ValidateVersionAsync(versionId, ct)))
            .WithAdminRead("AdminAiccReview");

        // Cheap, deterministic question-only leakage signals for a stored version. A signal is a place to look, never a verdict.
        f.MapGet("/versions/{versionId}/leak-check", async (string versionId, IAiccFdService svc, CancellationToken ct)
                => Results.Ok(await svc.LeakCheckVersionAsync(versionId, ct)))
            .WithAdminRead("AdminAiccReview");

        // On-demand proof of the generic validators, the leakage heuristics and the solver isolation. Writes nothing, calls no provider, never runs in CI.
        f.MapPost("/self-check", () => Results.Ok(AiccFdSelfCheck.Run()))
            .WithAdminWrite("AdminAiccReview");

        return g;
    }
}
