using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;

namespace OetLearner.Api.Endpoints;

public static class CommunityEndpoints
{
    private const int MaxForumBodyLength = 20_000;
    private const int MaxForumTitleLength = 256;

    // DataAnnotations are not enforced on minimal-API DTOs in this project, so
    // forum text is bounded explicitly here. Without this a learner could
    // persist ~25 MB posts (capped only by the request-body limit).
    private static void ValidateForumText(string? value, int maxLength, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw ApiException.Validation($"community_{field}_required", $"A {field} is required.");
        if (value.Length > maxLength)
            throw ApiException.Validation($"community_{field}_too_long", $"The {field} must be {maxLength} characters or fewer.");
    }

    public static IEndpointRouteBuilder MapCommunityEndpoints(this IEndpointRouteBuilder app)
    {
        var v1 = app.MapGroup("/v1").RequireAuthorization("LearnerOnly");
        var community = v1.MapGroup("/community");

        // Forum categories
        community.MapGet("/categories", async (
            [FromQuery] string? examTypeCode,
            LearnerDbContext db, CancellationToken ct) =>
        {
            var query = db.ForumCategories.Where(c => c.Status == "active");
            if (!string.IsNullOrEmpty(examTypeCode))
                query = query.Where(c => c.ExamTypeCode == null || c.ExamTypeCode == examTypeCode);
            var cats = await query.OrderBy(c => c.SortOrder).ToListAsync(ct);
            return Results.Ok(cats.Select(c => new { id = c.Id, examTypeCode = c.ExamTypeCode, name = c.Name, description = c.Description, sortOrder = c.SortOrder }));
        });

        // Forum threads
        community.MapGet("/threads", async (
            HttpContext http,
            [FromQuery] string? categoryId,
            [FromQuery] bool? mine,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            LearnerDbContext db, CancellationToken ct) =>
        {
            var query = db.ForumThreads.AsQueryable();
            if (!string.IsNullOrEmpty(categoryId)) query = query.Where(t => t.CategoryId == categoryId);
            // "My threads" by user id: a display name is neither unique nor stable.
            if (mine == true)
            {
                var userId = http.UserId();
                query = query.Where(t => t.AuthorUserId == userId);
            }
            var ps = Math.Clamp(pageSize is > 0 ? pageSize.Value : 20, 1, 100);
            var pg = page is > 0 ? page.Value : 1;
            var total = await query.CountAsync(ct);
            var threads = await query.OrderByDescending(t => t.IsPinned).ThenByDescending(t => t.LastActivityAt)
                .Skip((pg - 1) * ps)
                .Take(ps)
                .ToListAsync(ct);
            return Results.Ok(new { total, threads = threads.Select(t => new { id = t.Id, categoryId = t.CategoryId, title = t.Title, authorDisplayName = t.AuthorDisplayName, authorRole = t.AuthorRole, isPinned = t.IsPinned, isLocked = t.IsLocked, replyCount = t.ReplyCount, viewCount = t.ViewCount, likeCount = t.LikeCount, createdAt = t.CreatedAt, lastActivityAt = t.LastActivityAt }) });
        });

        community.MapGet("/threads/{threadId}", async (string threadId, LearnerDbContext db, CancellationToken ct) =>
        {
            var thread = await db.ForumThreads.FindAsync([threadId], ct);
            if (thread == null) return new ApiErrorResult(404, "THREAD_NOT_FOUND", "Thread not found.");
            thread.ViewCount++;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { id = thread.Id, categoryId = thread.CategoryId, authorUserId = thread.AuthorUserId, authorDisplayName = thread.AuthorDisplayName, authorRole = thread.AuthorRole, title = thread.Title, body = thread.Body, isPinned = thread.IsPinned, isLocked = thread.IsLocked, replyCount = thread.ReplyCount, viewCount = thread.ViewCount, likeCount = thread.LikeCount, createdAt = thread.CreatedAt, lastActivityAt = thread.LastActivityAt });
        });

        community.MapPost("/threads", async (HttpContext http, CreateCommunityThreadRequest req, LearnerDbContext db, GamificationService gamification, CancellationToken ct) =>
        {
            ValidateForumText(req.Title, MaxForumTitleLength, "title");
            ValidateForumText(req.Body, MaxForumBodyLength, "body");
            var user = await db.Users.FindAsync([http.UserId()], ct);
            var thread = new ForumThread
            {
                Id = $"ft-{Guid.NewGuid():N}",
                CategoryId = req.CategoryId,
                AuthorUserId = http.UserId(),
                AuthorDisplayName = user?.DisplayName ?? "Learner",
                AuthorRole = user?.Role ?? "learner",
                Title = req.Title,
                Body = req.Body,
                CreatedAt = DateTimeOffset.UtcNow,
                LastActivityAt = DateTimeOffset.UtcNow
            };
            db.ForumThreads.Add(thread);
            await db.SaveChangesAsync(ct);
            await gamification.TryAwardSafeAsync(http.UserId(), "forum_post", ct);
            return Results.Ok(new { id = thread.Id });
        }).RequireRateLimiting("PerUserWrite");

        // Forum replies
        community.MapGet("/threads/{threadId}/replies", async (
            string threadId,
            [FromQuery] int page,
            [FromQuery] int pageSize,
            LearnerDbContext db, CancellationToken ct) =>
        {
            var ps = Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, 100);
            var pg = page <= 0 ? 1 : page;
            var total = await db.ForumReplies.CountAsync(r => r.ThreadId == threadId, ct);
            var replies = await db.ForumReplies.Where(r => r.ThreadId == threadId)
                .OrderBy(r => r.CreatedAt).Skip((pg - 1) * ps).Take(ps).ToListAsync(ct);
            return Results.Ok(new { total, replies = replies.Select(r => new { id = r.Id, authorDisplayName = r.AuthorDisplayName, authorRole = r.AuthorRole, body = r.Body, isExpertVerified = r.IsExpertVerified, likeCount = r.LikeCount, createdAt = r.CreatedAt, editedAt = r.EditedAt }) });
        });

        community.MapPost("/threads/{threadId}/replies", async (HttpContext http, string threadId, CreateReplyRequest req, LearnerDbContext db, GamificationService gamification, CancellationToken ct) =>
        {
            var thread = await db.ForumThreads.FindAsync([threadId], ct);
            if (thread == null) return new ApiErrorResult(404, "THREAD_NOT_FOUND", "Thread not found.");
            if (thread.IsLocked) return new ApiErrorResult(403, "THREAD_LOCKED", "This thread is locked.");
            ValidateForumText(req.Body, MaxForumBodyLength, "body");

            var user = await db.Users.FindAsync([http.UserId()], ct);
            var reply = new ForumReply
            {
                Id = $"fr-{Guid.NewGuid():N}",
                ThreadId = threadId,
                AuthorUserId = http.UserId(),
                AuthorDisplayName = user?.DisplayName ?? "Learner",
                AuthorRole = user?.Role ?? "learner",
                Body = req.Body,
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.ForumReplies.Add(reply);
            thread.ReplyCount++;
            thread.LastActivityAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            await gamification.TryAwardSafeAsync(http.UserId(), "forum_post", ct);
            return Results.Ok(new { id = reply.Id });
        }).RequireRateLimiting("PerUserWrite");

        // Study groups
        // page/pageSize are optional: the learner page lists the first page, and a
        // required int answered 400 to every call that left them out.
        community.MapGet("/study-groups", async (
            HttpContext http,
            [FromQuery] string? examTypeCode,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            LearnerDbContext db, CancellationToken ct) =>
        {
            var ps = pageSize is > 0 ? pageSize.Value : 20;
            var pg = page is > 0 ? page.Value : 1;
            var query = db.StudyGroups.Where(g => g.IsPublic && g.Status == "active");
            if (!string.IsNullOrEmpty(examTypeCode)) query = query.Where(g => g.ExamTypeCode == examTypeCode);
            var total = await query.CountAsync(ct);
            var groups = await query.OrderByDescending(g => g.MemberCount).Skip((pg - 1) * ps).Take(ps).ToListAsync(ct);
            var userId = http.UserId();
            var groupIds = groups.Select(g => g.Id).ToList();
            var joinedIds = await db.StudyGroupMembers
                .Where(m => m.UserId == userId && groupIds.Contains(m.GroupId))
                .Select(m => m.GroupId)
                .ToListAsync(ct);
            return Results.Ok(new { total, groups = groups.Select(g => new { id = g.Id, name = g.Name, description = g.Description, examTypeCode = g.ExamTypeCode, memberCount = g.MemberCount, maxMembers = g.MaxMembers, createdAt = g.CreatedAt, isJoined = joinedIds.Contains(g.Id) }) });
        });

        community.MapPost("/study-groups", async (HttpContext http, CreateStudyGroupRequest req, LearnerDbContext db, CancellationToken ct) =>
        {
            var group = new StudyGroup
            {
                Id = $"sg-{Guid.NewGuid():N}",
                Name = req.Name,
                Description = req.Description,
                ExamTypeCode = req.ExamTypeCode,
                CreatorUserId = http.UserId(),
                MaxMembers = 20,
                MemberCount = 1,
                IsPublic = req.IsPublic,
                Status = "active",
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.StudyGroups.Add(group);
            db.StudyGroupMembers.Add(new StudyGroupMember
            {
                Id = Guid.NewGuid(),
                GroupId = group.Id,
                UserId = http.UserId(),
                Role = "creator",
                JoinedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { id = group.Id });
        });

        community.MapPost("/study-groups/{groupId}/join", async (HttpContext http, string groupId, LearnerDbContext db, CancellationToken ct) =>
        {
            var group = await db.StudyGroups.FindAsync([groupId], ct);
            if (group == null) return new ApiErrorResult(404, "GROUP_NOT_FOUND", "Study group not found.");
            if (group.MemberCount >= group.MaxMembers) return new ApiErrorResult(400, "GROUP_FULL", "This study group is full.");

            var already = await db.StudyGroupMembers.AnyAsync(m => m.GroupId == groupId && m.UserId == http.UserId(), ct);
            if (!already)
            {
                db.StudyGroupMembers.Add(new StudyGroupMember { Id = Guid.NewGuid(), GroupId = groupId, UserId = http.UserId(), Role = "member", JoinedAt = DateTimeOffset.UtcNow });
                group.MemberCount++;
                await db.SaveChangesAsync(ct);
            }
            return Results.Ok(new { joined = !already });
        });

        return app;
    }
}

public record CreateCommunityThreadRequest(string CategoryId, string Title, string Body);
public record CreateReplyRequest(string Body);
public record CreateStudyGroupRequest(string Name, string Description, string ExamTypeCode, bool IsPublic);

file static class CommunityHttpContextExtensions
{
    internal static string UserId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");
}
