using System.Security.Cryptography;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Security;

public sealed record RecordingConfigResponse(
    bool Enabled,
    int MinDurationMinutes,
    int MaxDurationMinutes,
    int DefaultDurationMinutes,
    int MaxLivePerAccount,
    int MaxLiveGlobal,
    bool? TargetIsDemoAccount = null);

public sealed record StartRecordingSessionRequest(
    string UserId,
    int? DurationMinutes = null,
    string? Note = null,
    bool ConfirmRealAccount = false);

public sealed record CreateRecordingClientRequest(
    string Name,
    DateTimeOffset? ExpiresAt = null);

public sealed record ClaimRecordingSessionRequest(Guid SessionId);
public sealed record EndRecordingSessionRequest(Guid SessionId);

public sealed record RecordingClientSummaryDto(
    string Id,
    string Prefix,
    string Name,
    string CreatedByAdminName,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset? RevokedAt,
    string? RevokedByAdminName,
    bool IsActive);

public sealed record CreatedRecordingClientDto(
    RecordingClientSummaryDto Client,
    string RawCredential);

public sealed record RecordingSessionSummaryDto(
    Guid Id,
    string Label,
    string TargetUserId,
    string TargetAuthAccountId,
    string TargetRole,
    string TargetEmail,
    string TargetDisplayName,
    string StartedByAdminId,
    string StartedByAdminName,
    DateTimeOffset StartedAt,
    int DurationMinutes,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? ClaimedAt,
    string? ClaimedByClientName,
    string? ClaimedIpAddress,
    DateTimeOffset? EndedAt,
    string? EndReason,
    DateTimeOffset? RevokedAt,
    string? RevokedByAdminName,
    string Status,
    bool IsDemoAccount,
    bool RealAccountConfirmed,
    string? Note,
    int CreditsSpent,
    int CreditTransactionsCount);

public sealed record PendingRecordingSessionDto(
    Guid SessionId,
    string TargetRole,
    string TargetDisplayName,
    int DurationMinutes,
    DateTimeOffset StartedAt,
    DateTimeOffset ExpiresAt,
    string? Note);

public sealed record ClaimedRecordingSessionResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    DateTimeOffset RefreshTokenExpiresAt,
    Guid RecordingSessionId,
    CurrentUserResponse CurrentUser);

public sealed class RecordingSessionService(
    LearnerDbContext db,
    AuthTokenService tokenService,
    AuthService authService,
    ISecurityEventLogger securityEventLogger,
    IHubContext<NotificationHub> notificationHub,
    IMemoryCache memoryCache,
    IWebHostEnvironment environment,
    TimeProvider timeProvider,
    ILogger<RecordingSessionService> logger)
{
    public const string RefreshCookieName = "oet_rt";
    public const string CsrfCookieName = "oet_csrf";
    public const string AuthIndicatorCookieName = "oet_auth";
    public const string RecordingHintCookieName = "oet_rec";
    public const string CookiePath = "/";
    public const string PlatformName = "recording";
    public const string LabelText = "Recording";

    public static bool IsDemoAccount(string? email, string? userId, string? authAccountId)
    {
        var allowList = Tunables.RecordingDemoAccountEmails.Value;
        var domains = Tunables.RecordingDemoEmailDomains.Value;
        var normalizedEmail = email?.Trim().ToLowerInvariant();
        var normalizedUserId = userId?.Trim().ToLowerInvariant();
        var normalizedAuthId = authAccountId?.Trim().ToLowerInvariant();

        foreach (var raw in allowList)
        {
            var entry = raw?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(entry)) continue;
            if (entry == normalizedEmail || entry == normalizedUserId || entry == normalizedAuthId)
            {
                return true;
            }
        }

        if (!string.IsNullOrEmpty(normalizedEmail))
        {
            var at = normalizedEmail.LastIndexOf('@');
            if (at >= 0 && at < normalizedEmail.Length - 1)
            {
                var domain = normalizedEmail[(at + 1)..];
                foreach (var raw in domains)
                {
                    var allowedDomain = raw?.Trim().TrimStart('@').ToLowerInvariant();
                    if (!string.IsNullOrEmpty(allowedDomain) && string.Equals(domain, allowedDomain, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    public async Task<RecordingConfigResponse> GetConfigAsync(string? userId, CancellationToken ct)
    {
        var min = Math.Max(1, Tunables.RecordingMinDurationMinutes.Value);
        var max = Math.Max(min, Tunables.RecordingMaxDurationMinutes.Value);
        var def = Math.Clamp(Tunables.RecordingDefaultDurationMinutes.Value, min, max);

        bool? targetIsDemo = null;
        if (!string.IsNullOrWhiteSpace(userId))
        {
            var target = await ResolveTargetAsync(userId, ct);
            targetIsDemo = IsDemoAccount(target.Email, target.UserId, target.AuthAccountId);
        }

        return new RecordingConfigResponse(
            Tunables.RecordingEnabled.Value,
            min,
            max,
            def,
            Tunables.RecordingMaxLivePerAccount.Value,
            Tunables.RecordingMaxLiveGlobal.Value,
            targetIsDemo);
    }

    public async Task<IReadOnlyList<RecordingClientSummaryDto>> ListClientsAsync(CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var rows = await db.RecordingClients.AsNoTracking()
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(ct);

        return rows.Select(c => ToClientSummary(c, now)).ToList();
    }

    public async Task<CreatedRecordingClientDto> CreateClientAsync(
        string adminId,
        string adminName,
        CreateRecordingClientRequest request,
        CancellationToken ct)
    {
        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length is < 2 or > 128)
        {
            throw ApiException.Validation("invalid_client_name", "Enter a credential name between 2 and 128 characters.");
        }

        var now = timeProvider.GetUtcNow();
        if (request.ExpiresAt is { } expires && expires <= now)
        {
            throw ApiException.Validation("invalid_client_expiry", "Credential expiry must be in the future.");
        }

        var (_, lookupPrefix, rawToken, secretHash) = RecordingTokenFormat.Generate();
        var client = new RecordingClient
        {
            Id = $"rcli_{Guid.NewGuid():N}",
            Prefix = lookupPrefix,
            Name = name,
            SecretHash = secretHash,
            CreatedByAdminId = adminId,
            CreatedByAdminName = adminName,
            CreatedAt = now,
            ExpiresAt = request.ExpiresAt,
        };

        db.RecordingClients.Add(client);
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"AUD-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = adminId,
            ActorAuthAccountId = await db.ResolveActorAuthAccountIdAsync(adminId, ct),
            ActorName = adminName,
            Action = "Recording Client Created",
            ResourceType = "RecordingClient",
            ResourceId = client.Id,
            Details = $"Created recording client credential \"{client.Name}\" ({client.Prefix}).",
        });
        await db.SaveChangesAsync(ct);

        await securityEventLogger.TryLogAsync(
            adminId,
            SecurityEventKinds.RecordingClientCreated,
            details: new { clientId = client.Id, prefix = client.Prefix, name = client.Name, expiresAt = client.ExpiresAt },
            cancellationToken: ct);

        return new CreatedRecordingClientDto(ToClientSummary(client, now), rawToken);
    }

    public async Task<RecordingClientSummaryDto> RevokeClientAsync(
        string adminId,
        string adminName,
        string clientId,
        CancellationToken ct)
    {
        var client = await db.RecordingClients.FirstOrDefaultAsync(c => c.Id == clientId, ct)
            ?? throw ApiException.NotFound("recording_client_not_found", "Recording client credential not found.");

        var now = timeProvider.GetUtcNow();
        if (client.RevokedAt is null)
        {
            client.RevokedAt = now;
            client.RevokedByAdminId = adminId;
            client.RevokedByAdminName = adminName;

            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = now,
                ActorId = adminId,
                ActorAuthAccountId = await db.ResolveActorAuthAccountIdAsync(adminId, ct),
                ActorName = adminName,
                Action = "Recording Client Revoked",
                ResourceType = "RecordingClient",
                ResourceId = client.Id,
                Details = $"Revoked recording client credential \"{client.Name}\" ({client.Prefix}).",
            });
            await db.SaveChangesAsync(ct);

            await securityEventLogger.TryLogAsync(
                adminId,
                SecurityEventKinds.RecordingClientRevoked,
                details: new { clientId = client.Id, prefix = client.Prefix, name = client.Name },
                cancellationToken: ct);
        }

        return ToClientSummary(client, now);
    }

    public async Task<RecordingSessionSummaryDto> StartSessionAsync(
        string adminId,
        string adminName,
        StartRecordingSessionRequest request,
        CancellationToken ct)
    {
        if (!Tunables.RecordingEnabled.Value)
        {
            throw ApiException.Forbidden("recording_disabled", "Recording sessions are currently disabled in backend tunables.");
        }

        var userId = (request.UserId ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(userId))
        {
            throw ApiException.Validation("user_id_required", "Select an account to record.");
        }

        var min = Math.Max(1, Tunables.RecordingMinDurationMinutes.Value);
        var max = Math.Max(min, Tunables.RecordingMaxDurationMinutes.Value);
        var defaultMinutes = Math.Clamp(Tunables.RecordingDefaultDurationMinutes.Value, min, max);
        var durationMinutes = request.DurationMinutes ?? defaultMinutes;
        if (durationMinutes < min || durationMinutes > max)
        {
            throw ApiException.Validation(
                "invalid_recording_duration",
                $"Duration must be between {min} and {max} minutes.");
        }

        var target = await ResolveTargetAsync(userId, ct);
        if (!target.IsActive)
        {
            throw ApiException.Validation("account_not_active", "Only active accounts can start a recording session.");
        }

        var isDemo = IsDemoAccount(target.Email, target.UserId, target.AuthAccountId);
        if (!isDemo && !request.ConfirmRealAccount)
        {
            throw ApiException.Validation(
                "real_account_confirmation_required",
                "This account is not marked as a demo account. Confirm that you intend to start a recording session for it.");
        }

        var now = timeProvider.GetUtcNow();
        var liveAccountCount = await db.RecordingSessions.AsNoTracking()
            .CountAsync(s => s.TargetAuthAccountId == target.AuthAccountId
                             && s.RevokedAt == null
                             && s.EndedAt == null
                             && s.ExpiresAt > now, ct);
        if (liveAccountCount >= Tunables.RecordingMaxLivePerAccount.Value)
        {
            throw ApiException.Conflict(
                "recording_account_limit_reached",
                $"This account already has {liveAccountCount} active or pending recording session(s). Revoke one first.");
        }

        var liveGlobalCount = await db.RecordingSessions.AsNoTracking()
            .CountAsync(s => s.RevokedAt == null && s.EndedAt == null && s.ExpiresAt > now, ct);
        if (liveGlobalCount >= Tunables.RecordingMaxLiveGlobal.Value)
        {
            throw ApiException.Conflict(
                "recording_global_limit_reached",
                $"The platform already has {liveGlobalCount} active or pending recording session(s). Revoke one first.");
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note is { Length: > 512 }) note = note[..512];

        var session = new RecordingSession
        {
            Id = Guid.NewGuid(),
            TargetAuthAccountId = target.AuthAccountId,
            TargetUserId = target.UserId,
            TargetRole = target.Role,
            TargetEmail = target.Email,
            TargetDisplayName = target.DisplayName,
            StartedByAdminId = adminId,
            StartedByAdminName = adminName,
            StartedAt = now,
            DurationMinutes = durationMinutes,
            ExpiresAt = now.AddMinutes(durationMinutes),
            IsDemoAccount = isDemo,
            RealAccountConfirmed = !isDemo && request.ConfirmRealAccount,
            Note = note,
        };

        db.RecordingSessions.Add(session);
        var confirmText = session.RealAccountConfirmed ? " Real account warning confirmed by admin." : " Account matched demo list.";
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"AUD-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = adminId,
            ActorAuthAccountId = await db.ResolveActorAuthAccountIdAsync(adminId, ct),
            ActorName = adminName,
            Action = "Recording Session Started",
            ResourceType = "User",
            ResourceId = target.UserId,
            Details = $"[Recording] Started {durationMinutes}-minute recording session {session.Id} for {target.Email} ({target.Role}), expiring {session.ExpiresAt:O}.{confirmText}{(note is null ? "" : $" Note: {note}")}",
        });
        await db.SaveChangesAsync(ct);

        await securityEventLogger.TryLogAsync(
            target.AuthAccountId,
            SecurityEventKinds.RecordingSessionStarted,
            details: new
            {
                recordingSessionId = session.Id,
                startedByAdminId = adminId,
                startedByAdminName = adminName,
                durationMinutes,
                expiresAt = session.ExpiresAt,
                isDemoAccount = isDemo,
                realAccountConfirmed = session.RealAccountConfirmed,
            },
            severity: session.RealAccountConfirmed ? "warning" : "info",
            cancellationToken: ct);

        return ToSessionSummary(session, now, creditsSpent: 0, txCount: 0);
    }

    public async Task<IReadOnlyList<RecordingSessionSummaryDto>> ListSessionsAsync(
        string? userId,
        string? status,
        int limit,
        CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var clampedLimit = Math.Clamp(limit, 1, 200);

        IQueryable<RecordingSession> query = db.RecordingSessions.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(userId))
        {
            var trimmed = userId.Trim();
            query = query.Where(s => s.TargetUserId == trimmed || s.TargetAuthAccountId == trimmed);
        }

        var normalizedStatus = status?.Trim().ToLowerInvariant();
        if (normalizedStatus == "active")
        {
            query = query.Where(s => s.RevokedAt == null && s.EndedAt == null && s.ExpiresAt > now);
        }
        else if (normalizedStatus == "pending")
        {
            query = query.Where(s => s.ClaimedAt == null && s.RevokedAt == null && s.EndedAt == null && s.ExpiresAt > now);
        }
        else if (normalizedStatus == "live")
        {
            query = query.Where(s => s.ClaimedAt != null && s.RevokedAt == null && s.EndedAt == null && s.ExpiresAt > now);
        }
        else if (normalizedStatus == "ended")
        {
            query = query.Where(s => s.RevokedAt != null || s.EndedAt != null || s.ExpiresAt <= now);
        }

        var rows = await query
            .OrderByDescending(s => s.StartedAt)
            .Take(clampedLimit)
            .ToListAsync(ct);

        if (rows.Count == 0) return [];

        var sessionIds = rows.Select(r => (Guid?)r.Id).ToList();
        var creditTotals = await db.AiPackageCreditTransactions.AsNoTracking()
            .Where(t => sessionIds.Contains(t.RecordingSessionId)
                        && (t.Reason == AiPackageCreditReason.GradingDeduct
                            || t.Reason == AiPackageCreditReason.ObjectivePracticeDeduct
                            || t.Reason == AiPackageCreditReason.MockDeduct
                            || t.Reason == AiPackageCreditReason.RefundOnFailure
                            || t.Reason == AiPackageCreditReason.MockRefundOnFailure))
            .Select(t => new
            {
                t.RecordingSessionId,
                SignedDelta = t.SharedCreditsDelta
                              + t.FlexibleCreditsDelta
                              + t.WritingOnlyCreditsDelta
                              + t.SpeakingOnlyCreditsDelta
                              + t.ListeningTestsDelta
                              + t.ReadingTestsDelta
                              + t.MockExamsDelta,
                IsDebit = t.Reason == AiPackageCreditReason.GradingDeduct
                          || t.Reason == AiPackageCreditReason.ObjectivePracticeDeduct
                          || t.Reason == AiPackageCreditReason.MockDeduct,
            })
            .ToListAsync(ct);

        var spendLookup = creditTotals
            .Where(x => x.RecordingSessionId.HasValue)
            .GroupBy(x => x.RecordingSessionId!.Value)
            .ToDictionary(g => g.Key, g => (Credits: Math.Max(0, -g.Sum(x => x.SignedDelta)), Count: g.Count(x => x.IsDebit)));

        return rows.Select(s =>
        {
            var stats = spendLookup.TryGetValue(s.Id, out var pair) ? pair : (Credits: 0, Count: 0);
            return ToSessionSummary(s, now, stats.Credits, stats.Count);
        }).ToList();
    }

    public async Task<IReadOnlyList<PendingRecordingSessionDto>> ListPendingForClientAsync(
        HttpContext httpContext,
        CancellationToken ct)
    {
        if (!Tunables.RecordingEnabled.Value)
        {
            throw ApiException.Forbidden("recording_disabled", "Recording sessions are currently disabled.");
        }

        _ = await AuthenticateClientAsync(httpContext, ct);
        var now = timeProvider.GetUtcNow();
        var rows = await db.RecordingSessions.AsNoTracking()
            .Where(s => s.ClaimedAt == null && s.RevokedAt == null && s.EndedAt == null && s.ExpiresAt > now)
            .OrderBy(s => s.ExpiresAt)
            .Take(20)
            .Select(s => new PendingRecordingSessionDto(
                s.Id,
                s.TargetRole,
                s.TargetDisplayName,
                s.DurationMinutes,
                s.StartedAt,
                s.ExpiresAt,
                s.Note))
            .ToListAsync(ct);

        return rows;
    }

    public async Task<ClaimedRecordingSessionResponse> ClaimSessionAsync(
        HttpContext httpContext,
        ClaimRecordingSessionRequest request,
        CancellationToken ct)
    {
        if (!Tunables.RecordingEnabled.Value)
        {
            throw ApiException.Forbidden("recording_disabled", "Recording sessions are currently disabled.");
        }

        var client = await AuthenticateClientAsync(httpContext, ct);
        var now = timeProvider.GetUtcNow();

        var existing = await db.RecordingSessions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == request.SessionId, ct);
        if (existing is null)
        {
            throw ApiException.NotFound("recording_session_not_found", "Recording session not found.");
        }
        if (existing.RevokedAt is not null || existing.EndedAt is not null)
        {
            throw ApiException.Forbidden("recording_session_revoked", "This recording session has already ended.");
        }
        if (existing.ExpiresAt <= now)
        {
            throw ApiException.Forbidden("recording_session_expired", "This recording session has expired.");
        }
        if (existing.ClaimedAt is not null)
        {
            throw ApiException.Conflict("recording_session_already_claimed", "This recording session has already been claimed.");
        }

        var account = await db.ApplicationUserAccounts.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == existing.TargetAuthAccountId, ct)
            ?? throw ApiException.Forbidden("account_not_found", "The target account is no longer available.");

        var subject = await authService.ResolveSubjectForRecordingAsync(account, ct);

        var sessionId = Guid.NewGuid();
        var familyId = sessionId;
        var ip = Truncate(ResolveClientIp(httpContext), 64);
        var ua = Truncate(httpContext.Request.Headers.UserAgent.ToString(), 256);

        // Atomic single-use claim so concurrent requests with the same sessionId cannot both win.
        if (db.Database.IsInMemory())
        {
            var tracked = await db.RecordingSessions.FirstAsync(s => s.Id == request.SessionId, ct);
            if (tracked.ClaimedAt is not null || tracked.RevokedAt is not null || tracked.EndedAt is not null || tracked.ExpiresAt <= now)
            {
                throw ApiException.Conflict("recording_session_already_claimed", "This recording session can no longer be claimed.");
            }
            tracked.ClaimedAt = now;
            tracked.ClaimedByClientId = client.Id;
            tracked.ClaimedByClientName = client.Name;
            tracked.ClaimedIpAddress = ip;
            tracked.ClaimedUserAgent = ua;
            tracked.SessionFamilyId = familyId;
            await db.SaveChangesAsync(ct);
        }
        else
        {
            var updated = await db.RecordingSessions
                .Where(s => s.Id == request.SessionId
                            && s.ClaimedAt == null
                            && s.RevokedAt == null
                            && s.EndedAt == null
                            && s.ExpiresAt > now)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(s => s.ClaimedAt, now)
                    .SetProperty(s => s.ClaimedByClientId, client.Id)
                    .SetProperty(s => s.ClaimedByClientName, client.Name)
                    .SetProperty(s => s.ClaimedIpAddress, ip)
                    .SetProperty(s => s.ClaimedUserAgent, ua)
                    .SetProperty(s => s.SessionFamilyId, familyId), ct);

            if (updated == 0)
            {
                throw ApiException.Conflict("recording_session_already_claimed", "This recording session has already been claimed or ended.");
            }
        }

        // Update client last-used timestamp (non-blocking).
        if (!db.Database.IsInMemory())
        {
            await db.RecordingClients
                .Where(c => c.Id == client.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.LastUsedAt, now), ct);
        }
        else
        {
            var trackedClient = await db.RecordingClients.FirstOrDefaultAsync(c => c.Id == client.Id, ct);
            if (trackedClient is not null)
            {
                trackedClient.LastUsedAt = now;
                await db.SaveChangesAsync(ct);
            }
        }

        var issued = tokenService.IssueSession(
            subject,
            sessionId: sessionId,
            sessionFamilyId: familyId,
            isRecording: true,
            recordingSessionId: existing.Id,
            expiresAtCap: existing.ExpiresAt);

        // Intentionally omits DeviceId, skips TrustedDevices, skips OTP/risk checks, skips LastLoginAt,
        // and never revokes any existing real session belonging to the account.
        db.RefreshTokenRecords.Add(new RefreshTokenRecord
        {
            Id = sessionId,
            ApplicationUserAccountId = account.Id,
            TokenHash = issued.RefreshTokenHash,
            FamilyId = familyId,
            ExpiresAt = existing.ExpiresAt,
            CreatedAt = now,
            LastUsedAt = now,
            DeviceInfo = Truncate($"Recording ({client.Name})", 512),
            IpAddress = ip,
            DeviceId = null,
            Platform = PlatformName,
            RecordingSessionId = existing.Id,
        });

        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"AUD-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = client.Id,
            ActorName = $"Recording client: {client.Name}",
            Action = "Recording Session Claimed",
            ResourceType = "User",
            ResourceId = existing.TargetUserId,
            Details = $"[Recording] Client \"{client.Name}\" ({client.Prefix}) claimed recording session {existing.Id} for {existing.TargetEmail}. Expires {existing.ExpiresAt:O}.",
        });

        await db.SaveChangesAsync(ct);

        await securityEventLogger.TryLogAsync(
            account.Id,
            SecurityEventKinds.RecordingSessionClaimed,
            sessionFamilyId: familyId,
            details: new
            {
                recordingSessionId = existing.Id,
                clientId = client.Id,
                clientPrefix = client.Prefix,
                clientName = client.Name,
                expiresAt = existing.ExpiresAt,
            },
            cancellationToken: ct);

        SetRecordingCookies(httpContext, issued.RefreshToken, existing.ExpiresAt);

        var currentUser = new CurrentUserResponse(
            subject.UserId,
            subject.Email,
            subject.Role,
            subject.DisplayName,
            subject.IsEmailVerified,
            subject.IsAuthenticatorEnabled,
            subject.RequiresEmailVerification,
            subject.RequiresMfa,
            subject.EmailVerifiedAt,
            subject.AuthenticatorEnabledAt,
            AdminPermissions: null,
            ActiveProfessionId: subject.ActiveProfessionId,
            ActiveProfessionLabel: subject.ActiveProfessionLabel,
            AvatarUrl: subject.AvatarUrl,
            IsRecording: true,
            RecordingExpiresAt: existing.ExpiresAt);

        return new ClaimedRecordingSessionResponse(
            issued.AccessToken,
            issued.AccessTokenExpiresAt,
            existing.ExpiresAt,
            existing.Id,
            currentUser);
    }

    public async Task<RecordingSessionSummaryDto> RevokeSessionAsync(
        string adminId,
        string adminName,
        Guid recordingSessionId,
        CancellationToken ct)
    {
        var session = await db.RecordingSessions.FirstOrDefaultAsync(s => s.Id == recordingSessionId, ct)
            ?? throw ApiException.NotFound("recording_session_not_found", "Recording session not found.");

        var now = timeProvider.GetUtcNow();
        if (session.RevokedAt is null)
        {
            session.RevokedAt = now;
            session.EndedAt ??= now;
            session.EndReason ??= RecordingSessionEndReasons.Revoked;
            session.RevokedByAdminId = adminId;
            session.RevokedByAdminName = adminName;

            if (session.SessionFamilyId is { } familyId)
            {
                var tokens = await db.RefreshTokenRecords
                    .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
                    .ToListAsync(ct);
                foreach (var token in tokens)
                {
                    token.RevokedAt = now;
                }
            }

            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = now,
                ActorId = adminId,
                ActorAuthAccountId = await db.ResolveActorAuthAccountIdAsync(adminId, ct),
                ActorName = adminName,
                Action = "Recording Session Revoked",
                ResourceType = "User",
                ResourceId = session.TargetUserId,
                Details = $"[Recording] Revoked recording session {session.Id} for {session.TargetEmail}.",
            });

            await db.SaveChangesAsync(CancellationToken.None);

            await securityEventLogger.TryLogAsync(
                session.TargetAuthAccountId,
                SecurityEventKinds.RecordingSessionRevoked,
                sessionFamilyId: session.SessionFamilyId,
                details: new { recordingSessionId = session.Id, revokedByAdminId = adminId, revokedByAdminName = adminName },
                cancellationToken: CancellationToken.None);

            await PushRevocationToFamilyOnlyAsync(session.SessionFamilyId, "recording_session_revoked");
        }

        var spend = await db.AiPackageCreditTransactions.AsNoTracking()
            .Where(t => t.RecordingSessionId == session.Id
                        && (t.Reason == AiPackageCreditReason.GradingDeduct
                            || t.Reason == AiPackageCreditReason.ObjectivePracticeDeduct
                            || t.Reason == AiPackageCreditReason.MockDeduct
                            || t.Reason == AiPackageCreditReason.RefundOnFailure
                            || t.Reason == AiPackageCreditReason.MockRefundOnFailure))
            .Select(t => new
            {
                SignedDelta = t.SharedCreditsDelta
                              + t.FlexibleCreditsDelta
                              + t.WritingOnlyCreditsDelta
                              + t.SpeakingOnlyCreditsDelta
                              + t.ListeningTestsDelta
                              + t.ReadingTestsDelta
                              + t.MockExamsDelta,
                IsDebit = t.Reason == AiPackageCreditReason.GradingDeduct
                          || t.Reason == AiPackageCreditReason.ObjectivePracticeDeduct
                          || t.Reason == AiPackageCreditReason.MockDeduct,
            })
            .ToListAsync(ct);

        return ToSessionSummary(session, now, Math.Max(0, -spend.Sum(x => x.SignedDelta)), spend.Count(x => x.IsDebit));
    }

    public async Task EndSessionByClientAsync(
        HttpContext httpContext,
        EndRecordingSessionRequest request,
        CancellationToken ct)
    {
        var client = await AuthenticateClientAsync(httpContext, ct);
        var session = await db.RecordingSessions.FirstOrDefaultAsync(s => s.Id == request.SessionId, ct)
            ?? throw ApiException.NotFound("recording_session_not_found", "Recording session not found.");

        if (!string.Equals(session.ClaimedByClientId, client.Id, StringComparison.Ordinal))
        {
            throw ApiException.Forbidden("recording_session_wrong_client", "Only the client that claimed this session can end it.");
        }

        await EndRecordingSessionInternalAsync(session, RecordingSessionEndReasons.ClientEnded, $"Recording client: {client.Name}", client.Id, ct);
    }

    public async Task EndRecordingSessionByFamilyAsync(Guid recordingSessionId, Guid familyId, string endReason, CancellationToken ct)
    {
        var session = await db.RecordingSessions.FirstOrDefaultAsync(s => s.Id == recordingSessionId, ct);
        if (session is null || session.EndedAt is not null)
        {
            return;
        }

        if (session.SessionFamilyId.HasValue && session.SessionFamilyId.Value != familyId)
        {
            return;
        }

        await EndRecordingSessionInternalAsync(session, endReason, "Recording session", session.TargetAuthAccountId, ct);
    }

    public void ClearRecordingCookies(HttpContext httpContext)
    {
        var isLocalDev = IsLocalhostDevelopmentRequest(httpContext);
        httpContext.Response.Cookies.Delete(RefreshCookieName, new CookieOptions
        {
            HttpOnly = true,
            Secure = !isLocalDev,
            SameSite = isLocalDev ? SameSiteMode.Lax : SameSiteMode.None,
            Path = CookiePath,
        });
        httpContext.Response.Cookies.Delete(CsrfCookieName, new CookieOptions
        {
            HttpOnly = false,
            Secure = !isLocalDev,
            SameSite = isLocalDev ? SameSiteMode.Lax : SameSiteMode.None,
            Path = CookiePath,
        });
        httpContext.Response.Cookies.Delete(AuthIndicatorCookieName, new CookieOptions
        {
            HttpOnly = false,
            Secure = !isLocalDev,
            SameSite = SameSiteMode.Lax,
            Path = CookiePath,
        });
        httpContext.Response.Cookies.Delete(RecordingHintCookieName, new CookieOptions
        {
            HttpOnly = false,
            Secure = !isLocalDev,
            SameSite = SameSiteMode.Lax,
            Path = CookiePath,
        });
    }

    private async Task EndRecordingSessionInternalAsync(
        RecordingSession session,
        string endReason,
        string actorName,
        string actorId,
        CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        if (session.EndedAt is null)
        {
            session.EndedAt = now;
            session.EndReason = endReason;
            session.RevokedAt ??= now;

            if (session.SessionFamilyId is { } familyId)
            {
                var tokens = await db.RefreshTokenRecords
                    .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
                    .ToListAsync(ct);
                foreach (var token in tokens)
                {
                    token.RevokedAt = now;
                }
            }

            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = now,
                ActorId = actorId,
                ActorName = actorName,
                Action = "Recording Session Ended",
                ResourceType = "User",
                ResourceId = session.TargetUserId,
                Details = $"[Recording] Recording session {session.Id} for {session.TargetEmail} ended ({endReason}).",
            });

            await db.SaveChangesAsync(CancellationToken.None);

            await securityEventLogger.TryLogAsync(
                session.TargetAuthAccountId,
                SecurityEventKinds.RecordingSessionEnded,
                sessionFamilyId: session.SessionFamilyId,
                details: new { recordingSessionId = session.Id, endReason },
                cancellationToken: CancellationToken.None);

            await PushRevocationToFamilyOnlyAsync(session.SessionFamilyId, "recording_session_revoked");
        }
    }

    private async Task PushRevocationToFamilyOnlyAsync(Guid? familyId, string reason)
    {
        if (familyId is null) return;
        try
        {
            await notificationHub.Clients
                .Group(NotificationHub.SessionFamilyGroup(familyId.Value))
                .SendAsync("session_revoked", new { reason, message = "This recording session has ended." }, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to push recording session revocation for family {FamilyId}", familyId);
        }
    }

    private async Task<RecordingClient> AuthenticateClientAsync(HttpContext httpContext, CancellationToken ct)
    {
        var ip = ResolveClientIp(httpContext) ?? "unknown";
        var limitKey = $"recording-client-fail:{ip}";
        var maxFailures = Math.Max(1, Tunables.RecordingFailedClaimLimitPerMin.Value);
        if (memoryCache.TryGetValue<int>(limitKey, out var failures) && failures >= maxFailures)
        {
            throw ApiException.TooManyRequests("recording_client_rate_limited", "Too many invalid credential attempts. Wait a minute and try again.");
        }

        var header = httpContext.Request.Headers.Authorization.ToString();
        if (!RecordingTokenFormat.TryParse(header, out var lookupPrefix, out var secret))
        {
            IncrementFailure(limitKey);
            throw ApiException.Unauthorized("invalid_recording_credential", "A valid recording client credential is required.");
        }

        var client = await db.RecordingClients.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Prefix == lookupPrefix, ct);
        var secretOk = RecordingTokenFormat.VerifySecret(secret, client?.SecretHash);
        var now = timeProvider.GetUtcNow();

        if (!secretOk || client is null || client.RevokedAt is not null || (client.ExpiresAt is { } exp && exp <= now))
        {
            IncrementFailure(limitKey);
            throw ApiException.Unauthorized("invalid_recording_credential", "A valid recording client credential is required.");
        }

        return client;
    }

    private void IncrementFailure(string key)
    {
        var next = memoryCache.TryGetValue<int>(key, out var current) ? current + 1 : 1;
        memoryCache.Set(key, next, TimeSpan.FromMinutes(1));
    }

    private void SetRecordingCookies(HttpContext httpContext, string refreshToken, DateTimeOffset expiresAt)
    {
        var isLocalDev = IsLocalhostDevelopmentRequest(httpContext);
        httpContext.Response.Cookies.Append(RefreshCookieName, refreshToken, new CookieOptions
        {
            HttpOnly = true,
            Secure = !isLocalDev,
            SameSite = isLocalDev ? SameSiteMode.Lax : SameSiteMode.None,
            Path = CookiePath,
            Expires = expiresAt,
            IsEssential = true,
        });
        httpContext.Response.Cookies.Append(CsrfCookieName, WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32)), new CookieOptions
        {
            HttpOnly = false,
            Secure = !isLocalDev,
            SameSite = isLocalDev ? SameSiteMode.Lax : SameSiteMode.None,
            Path = CookiePath,
            Expires = expiresAt,
            IsEssential = true,
        });
        httpContext.Response.Cookies.Append(AuthIndicatorCookieName, "1", new CookieOptions
        {
            HttpOnly = false,
            Secure = !isLocalDev,
            SameSite = SameSiteMode.Lax,
            Path = CookiePath,
            Expires = expiresAt,
            IsEssential = true,
        });
        httpContext.Response.Cookies.Append(RecordingHintCookieName, "1", new CookieOptions
        {
            HttpOnly = false,
            Secure = !isLocalDev,
            SameSite = SameSiteMode.Lax,
            Path = CookiePath,
            Expires = expiresAt,
            IsEssential = true,
        });
    }

    private bool IsLocalhostDevelopmentRequest(HttpContext httpContext)
        => environment.IsDevelopment()
           && (httpContext.Request.Host.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
               || httpContext.Request.Host.Host.Equals("127.0.0.1", StringComparison.Ordinal));

    private async Task<ResolvedTarget> ResolveTargetAsync(string userId, CancellationToken ct)
    {
        var learner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (learner is not null)
        {
            var account = learner.AuthAccountId is not null
                ? await db.ApplicationUserAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == learner.AuthAccountId, ct)
                : null;
            if (account is null)
            {
                throw ApiException.Validation("auth_account_missing", "This user does not have a linked sign-in account.");
            }
            var active = account.DeletedAt is null && string.Equals(learner.AccountStatus, "active", StringComparison.OrdinalIgnoreCase);
            return new ResolvedTarget(learner.Id, account.Id, account.Role, account.Email, learner.DisplayName, active);
        }

        var expert = await db.ExpertUsers.AsNoTracking().FirstOrDefaultAsync(e => e.Id == userId, ct);
        if (expert is not null)
        {
            var account = expert.AuthAccountId is not null
                ? await db.ApplicationUserAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == expert.AuthAccountId, ct)
                : null;
            if (account is null)
            {
                throw ApiException.Validation("auth_account_missing", "This tutor does not have a linked sign-in account.");
            }
            var active = account.DeletedAt is null && expert.IsActive;
            return new ResolvedTarget(expert.Id, account.Id, account.Role, account.Email, expert.DisplayName, active);
        }

        var directAccount = await db.ApplicationUserAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == userId, ct);
        if (directAccount is not null)
        {
            var active = directAccount.DeletedAt is null;
            if (active && string.Equals(directAccount.Role, ApplicationUserRoles.Admin, StringComparison.Ordinal))
            {
                var adminRow = await db.AdminUsers.AsNoTracking().FirstOrDefaultAsync(a => a.Id == directAccount.Id, ct);
                if (adminRow is not null && !adminRow.IsActive) active = false;
            }
            var displayName = directAccount.Email.Split('@', 2)[0];
            return new ResolvedTarget(directAccount.Id, directAccount.Id, directAccount.Role, directAccount.Email, displayName, active);
        }

        throw ApiException.NotFound("user_not_found", "User account not found.");
    }

    private static string ResolveClientIp(HttpContext httpContext)
    {
        var cf = httpContext.Request.Headers["CF-Connecting-IP"].ToString();
        if (!string.IsNullOrWhiteSpace(cf)) return cf;
        return httpContext.Connection.RemoteIpAddress?.ToString() ?? string.Empty;
    }

    private static string? Truncate(string? value, int maxLength)
        => string.IsNullOrEmpty(value) ? null : (value.Length > maxLength ? value[..maxLength] : value);

    private static RecordingClientSummaryDto ToClientSummary(RecordingClient c, DateTimeOffset now)
        => new(
            c.Id,
            c.Prefix,
            c.Name,
            c.CreatedByAdminName,
            c.CreatedAt,
            c.ExpiresAt,
            c.LastUsedAt,
            c.RevokedAt,
            c.RevokedByAdminName,
            IsActive: c.RevokedAt is null && (c.ExpiresAt is null || c.ExpiresAt > now));

    private static RecordingSessionSummaryDto ToSessionSummary(
        RecordingSession s,
        DateTimeOffset now,
        int creditsSpent,
        int txCount)
    {
        string status;
        DateTimeOffset? endedAt = s.EndedAt;
        string? endReason = s.EndReason;

        if (s.RevokedAt is not null && endReason == RecordingSessionEndReasons.Revoked)
        {
            status = "revoked";
            endedAt ??= s.RevokedAt;
        }
        else if (s.EndedAt is not null)
        {
            status = s.EndReason ?? "ended";
        }
        else if (s.ExpiresAt <= now)
        {
            status = "expired";
            endedAt = s.ExpiresAt;
            endReason = RecordingSessionEndReasons.Expired;
        }
        else if (s.ClaimedAt is not null)
        {
            status = "live";
        }
        else
        {
            status = "pending";
        }

        return new RecordingSessionSummaryDto(
            s.Id,
            LabelText,
            s.TargetUserId,
            s.TargetAuthAccountId,
            s.TargetRole,
            s.TargetEmail,
            s.TargetDisplayName,
            s.StartedByAdminId,
            s.StartedByAdminName,
            s.StartedAt,
            s.DurationMinutes,
            s.ExpiresAt,
            s.ClaimedAt,
            s.ClaimedByClientName,
            s.ClaimedIpAddress,
            endedAt,
            endReason,
            s.RevokedAt,
            s.RevokedByAdminName,
            status,
            s.IsDemoAccount,
            s.RealAccountConfirmed,
            s.Note,
            creditsSpent,
            txCount);
    }

    private sealed record ResolvedTarget(
        string UserId,
        string AuthAccountId,
        string Role,
        string Email,
        string DisplayName,
        bool IsActive);
}
