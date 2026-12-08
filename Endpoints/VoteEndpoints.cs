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
        
        //public
        //group.MapGet("/{id}", GetById); is this needed?
        
        //private
        group.MapPost("/", CreateVote).RequireAuthorization();
        group.MapPut("/{id}", UpdateVote).RequireAuthorization();
        group.MapDelete("/{id}", DeleteVote).RequireAuthorization();
    }

    /*private static async Task<IResult> GetById(string id, IMongoCollection<Vote> votes)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return Results.BadRequest(new { message = "Invalid ID format."});
        }
        
        var result = await votes.Find(x => x.Id == id).FirstOrDefaultAsync();
        return result != null
            ? Results.Ok(new { message = "Vote found.", result }) : Results.NotFound(new { message = "Vote not found." });
    }*/

    private static async Task<IResult> GetByUserId(IMongoCollection<Vote> votes)
    {
        return null;
    }

    private static async Task<IResult> GetByVoteId(IMongoCollection<Vote> votes)
    {
        return null;
    }
    
    private static async Task<IResult> CreateVote(CreateVoteRequest request, ClaimsPrincipal user, IMongoCollection<Vote> votes)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(request.PostId, out var _))
        {
            return Results.BadRequest(new { message = "Invalid post id format."});
        }

        if (request.Value != -1 && request.Value != 1)
        {
            return Results.BadRequest(new { message = "Invalid vote value." });
        }

        if (await votes.Find(x => x.Id == request.PostId).FirstOrDefaultAsync() == null)
        {
            return Results.NotFound(new { message = "Post not found." });
        }
        
        Vote vote = new Vote{
            UserId =  userId, 
            PostId= request.PostId,
            Value = request.Value
        };
        
        //TODO: we should check if vote already exists (for all create endpoints too)
        
        await votes.InsertOneAsync(vote);
        return Results.Created($"/comments/{vote.Id}", new { vote.Id });
    }

    private static async Task<IResult> UpdateVote(string id, UpdateVoteRequest request, IMongoCollection<Vote> votes)
    {
        return null;
    }
    
    private static async Task<IResult> DeleteVote(string id, ClaimsPrincipal user, IMongoCollection<Vote> votes)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var isAdmin = user.IsInRole("admin");
        
        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();
        
        if (!ObjectId.TryParse(id, out _))
        {
            return Results.BadRequest(new { message = "Invalid ID format."});
        }
        
        var vote = votes.Find(x => x.Id == id).FirstOrDefault();

        if (vote == null)
        {
            return Results.NotFound(new { message = "Vote not found." });
        }
        
        if (!isAdmin && vote.UserId != userId)
        {
            return Results.Forbid();
        }
        
        var result = await votes.DeleteOneAsync(x => x.Id == id);
        return result.DeletedCount == 0
            ? Results.NotFound(new { message = $"Vote '{id}' not found." }) //this is definitely unnecessary
            : Results.Ok(new { message = "Vote deleted successfully.", id });
    }
}