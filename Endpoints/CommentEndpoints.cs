using System.Security.Claims;
using Bluddit.Api.Models;
using Bluddit.Api.Requests;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Bluddit.Api.Endpoints;

public static class CommentEndpoints
{
    public static void MapCommentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/comments");

        //public
        group.MapGet("/", GetAll);
        group.MapGet("/{id}", GetById);

        //private
        group.MapPost("/", CreateComment).RequireAuthorization();
        group.MapPut("/{id}", UpdateComment).RequireAuthorization();
        group.MapDelete("/{id}", DeleteComment).RequireAuthorization();
    }

    private static async Task<IResult> GetAll(string? sortBy, int? order, int? num, IMongoCollection<Comment> comments)
    {
        if (num is <= 0)
            return Results.BadRequest(new { message = "Number of comments must be greater than zero." });

        var result = comments.Find(x => true);
        switch (sortBy)
        {
            case "upvotes":
                switch (order)
                {
                    case 1:
                    case null:
                        result = result.SortBy(x => x.Upvotes);
                        break;
                    case -1:
                        result = result.SortByDescending(x => x.Upvotes);
                        break;
                    default:
                        return Results.BadRequest(new { message = "Invalid order format." });
                }

                break;
            case "downvotes":
                switch (order)
                {
                    case 1:
                    case null:
                        result = result.SortBy(x => x.Downvotes);
                        break;
                    case -1:
                        result = result.SortByDescending(x => x.Downvotes);
                        break;
                    default:
                        return Results.BadRequest(new { message = "Invalid order format." });
                }

                break;
            case "date":
                switch (order)
                {
                    case 1:
                    case null:
                        result = result.SortBy(x => x.CreationDate);
                        break;
                    case -1:
                        result = result.SortByDescending(x => x.CreationDate);
                        break;
                    default:
                        return Results.BadRequest(new { message = "Invalid order format." });
                }

                break;
            case null:
                break;
            default:
                return Results.BadRequest(new { message = "Invalid sort format." });
        }

        if (num.HasValue)
            result = result.Limit(num.Value);

        var output = await result.ToListAsync();
        return Results.Ok(output);
    }

    private static async Task<IResult> GetById(string id, IMongoCollection<Comment> comments)
    {
        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid ID format." });

        var result = await comments.Find(x => x.Id == id).FirstOrDefaultAsync();
        return result != null
            ? Results.Ok(new { message = "Comment found.", result })
            : Results.NotFound(new { message = "Comment not found." });
    }

    private static async Task<IResult> CreateComment(
        CreateCommentRequest request,
        ClaimsPrincipal user,
        IMongoCollection<Comment> comments,
        IMongoCollection<Post> posts,
        IMongoCollection<User> users)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(request.PostId, out _))
            return Results.BadRequest(new { message = "Invalid post id format." });

        var content = request.Content?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(content))
            return Results.BadRequest(new { message = "Comment content cannot be empty." });

        var post = await posts.Find(x => x.Id == request.PostId).FirstOrDefaultAsync();
        if (post == null)
            return Results.NotFound(new { message = "Post not found." });

        // Remove these 4 lines if you intentionally want non-members to comment
        var userEntity = await users.Find(x => x.Id == userId).FirstOrDefaultAsync();
        var isMember = userEntity?.CommunityMemberships?.Any(x => x.CommunityId == post.CommunityId) ?? false;
        if (!isMember)
            return Results.Forbid();

        if (request.ParentId != null)
        {
            if (!ObjectId.TryParse(request.ParentId, out _))
                return Results.BadRequest(new { message = "Invalid parent id format." });

            var parentComment = await comments.Find(x => x.Id == request.ParentId).FirstOrDefaultAsync();
            if (parentComment == null)
                return Results.NotFound(new { message = "Parent comment not found." });

            if (parentComment.PostId != request.PostId)
                return Results.BadRequest(new { message = "Parent comment does not belong to this post." });
        }

        var comment = new Comment
        {
            AuthorId = userId,
            PostId = request.PostId,
            ParentId = request.ParentId,
            Content = content
        };

        await comments.InsertOneAsync(comment);
        return Results.Created($"/comments/{comment.Id}", new { comment.Id });
    }

    private static async Task<IResult> UpdateComment(
        string id,
        ClaimsPrincipal user,
        UpdateCommentRequest request,
        IMongoCollection<Comment> comments)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid ID format." });

        var content = request.Content?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(content))
            return Results.BadRequest(new { message = "Comment content cannot be empty." });

        var comment = await comments.Find(x => x.Id == id).FirstOrDefaultAsync();
        if (comment == null)
            return Results.NotFound(new { message = "Comment not found." });

        if (comment.AuthorId != userId)
            return Results.Forbid();

        var updatedComment = await comments.FindOneAndUpdateAsync(
            x => x.Id == id && x.AuthorId == userId,
            Builders<Comment>.Update.Set(x => x.Content, content),
            new FindOneAndUpdateOptions<Comment> { ReturnDocument = ReturnDocument.After });

        if (updatedComment == null)
            return Results.NotFound(new { message = "Comment not found." });

        return Results.Ok(new { message = "Comment updated successfully.", comment = updatedComment });
    }

    private static async Task<IResult> DeleteComment(
        string id,
        ClaimsPrincipal user,
        IMongoCollection<Comment> comments,
        IMongoCollection<Post> posts,
        IMongoCollection<Community> communities)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var isAdmin = user.IsInRole("admin");

        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid ID format." });

        var comment = await comments.Find(x => x.Id == id).FirstOrDefaultAsync();
        if (comment == null)
            return Results.NotFound(new { message = "Comment not found." });

        var isAuthor = comment.AuthorId == userId;
        var isModerator = false;

        if (!isAdmin && !isAuthor)
        {
            var post = await posts.Find(x => x.Id == comment.PostId).FirstOrDefaultAsync();
            if (post != null)
            {
                var community = await communities.Find(x => x.Id == post.CommunityId).FirstOrDefaultAsync();
                isModerator = community != null && (community.OwnerId == userId || community.ModeratorIds.Contains(userId));
            }
        }

        if (!isAdmin && !isAuthor && !isModerator)
            return Results.Forbid();

        var idsToDelete = new HashSet<string> { id };
        var frontier = new List<string> { id };

        while (frontier.Count > 0)
        {
            var childIds = await comments
                .Find(Builders<Comment>.Filter.In(x => x.ParentId, frontier))
                .Project(x => x.Id)
                .ToListAsync();

            var nextFrontier = new List<string>();
            foreach (var childId in childIds)
            {
                if (!string.IsNullOrEmpty(childId) && idsToDelete.Add(childId))
                    nextFrontier.Add(childId);
            }

            frontier = nextFrontier;
        }

        var result = await comments.DeleteManyAsync(Builders<Comment>.Filter.In(x => x.Id, idsToDelete));
        if (result.DeletedCount == 0)
            return Results.NotFound(new { message = $"Comment '{id}' not found." });

        return Results.Ok(new
        {
            message = "Comment deleted successfully.",
            id,
            deletedCount = result.DeletedCount
        });
    }
}
