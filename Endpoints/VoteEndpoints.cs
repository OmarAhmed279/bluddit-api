using System.Security.Claims;
using Bluddit.Api.Models;
using Bluddit.Api.Requests;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Bluddit.Api.Endpoints;

public static class VoteEndpoints
{
    public static void MapVoteEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/votes");
        group.MapPost("/", CreateVote).RequireAuthorization();
        group.MapPut("/{id}", UpdateVote).RequireAuthorization();
        group.MapDelete("/{id}", DeleteVote).RequireAuthorization();
    }

    private static async Task<IResult> CreateVote(
        CreateVoteRequest request, ClaimsPrincipal user, IMongoCollection<Vote> votes,
        IMongoCollection<Post> posts, IMongoCollection<Comment> comments )
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();
        if (request.Value is not (1 or -1))
            return Results.BadRequest(new { message = "Invalid vote value." });
        if ((request.PostId == null) == (request.CommentId == null))
            return Results.BadRequest(new { message = "Specify either a post or a comment." });
        var targetId = request.CommentId ?? request.PostId;
        if (!ObjectId.TryParse(targetId, out _))
            return Results.BadRequest(new { message = "Invalid target ID." });

        var exists = request.CommentId != null
            ? await comments.Find(x => x.Id == targetId).AnyAsync()
            : await posts.Find(x => x.Id == targetId).AnyAsync();
        if (!exists) return Results.NotFound(new { message = "Vote target not found." });

        var existing = request.CommentId != null
            ? await votes.Find(x => x.UserId == userId && x.CommentId == targetId).AnyAsync()
            : await votes.Find(x => x.UserId == userId && x.PostId == targetId && x.CommentId == null).AnyAsync();
        if (existing) return Results.Conflict(new { message = "You have already voted on this item." });

        var vote = new Vote
        {
            UserId = userId, PostId = request.PostId, CommentId = request.CommentId, Value = request.Value
        };
        try
        {
            await votes.InsertOneAsync(vote);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return Results.Conflict(new { message = "You have already voted on this item." });
        }
        await AdjustCounts(vote, 0, vote.Value, posts, comments);
        return Results.Created($"/votes/{vote.Id}", new { vote.Id, vote.PostId, vote.CommentId, vote.Value });
    }

    private static async Task<IResult> UpdateVote(
        string id, ClaimsPrincipal user, UpdateVoteRequest request, IMongoCollection<Vote> votes,
        IMongoCollection<Post> posts, IMongoCollection<Comment> comments)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();
        if (!ObjectId.TryParse(id, out _)) return Results.BadRequest(new { message = "Invalid ID format." });
        if (request.Value is not (1 or -1))
            return Results.BadRequest(new { message = "Invalid vote value." });
        var vote = await votes.Find(x => x.Id == id).FirstOrDefaultAsync();
        if (vote == null) return Results.NotFound(new { message = "Vote not found." });
        if (vote.UserId != userId) return Results.Forbid();
        if (vote.Value == request.Value) return Results.Ok(new { message = "Vote unchanged.", vote });

        var previous = await votes.FindOneAndUpdateAsync(
            x => x.Id == id && x.UserId == userId && x.Value == vote.Value,
            Builders<Vote>.Update.Set(x => x.Value, request.Value),
            new FindOneAndUpdateOptions<Vote> { ReturnDocument = ReturnDocument.Before });
        if (previous == null) return Results.Conflict(new { message = "Vote changed. Please try again." });
        await AdjustCounts(previous, previous.Value, request.Value, posts, comments);
        vote.Value = request.Value;
        return Results.Ok(new { message = "Vote updated successfully.", vote });
    }

    private static async Task<IResult> DeleteVote(
        string id, ClaimsPrincipal user, IMongoCollection<Vote> votes,
        IMongoCollection<Post> posts, IMongoCollection<Comment> comments)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();
        if (!ObjectId.TryParse(id, out _)) return Results.BadRequest(new { message = "Invalid ID format." });
        var vote = await votes.Find(x => x.Id == id).FirstOrDefaultAsync();
        if (vote == null) return Results.NotFound(new { message = "Vote not found." });
        if (!user.IsInRole("admin") && vote.UserId != userId) return Results.Forbid();
        var deleted = await votes.FindOneAndDeleteAsync(x => x.Id == id);
        if (deleted == null) return Results.NotFound(new { message = "Vote not found." });
        await AdjustCounts(deleted, deleted.Value, 0, posts, comments);
        return Results.Ok(new { message = "Vote deleted successfully.", id });
    }

    private static async Task AdjustCounts(Vote vote, int oldValue, int newValue,
        IMongoCollection<Post> posts, IMongoCollection<Comment> comments)
    {
        var up = (newValue == 1 ? 1 : 0) - (oldValue == 1 ? 1 : 0);
        var down = (newValue == -1 ? 1 : 0) - (oldValue == -1 ? 1 : 0);
        if (vote.CommentId != null)
        {
            var update = Builders<Comment>.Update.Inc(x => x.Upvotes, up).Inc(x => x.Downvotes, down);
            await comments.UpdateOneAsync(x => x.Id == vote.CommentId, update);
        }
        else if (vote.PostId != null)
        {
            var update = Builders<Post>.Update.Inc(x => x.Upvotes, up).Inc(x => x.Downvotes, down);
            await posts.UpdateOneAsync(x => x.Id == vote.PostId, update);
        }
    }
}
