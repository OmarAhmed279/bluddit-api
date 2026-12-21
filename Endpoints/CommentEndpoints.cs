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
        var result = comments.Find(x => true);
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
            case "downvotes":
                switch (order)
                {
                    case 1:
                        result.SortBy(x => x.Downvotes);
                        break;
                    case -1:
                        result.SortByDescending(x => x.Downvotes);
                        break;
                    case null:
                        result.SortBy(x => x.Downvotes);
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
                break;
            default:
                return Results.BadRequest(new { message = "Invalid sort format." });
        }

        var output = await result.Limit(num).ToListAsync();
        return Results.Ok(output);
    }

    private static async Task<IResult> GetById(string id, IMongoCollection<Comment> comments)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return Results.BadRequest(new { message = "Invalid ID format." });
        }

        var result = await comments.Find(x => x.Id == id).FirstOrDefaultAsync();
        return result != null
            ? Results.Ok(new { message = "Comment found.", result })
            : Results.NotFound(new { message = "Comment not found." });
    }

    private static async Task<IResult> CreateComment(CreateCommentRequest request, ClaimsPrincipal user,
        IMongoCollection<Comment> comments, IMongoCollection<Post> posts)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(request.PostId, out var _))
        {
            return Results.BadRequest(new { message = "Invalid post id format." });
        }

        if (await posts.Find(x => x.Id == request.PostId).FirstOrDefaultAsync() == null)
        {
            return Results.NotFound(new { message = "Post not found." });
        }

        if (request.ParentId != null)
        {
            if (!ObjectId.TryParse(request.ParentId, out var _))
            {
                return Results.BadRequest(new { message = "Invalid parent id format." });
            }

            if (await comments.Find(x => x.Id == request.ParentId).FirstOrDefaultAsync() == null)
            {
                return Results.NotFound(new { message = "Parent comment not found." });
            }
        }

        Comment comment = new Comment
        {
            AuthorId = userId,
            PostId = request.PostId,
            ParentId = request.ParentId,
            Content = request.Content
        };

        await comments.InsertOneAsync(comment);
        return Results.Created($"/comments/{comment.Id}", new { comment.Id });
    }

    private static async Task<IResult> UpdateComment(string id, ClaimsPrincipal user, UpdateCommentRequest request,
        IMongoCollection<Comment> comments)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out var _))
        {
            return Results.BadRequest(new { message = "Invalid ID format." });
        }

        var comment = await comments.Find(x => x.Id == id).FirstOrDefaultAsync();
        if (comment == null)
        {
            return Results.NotFound(new { message = "Comment not found." });
        }

        if (comment.AuthorId != userId)
        {
            return Results.Forbid();
        }

        comment.Content = request.Content;
        
        await comments.ReplaceOneAsync(x => x.Id == comment.Id, comment);

        return Results.Ok();
    }

    private static async Task<IResult> DeleteComment(string id, ClaimsPrincipal user,
        IMongoCollection<Comment> comments)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var isAdmin = user.IsInRole("admin");

        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out _))
        {
            return Results.BadRequest(new { message = "Invalid ID format." });
        }

        var comment = comments.Find(x => x.Id == id).FirstOrDefault();

        if (comment == null)
        {
            return Results.NotFound(new { message = "Comment not found." });
        }

        if (!isAdmin && comment.AuthorId != userId)
        {
            return Results.Forbid();
        }

        var result = await comments.DeleteOneAsync(x => x.Id == id);
        return result.DeletedCount == 0
            ? Results.NotFound(new { message = $"Comment '{id}' not found." }) //this is definitely unnecessary
            : Results.Ok(new { message = "Comment deleted successfully.", id });
    }
}