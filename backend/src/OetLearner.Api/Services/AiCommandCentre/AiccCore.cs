using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;

namespace OetLearner.Api.Services.AiCommandCentre;

/// <summary>The acting person (or the system) behind one Command Centre operation. Roles follow the spec matrix: Super Admin,
/// Content Editor, Reviewer. A model is never an actor with human authority.</summary>
public sealed record AiccActor(string Id, string Name, string Role)
{
    public const string RoleSuperAdmin = "super_admin";
    public const string RoleContentEditor = "content_editor";
    public const string RoleReviewer = "reviewer";
    public const string RoleSystem = "system";

    public bool IsSuperAdmin => Role == RoleSuperAdmin;
    public bool CanEdit => Role is RoleSuperAdmin or RoleContentEditor;
    public bool IsHuman => Role != RoleSystem;

    public static AiccActor System(string name = "AI Command Centre") => new("system", name, RoleSystem);

    /// <summary>Derives the actor from the signed-in admin's claims (never from a request body).</summary>
    public static AiccActor FromPrincipal(ClaimsPrincipal user)
    {
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";
        var name = user.FindFirstValue(ClaimTypes.Name) ?? "Admin";
        var permissions = user.FindFirstValue(AuthTokenService.AdminPermissionsClaimType);
        var role = AdminPermissionEvaluator.HasAny(permissions, AdminPermissions.SystemAdmin)
            ? RoleSuperAdmin
            : AdminPermissionEvaluator.HasAny(permissions, AdminPermissions.AiccEdit)
                ? RoleContentEditor
                : RoleReviewer;
        return new AiccActor(Truncate(id, 64), Truncate(name, 128), role);
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}

/// <summary>Finding categories the platform treats specially. A finding in one of these can never be set aside by an override:
/// unresolved clinical errors, wrong answer keys and leaked hidden patient facts are never published (spec section 03).</summary>
public static class AiccFindingCategories
{
    public const string ClinicalError = "clinical_error";
    /// <summary>A word-count or paragraph-length note: information only (WA-08), so it never uses up the low-comment limit.</summary>
    public const string LengthGuide = "length_guide";
    public const string WrongAnswerKey = "wrong_answer_key";
    public const string HiddenFactLeak = "hidden_fact_leak";
    public const string UnsupportedClinicalFact = "unsupported_clinical_fact";
    public const string MissingListeningEvidence = "missing_listening_evidence";

    public static readonly IReadOnlySet<string> NeverOverridable = new HashSet<string>(StringComparer.Ordinal)
    {
        ClinicalError, WrongAnswerKey, HiddenFactLeak, UnsupportedClinicalFact, MissingListeningEvidence,
    };
}

public static class AiccHash
{
    public static string Sha256Hex(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    /// <summary>The stable timestamp form used inside hashes: UTC, microseconds (what PostgreSQL stores).</summary>
    public static string Stamp(DateTimeOffset value)
        => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);

    /// <summary>Truncates to microseconds so a value hashed before saving equals the value read back from PostgreSQL.</summary>
    public static DateTimeOffset NowMicros()
    {
        var now = DateTimeOffset.UtcNow;
        return new DateTimeOffset(now.Ticks - (now.Ticks % 10), TimeSpan.Zero);
    }
}

/// <summary>Wraps a unit of work in one transaction that also holds a global advisory lock, so audit sequence numbers and the hash
/// chain can never fork. Nested calls join the outer transaction.</summary>
public interface IAiccTransaction
{
    Task<T> RunAsync<T>(Func<Task<T>> work, CancellationToken ct);
    Task RunAsync(Func<Task> work, CancellationToken ct);
}

public sealed class AiccTransaction(LearnerDbContext db) : IAiccTransaction
{
    private const string LockKey = "aicc.audit.chain";

    public async Task<T> RunAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null) return await work();
        // shortcut: the advisory lock is PostgreSQL-only (the deployed provider); other providers run the work unlocked, upgrade if one is ever deployed.
        if (!db.Database.IsNpgsql()) return await work();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({LockKey}, 0));", ct);
            var result = await work();
            await tx.CommitAsync(ct);
            return result;
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task RunAsync(Func<Task> work, CancellationToken ct)
        => await RunAsync<bool>(async () => { await work(); return true; }, ct);
}

public static class AiccJson
{
    /// <summary>True when the text is a valid JSON document whose root is an object (or array when <paramref name="allowArray"/>).</summary>
    public static bool IsValid(string? json, bool allowArray = false)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   || (allowArray && doc.RootElement.ValueKind == JsonValueKind.Array);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static string? GetString(string? json, string property)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty(property, out var value)
                   && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
