using Bluddit.Api.Configurations;
using Bluddit.Api.Models;
using Bluddit.Api.Requests;
using Microsoft.Extensions.Options;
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
                    default:
                        return Results.BadRequest(new { message = "Invalid order format."});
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
                    default:
                        return Results.BadRequest(new { message = "Invalid order format."});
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
                    default:
                        return Results.BadRequest(new { message = "Invalid order format."});
                }
                break;
            case null:
                break;
            default:
                return Results.BadRequest(new { message = "Invalid sort format."});
        }

        var output = await result.Limit(num).ToListAsync();
        return Results.Ok(output);
    }

    private static async Task<IResult> GetById(string id, IMongoCollection<Comment> comments)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return Results.BadRequest(new { message = "Invalid ID format."});
        }
        
        var result = await comments.Find(x => x.Id == id).FirstOrDefaultAsync();
        return result != null
            ? Results.Ok(new { message = "Comment found.", result }) : Results.NotFound(new { message = "Comment not found." });
    }

    private static async Task<IResult> CreateComment(CreateCommentRequest request, IMongoCollection<Comment> comments, IOptions<JwtOptions> options) //abdo
    {
        if (!(ObjectId.TryParse(request.AuthorId, out _) && ObjectId.TryParse(request.PostId, out _) && ((request.ParentId==null) ? true :ObjectId.TryParse(request.ParentId, out _))))
        {
            return Results.BadRequest(new { message = "Invalid ID format."});
        }
        Comment comment = new Comment{
            AuthorId = request.AuthorId,
            PostId = request.PostId,
            ParentId = request.ParentId,
            Content = request.Content
        };

        await comments.InsertOneAsync(comment);
        return Results.Created($"/comments/{comment.Id}", new { comment.Id});
    }

    private static async Task<IResult> UpdateComment(string id, UpdateCommentRequest request, IMongoCollection<Comment> comments, IOptions<JwtOptions> options) //abdo
    {
        return null;
    }
    
    private static async Task<IResult> DeleteComment(string id, DeleteCommentRequest request, IMongoCollection<Comment> comments, IOptions<JwtOptions> options)
    {
        //TODO: actually add authorization check before deleting
        if (!ObjectId.TryParse(id, out _))
        {
            return Results.BadRequest(new { message = "Invalid ID format."});
        }
    
        var result = await comments.DeleteOneAsync(x => x.Id == id);
        return result.DeletedCount == 0
            ? Results.NotFound(new { message = $"Comment '{id}' not found." })
            : Results.Ok(new { message = "Comment deleted successfully.", id });
    }
}