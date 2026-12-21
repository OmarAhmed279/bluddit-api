using System.Security.Claims;
using Bluddit.Api.Models;
using Bluddit.Api.Requests;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Bluddit.Api.Endpoints;

public static class CommunityEndpoints
{
    public static void MapCommunityEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/communities");

        //public
        group.MapGet("/", GetAll);
        group.MapGet("/{id}", GetById);
        group.MapGet("{id}/posts", GetPostsByCommunityId);

        //private
        group.MapPost("/", CreateCommunity).RequireAuthorization();
        group.MapPut("/{id}", UpdateCommunity).RequireAuthorization();
        group.MapDelete("/{id}", DeleteCommunity).RequireAuthorization();
    }

    private static async Task<IResult> GetAll(string? sortBy, int? order, int? num,
        IMongoCollection<Community> communities)
    {
        var result = communities.Find(x => true);
        if (sortBy == "name")
        {
            switch (order)
            {
                case 1:
                    result = result.SortBy(x => x.Name);
                    break;
                case -1:
                    result = result.SortByDescending(x => x.Name);
                    break;
                default:
                    return Results.BadRequest(new { message = "Invalid order format." });
            }
        }
        else if (sortBy != null)
        {
            return Results.BadRequest(new { message = "Bad SortBy format." });
        }

        var output = await result.Limit(num).ToListAsync();
        return Results.Ok(output);
    }

    private static async Task<IResult> GetById(string id, IMongoCollection<Community> communities)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return Results.BadRequest(new { message = "Invalid ID format." });
        }

        var result = await communities.Find(x => x.Id == id).FirstOrDefaultAsync();
        return result != null
            ? Results.Ok(new { message = "Community found.", result })
            : Results.NotFound(new { message = "Community not found." });
    }

    private static async Task<IResult> GetPostsByCommunityId(string id, string? sortBy, int? order,
        IMongoCollection<Post> posts)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return Results.BadRequest(new { message = "Invalid ID format." });
        }

        var result = posts.Find(x => x.CommunityId == id);
        switch (sortBy)
        {
            case "upvotes":
                switch (order)
                {
                    case 1:
                        result.SortBy(x => x.Upvotes);
                        break;
                    case -1:
                        result.SortByDescending(x => x.Upvotes);
                        break;
                    case null:
                        result.SortBy(x => x.Upvotes);
                        break;
                    default:
                        return Results.BadRequest(new { message = "Invalid order format." });
                }

                break;
            case "date":
                switch (order)
                {
                    case 1:
                        result.SortBy(x => x.CreationDate);
                        break;
                    case -1:
                        result.SortByDescending(x => x.CreationDate);
                        break;
                    case null:
                        result.SortBy(x => x.CreationDate);
                        break;
                    default:
                        return Results.BadRequest(new { message = "Invalid order format." });
                }

                break;
            case null:
                switch (order)
                {
                    case 1:
                        result.SortBy(x => x.Upvotes);
                        break;
                    case -1:
                        result.SortByDescending(x => x.Upvotes);
                        break;
                    case null:
                        result.SortBy(x => x.Upvotes);
                        break;
                    default:
                        return Results.BadRequest(new { message = "Invalid order format." });
                }

                break;
            default:
                return Results.BadRequest(new { message = "Invalid sort format." });
        }
        
        var output = await result.ToListAsync();

        return Results.Ok(output);
    }

    private static async Task<IResult> CreateCommunity(CreateCommunityRequest request, ClaimsPrincipal user,
        IMongoCollection<Community> communities)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        var exists = await communities.Find(x => x.Name == request.Name).AnyAsync();

        if (exists)
        {
            return Results.Conflict(new { message = "Community already exists." });
        }

        Community community = new Community
        {
            OwnerId = userId,
            Name = request.Name,
            Description = request.Description
        };

        await communities.InsertOneAsync(community);
        return Results.Created($"/communities/{community.Id}", new { community.Id });
    }

    private static async Task<IResult> UpdateCommunity(string id, ClaimsPrincipal user, UpdateCommunityRequest request,
        IMongoCollection<Community> communities)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out var _))
        {
            return Results.BadRequest(new { message = "Invalid ID format." });
        }

        var community = await communities.Find(x => x.Id == id).FirstOrDefaultAsync();
        if (community == null)
        {
            return Results.NotFound(new { message = "Community not found." });
        }

        if (community.OwnerId != userId)
        {
            return Results.Forbid();
        }

        if (request.Name == null && request.Description == null)
        {
            return Results.BadRequest(new { message = "Update Request is empty." });
        }

        community.Name = request.Name ?? community.Name;
        community.Description = request.Description ?? community.Description;
        
        await communities.ReplaceOneAsync(x => x.Id == community.Id, community);

        return Results.Ok();
    }

    private static async Task<IResult> DeleteCommunity(string id, ClaimsPrincipal user,
        IMongoCollection<Community> communities)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var isAdmin = user.IsInRole("admin");

        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out _))
        {
            return Results.BadRequest(new { message = "Invalid ID format." });
        }

        var community = communities.Find(x => x.Id == id).FirstOrDefault();

        if (community == null)
        {
            return Results.NotFound(new { message = "Community not found." });
        }

        if (!isAdmin && community.OwnerId != userId)
        {
            return Results.Forbid();
        }

        var result = await communities.DeleteOneAsync(x => x.Id == id);
        return result.DeletedCount == 0
            ? Results.NotFound(new { message = $"Community '{id}' not found." }) //this is definitely unnecessary
            : Results.Ok(new { message = "Community deleted successfully.", id });
    }
}