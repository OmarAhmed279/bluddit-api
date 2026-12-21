using Bluddit.Api.Models;
using Bluddit.Api.Requests;
using MongoDB.Bson;
using MongoDB.Driver;
using System.Security.Claims;
using System.Text.RegularExpressions;
using CloudinaryDotNet;
using CloudinaryDotNet.Actions;
using Microsoft.AspNetCore.Mvc;

namespace Bluddit.Api.Endpoints;

public static class PostEndpoints
{
    public static void MapPostEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/posts"); // 

        //public
        group.MapGet("/", GetAll);
        group.MapGet("/{id}", GetById);
        group.MapGet("/search", GetPostByName);
        group.MapGet("/{id}/votes", GetVotesByPostId);
        group.MapGet("/{id}/comments", GetCommentsByPostId);

        //private
        group.MapPost("/", CreatePost).RequireAuthorization().DisableAntiforgery();
        group.MapPut("/{id}", UpdatePost).RequireAuthorization();
        group.MapDelete("/{id}", DeletePost).RequireAuthorization();
    }

    private static async Task<IResult> GetAll(string? sortBy, int? order, int? num, IMongoCollection<Post> posts)
    {
        var result = posts.Find(x => true);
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

    private static async Task<IResult> GetById(string id, IMongoCollection<Post> posts)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return Results.BadRequest(new { message = "Invalid ID format." });
        }

        var result = await posts.Find(x => x.Id == id).FirstOrDefaultAsync();
        return result != null
            ? Results.Ok(new { message = "Posts found.", result })
            : Results.NotFound(new { message = "Posts not found." });
    }

    private static async Task<IResult> GetCommentsByPostId(string id, string? sortBy , int? order, IMongoCollection<Comment> comments)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return Results.BadRequest(new { message = "Invalid ID format." });
        }
        
        var result = comments.Find(x => x.PostId == id);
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
    
    private static async Task<IResult> GetVotesByPostId(string id, IMongoCollection<Vote> votes)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return Results.BadRequest(new { message = "Invalid ID format." });
        }
        
        var output = await votes.Find(x => x.PostId == id).ToListAsync();
        
        return Results.Ok(output);
    }

    private static async Task<IResult> GetPostByName(string name, int? num, IMongoCollection<Post> posts)
    {
        if (string.IsNullOrWhiteSpace(name))
            return Results.BadRequest(new { message = "Search term cannot be empty." });

        if (num.HasValue && num.Value <= 0)
            return Results.BadRequest(new { message = "Number of posts must be greater than zero." });

        // Escape special regex characters so the input is treated as plain text.
        var searchPattern = new BsonRegularExpression(Regex.Escape(name.Trim()), "i");

        var filter = Builders<Post>.Filter.Regex(x => x.Title, searchPattern);

        IFindFluent<Post, Post> query = posts.Find(filter).SortByDescending(x => x.CreationDate);

        if (num.HasValue)
            query = query.Limit(num.Value);

        var result = await query.ToListAsync();


        return Results.Ok(result);
    }

    private static async Task<IResult> CreatePost(
    [FromForm] CreatePostRequest request,
    ClaimsPrincipal user,
    IMongoCollection<Post> posts,
    IMongoCollection<Community> communities,
    IMongoCollection<User> users,
    Cloudinary cloudinary)
{
    var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

    if (string.IsNullOrWhiteSpace(userId))
        return Results.Unauthorized();
    
    if (!ObjectId.TryParse(request.CommunityId, out _))
        return Results.BadRequest(new { message = "Invalid community ID format." });
    
    var community = await communities.Find(x => x.Id == request.CommunityId).FirstOrDefaultAsync();

    if (community == null)
        return Results.NotFound(new { message = "Community not found." });

    var userEntity = await users.Find(x => x.Id == userId).FirstOrDefaultAsync();

    var isMember = userEntity?.CommunityMemberships?.Any(x => x.CommunityId == request.CommunityId) ?? false;

    if (!isMember)
        return Results.Forbid();
    
    var imageUrl = string.Empty;

    if (request.Image is { Length: > 0 })
    {
        var allowedTypes = new[] { "image/jpeg", "image/png", "image/webp" };
        if (!allowedTypes.Contains(request.Image.ContentType))
            return Results.BadRequest(new { message = "Only JPG, PNG, and WebP images are allowed." });

        const long maxFileSize = 10 * 1024 * 1024;
        if (request.Image.Length > maxFileSize)
            return Results.BadRequest(new { message = "Image size cannot exceed 10 MB." });

        await using var stream = request.Image.OpenReadStream();
        var uploadParams = new ImageUploadParams
        {
            File = new FileDescription(request.Image.FileName, stream),
            PublicId = $"posts/{Guid.NewGuid()}",
            Overwrite = true
        };

        var uploadResult = await cloudinary.UploadAsync(uploadParams);

        if (uploadResult.Error != null)
            return Results.Problem($"Image upload failed: {uploadResult.Error.Message}");

        imageUrl = uploadResult.SecureUrl?.ToString() ?? string.Empty;
    }
    
    var post = new Post
    {
        AuthorId = userId,
        CommunityId = request.CommunityId,
        Title = request.Title,
        Content = request.Body,
        ImageUrl = imageUrl
    };

    await posts.InsertOneAsync(post);

    return Results.Created($"/posts/{post.Id}", new
    {
        message = "Post created successfully.",
        post
    });
}


    private static async Task<IResult> UpdatePost(string id, UpdatePostRequest request, ClaimsPrincipal user,
        IMongoCollection<Post> posts)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid post ID format." });

        // Validate input
        if (string.IsNullOrWhiteSpace(request.Title) ||
            string.IsNullOrWhiteSpace(request.Body))
        {
            return Results.BadRequest(new { message = "Title and body are required." });
        }

        if (request.Title.Length > 300 || request.Body.Length > 40000)
        {
            return Results.BadRequest(new { message = "Title or body exceeds the allowed length." });
        }

        // Find the post
        var post = await posts.Find(x => x.Id == id).FirstOrDefaultAsync();

        if (post == null)
            return Results.NotFound(new { message = "Post not found." });

        // Check ownership
        if (post.AuthorId != userId)
            return Results.Forbid();

        // Update only the permitted fields
        var filter = Builders<Post>.Filter.And(
            Builders<Post>.Filter.Eq(x => x.Id, id),
            Builders<Post>.Filter.Eq(x => x.AuthorId, userId)
        );

        var update = Builders<Post>.Update.Set(x => x.Title, request.Title.Trim()).Set(x => x.Content, request.Body);

        var result = await posts.UpdateOneAsync(filter, update);

        if (result.MatchedCount == 0)
            return Results.NotFound(new { message = "Post not found." });

        return Results.Ok(new { message = "Post updated successfully." });
    }

    private static async Task<IResult> DeletePost(string id, ClaimsPrincipal user, IMongoCollection<Post> posts,
        IMongoCollection<Community> communities)
    {
        // Get authenticated user ID from JWT
        var userId = user.FindFirstValue(
            ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(userId))
            return Results.Unauthorized();

        // Validate post ID
        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid post ID format." });

        // Find the post
        var post = await posts.Find(x => x.Id == id).FirstOrDefaultAsync();

        if (post == null)
            return Results.NotFound(new { message = "Post not found." });

        // Check whether the authenticated user is the author
        var isAuthor = post.AuthorId == userId;

        // Check whether the authenticated user owns or moderates the community
        var community = await communities.Find(x => x.Id == post.CommunityId).FirstOrDefaultAsync();

        var isModerator = community != null && (community.OwnerId == userId || community.ModeratorIds.Contains(userId));

        // Author or community moderator can delete
        if (!isAuthor && !isModerator)
            return Results.Forbid();

        // Delete the post
        var result = await posts.DeleteOneAsync(x => x.Id == id);

        if (result.DeletedCount == 0)
            return Results.NotFound(new { message = "Post not found." });

        return Results.Ok(
            new
            {
                message = "Post deleted successfully.",
                id
            });
    }
}