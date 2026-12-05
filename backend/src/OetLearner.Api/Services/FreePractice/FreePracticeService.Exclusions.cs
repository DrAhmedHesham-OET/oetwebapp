using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.FreePractice;

// Per-account exclusion (owner requirement 1 of 5 Dec 2026): an administrator blocks a learner from ONE campaign's free allowance and can
// lift the block at any time. A block stops new free usage only. The account still signs in and uses everything it has paid for, and its
// past ledger rows, window and enrolment are never edited or deleted. Every change is audited and sends nothing to the learner.
public sealed partial class FreePracticeService
{
    private const int NoteMax = 400;

    /// <summary>The campaign's blocked accounts, newest first. The email is the account's current one, or the one recorded when it was blocked.</summary>
    private static async Task<IReadOnlyList<FreePracticeExclusionView>> LoadExclusionsAsync(
        LearnerDbContext db, string campaignId, CancellationToken ct)
    {
        var rows = await db.FreePracticeExclusions.AsNoTracking()
            .Where(e => e.CampaignId == campaignId)
            .OrderByDescending(e => e.AddedAt)
            .ToListAsync(ct);
        if (rows.Count == 0) return [];

        var ids = rows.Select(r => r.UserId).ToList();
        var emails = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.Email })
            .ToDictionaryAsync(u => u.Id, u => u.Email, ct);
        return rows
            .Select(r => new FreePracticeExclusionView(
                r.UserId, emails.GetValueOrDefault(r.UserId) ?? r.Email, r.Note, r.AddedByName, r.AddedAt))
            .ToList();
    }

    public async Task<FreePracticeCampaignDetail> AddExclusionAsync(
        string campaignId, FreePracticeExclusionAdd request, FreePracticeActor actor, CancellationToken ct)
    {
        var query = (request.Identifier ?? string.Empty).Trim();
        if (query.Length < 3)
        {
            throw Invalid("free_practice_account_query_invalid", "Enter the learner's email address or account id.", "identifier");
        }
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note is { Length: > NoteMax })
        {
            throw Invalid("free_practice_note_too_long", $"Keep the note to {NoteMax} characters or fewer.", "note");
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        await using var transaction = await BeginLockedAsync(db, "free-practice:campaign", ct);

        var campaign = await RequireCampaignAsync(db, campaignId, track: false, ct);
        if (campaign.State == FreePracticeStates.Ended)
        {
            throw ApiException.Conflict("free_practice_campaign_locked", "An ended campaign cannot change who is blocked.");
        }

        var lowered = query.ToLowerInvariant();
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == query || u.Email.ToLower() == lowered)
            .Select(u => new { u.Id, u.Email, u.Role })
            .FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("free_practice_account_not_found", "No account matches that id or email address.");
        if (!string.Equals(user.Role, ApplicationUserRoles.Learner, StringComparison.Ordinal))
        {
            throw Invalid("free_practice_exclusion_not_learner",
                "Only a learner account can be blocked. Staff accounts never receive free practice.", "identifier");
        }

        var now = clock.GetUtcNow();
        var existing = await db.FreePracticeExclusions
            .FirstOrDefaultAsync(e => e.CampaignId == campaignId && e.UserId == user.Id, ct);
        if (existing is null)
        {
            db.FreePracticeExclusions.Add(new FreePracticeExclusion
            {
                Id = NewId("fpx"),
                CampaignId = campaignId,
                UserId = user.Id,
                Email = Fit(user.Email, 256),
                Note = note,
                AddedBy = Fit(actor.Id, 64),
                AddedByName = Fit(string.IsNullOrWhiteSpace(actor.Name) ? "Admin" : actor.Name, 128),
                AddedAt = now,
            });
            AddAudit(db, actor, "FreePracticeLearnerBlocked", campaignId,
                new { campaignId, userId = user.Id, email = user.Email, note, effect = "no new free practice; paid access unchanged; past usage kept" }, now);
        }
        else
        {
            // Adding someone already blocked just updates the note: a double click or a second admin can never break anything.
            if (existing.Note == note)
            {
                if (transaction is not null) await transaction.CommitAsync(ct);
                return await BuildDetailAsync(db, campaignId, ct);
            }

            var before = existing.Note;
            existing.Note = note;
            AddAudit(db, actor, "FreePracticeBlockNoteChanged", campaignId,
                new { campaignId, userId = user.Id, email = user.Email, before, after = note }, now);
        }

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return await BuildDetailAsync(db, campaignId, ct);
    }

    public async Task<FreePracticeCampaignDetail> RemoveExclusionAsync(
        string campaignId, string userId, FreePracticeActor actor, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        await using var transaction = await BeginLockedAsync(db, "free-practice:campaign", ct);

        await RequireCampaignAsync(db, campaignId, track: false, ct);

        // Idempotent: lifting a block that is already gone changes nothing.
        var existing = await db.FreePracticeExclusions
            .FirstOrDefaultAsync(e => e.CampaignId == campaignId && e.UserId == userId, ct);
        if (existing is not null)
        {
            db.FreePracticeExclusions.Remove(existing);
            AddAudit(db, actor, "FreePracticeLearnerUnblocked", campaignId,
                new { campaignId, userId, email = existing.Email, note = existing.Note, effect = "can use the campaign again at once" }, clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
        }

        if (transaction is not null) await transaction.CommitAsync(ct);
        return await BuildDetailAsync(db, campaignId, ct);
    }
}
