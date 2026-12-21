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

        //private
        group.MapPost("/", CreateVote).RequireAuthorization();
        group.MapPut("/{id}", UpdateVote).RequireAuthorization();
        group.MapDelete("/{id}", DeleteVote).RequireAuthorization();
    }

    private static async Task<IResult> CreateVote(
        CreateVoteRequest request,
        ClaimsPrincipal user,
        IMongoCollection<Vote> votes,
        IMongoCollection<Post> posts, IMongoCollection<Comment> comments)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (request.CommentId == null && request.PostId == null)
            return Results.BadRequest(new { message = "No comment id or post id specified." });

        if (request.CommentId != null && request.PostId != null)
            return Results.BadRequest(new { message = "Comment id and post id both are specified which is not allowed." });

        if (request.Value != -1 && request.Value != 1)
            return Results.BadRequest(new { message = "Invalid vote value." });

        if (request.PostId != null)
        {
            if (!ObjectId.TryParse(request.PostId, out _))
                return Results.BadRequest(new { message = "Invalid post id format." });
            
            var postExists = await posts.Find(x => x.Id == request.PostId).AnyAsync();
            if (!postExists)
                return Results.NotFound(new { message = "Post not found." });
            
            var alreadyVoted = await votes
                .Find(x => x.UserId == userId && x.PostId == request.PostId)
                .AnyAsync();

            if (alreadyVoted)
                return Results.Conflict(new { message = "You have already voted on this post." });
        } else if (request.CommentId != null)
        {
            if (!ObjectId.TryParse(request.CommentId, out _))
                return Results.BadRequest(new { message = "Invalid comment id format." });
            
            var commentExists = await comments.Find(x => x.Id == request.CommentId).AnyAsync();
            if (!commentExists)
                return Results.NotFound(new { message = "Comment not found." });
            
            var alreadyVoted = await votes
                .Find(x => x.UserId == userId && x.CommentId == request.CommentId)
                .AnyAsync();

            if (alreadyVoted)
                return Results.Conflict(new { message = "You have already voted on this comment." });
        }

        var vote = new Vote
        {
            UserId = userId,
            PostId = request.PostId,
            CommentId = request.CommentId,
            Value = request.Value
        };

        try
        {
            await votes.InsertOneAsync(vote);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return Results.Conflict(new { message = "You have already voted on this item." });
        }

        await ApplyVoteCountChange(vote, request.Value == 1 ? 1 : 0, request.Value == -1 ? 1 : 0, posts, comments);

        return Results.Created($"/votes/{vote.Id}", new { vote.Id, vote.PostId, vote.CommentId, vote.Value });
    }

    private static async Task<IResult> UpdateVote(
        string id,
        ClaimsPrincipal user,
        UpdateVoteRequest request,
        IMongoCollection<Vote> votes,
        IMongoCollection<Post> posts,
        IMongoCollection<Comment> comments)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid ID format." });

        if (request.Value != -1 && request.Value != 1)
            return Results.BadRequest(new { message = "Invalid vote value." });

        var vote = await votes.Find(x => x.Id == id).FirstOrDefaultAsync();
        if (vote == null)
            return Results.NotFound(new { message = "Vote not found." });

        if (vote.UserId != userId)
            return Results.Forbid();

        if (vote.Value == request.Value)
            return Results.Ok(new { message = "Vote unchanged.", vote });

        var previousVote = await votes.FindOneAndUpdateAsync(
            x => x.Id == id && x.UserId == userId,
            Builders<Vote>.Update.Set(x => x.Value, request.Value),
            new FindOneAndUpdateOptions<Vote> { ReturnDocument = ReturnDocument.Before });

        if (previousVote == null)
            return Results.NotFound(new { message = "Vote not found." });

        if (previousVote.Value != request.Value)
        {
            var delta = previousVote.Value == 1 ? -1 : 1;
            await ApplyVoteCountChange(previousVote, delta, -delta, posts, comments);
        }

        vote.Value = request.Value;
        return Results.Ok(new { message = "Vote updated successfully.", vote });
    }

    private static async Task<IResult> DeleteVote(
        string id,
        ClaimsPrincipal user,
        IMongoCollection<Vote> votes,
        IMongoCollection<Post> posts,
        IMongoCollection<Comment> comments)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var isAdmin = user.IsInRole("admin");

        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid ID format." });

        var vote = await votes.Find(x => x.Id == id).FirstOrDefaultAsync();
        if (vote == null)
            return Results.NotFound(new { message = "Vote not found." });

        if (!isAdmin && vote.UserId != userId)
            return Results.Forbid();

        var deletedVote = await votes.FindOneAndDeleteAsync(x => x.Id == id);
        if (deletedVote == null)
            return Results.NotFound(new { message = $"Vote '{id}' not found." });

        await ApplyVoteCountChange(deletedVote, deletedVote.Value == 1 ? -1 : 0, deletedVote.Value == -1 ? -1 : 0,
            posts, comments);

        return Results.Ok(new { message = "Vote deleted successfully.", id });
    }

    // Applies upvote/downvote count changes to whichever item (post or comment) the vote belongs to.
    // Decrements are guarded so counts never go below zero.
    private static async Task ApplyVoteCountChange(Vote vote, int upvoteDelta, int downvoteDelta,
        IMongoCollection<Post> posts, IMongoCollection<Comment> comments)
    {
        if (vote.CommentId != null)
        {
            var filter = Builders<Comment>.Filter.Eq(x => x.Id, vote.CommentId);
            if (upvoteDelta < 0) filter &= Builders<Comment>.Filter.Gt(x => x.Upvotes, 0);
            if (downvoteDelta < 0) filter &= Builders<Comment>.Filter.Gt(x => x.Downvotes, 0);
            var update = Builders<Comment>.Update.Inc(x => x.Upvotes, upvoteDelta).Inc(x => x.Downvotes, downvoteDelta);
            await comments.UpdateOneAsync(filter, update);
        }
        else if (vote.PostId != null)
        {
            var filter = Builders<Post>.Filter.Eq(x => x.Id, vote.PostId);
            if (upvoteDelta < 0) filter &= Builders<Post>.Filter.Gt(x => x.Upvotes, 0);
            if (downvoteDelta < 0) filter &= Builders<Post>.Filter.Gt(x => x.Downvotes, 0);
            var update = Builders<Post>.Update.Inc(x => x.Upvotes, upvoteDelta).Inc(x => x.Downvotes, downvoteDelta);
            await posts.UpdateOneAsync(filter, update);
        }
    }
}
