using System.Security.Claims;
using System.Text.RegularExpressions;
using Bluddit.Api.Helpers;
using Bluddit.Api.Models;
using Bluddit.Api.Requests;
using CloudinaryDotNet;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Bluddit.Api.Endpoints;

public static class PostEndpoints
{
    public static void MapPostEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/posts");

        //public
        group.MapGet("/", GetAll);
        group.MapGet("/{id}", GetById);
        group.MapGet("/search", GetPostByName);
        group.MapGet("/{id}/votes", GetVotesByPostId);
        group.MapGet("/{id}/comments", GetCommentsByPostId);

        //private
        group.MapPost("/", CreatePost).RequireAuthorization().DisableAntiforgery();
        group.MapPut("/{id}", UpdatePost).RequireAuthorization().DisableAntiforgery();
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

    private static async Task<IResult> GetCommentsByPostId(string id, string? sortBy, int? order,
        IMongoCollection<Comment> comments)
    {
        if (!ObjectId.TryParse(id, out _))
        {
            return Results.BadRequest(new { message = "Invalid ID format." });
        }

        var result = comments.Find(x => x.PostId == id);
        switch (sortBy)
        {
            case "upvotes":
            case null:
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

        var body = request.Body?.Trim() ?? string.Empty;
        if (body.Length == 0 && request.Image == null)
            return Results.BadRequest(new { message = "A post needs a body or an image." });

        if (request.Image != null &&
            await CloudinaryImageHelper.ValidateImageAsync(request.Image, "Post image") is { } imageError)
            return imageError;

        var postId = ObjectId.GenerateNewId().ToString();
        var imageUrl = string.Empty;

        if (request.Image != null)
        {
            var (uploadedUrl, uploadError) = await CloudinaryImageHelper.UploadImageAsync(
                cloudinary,
                request.Image,
                $"posts/{postId}");

            if (uploadError != null)
                return Results.Problem($"Post image upload failed: {uploadError}");

            imageUrl = uploadedUrl!;
        }

        var post = new Post
        {
            Id = postId,
            AuthorId = userId,
            CommunityId = request.CommunityId,
            Title = request.Title,
            Content = body,
            ImageUrl = imageUrl
        };

        try
        {
            await posts.InsertOneAsync(post);
        }
        catch
        {
            if (!string.IsNullOrEmpty(imageUrl))
                await CloudinaryImageHelper.TryDeleteImageAsync(cloudinary, $"posts/{postId}");

            throw;
        }

        return Results.Created($"/posts/{post.Id}", new
        {
            message = "Post created successfully.",
            post
        });
    }

    private static async Task<IResult> UpdatePost(
        string id,
        [FromForm] UpdatePostRequest request,
        ClaimsPrincipal user,
        IMongoCollection<Post> posts,
        Cloudinary cloudinary)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid post ID format." });

        // Validate text fields (body may be empty for image posts, checked once the post is loaded)
        var body = request.Body?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return Results.BadRequest(new { message = "Title is required." });
        }

        if (request.Title.Length > 300 || body.Length > 40000)
        {
            return Results.BadRequest(new { message = "Title or body exceeds the allowed length." });
        }

        var hasImage = request.Image != null;
        if (hasImage && request.RemoveImage)
            return Results.BadRequest(new { message = "Cannot upload and remove the post image in the same request." });

        if (hasImage &&
            await CloudinaryImageHelper.ValidateImageAsync(request.Image!, "Post image") is { } imageError)
            return imageError;

        // Find the post
        var post = await posts.Find(x => x.Id == id).FirstOrDefaultAsync();

        if (post == null)
            return Results.NotFound(new { message = "Post not found." });

        // Check ownership
        if (post.AuthorId != userId)
            return Results.Forbid();

        var keepsImage = hasImage || (!request.RemoveImage && !string.IsNullOrEmpty(post.ImageUrl));
        if (body.Length == 0 && !keepsImage)
            return Results.BadRequest(new { message = "A post needs a body or an image." });

        // Update only the permitted fields so concurrent votes aren't overwritten
        var filter = Builders<Post>.Filter.And(
            Builders<Post>.Filter.Eq(x => x.Id, id),
            Builders<Post>.Filter.Eq(x => x.AuthorId, userId)
        );

        var update = Builders<Post>.Update
            .Set(x => x.Title, request.Title.Trim())
            .Set(x => x.Content, body);

        var oldImageUrl = post.ImageUrl;
        var imageUploaded = false;

        if (hasImage)
        {
            var (uploadedUrl, uploadError) = await CloudinaryImageHelper.UploadImageAsync(
                cloudinary,
                request.Image!,
                $"posts/{post.Id}");

            if (uploadError != null)
                return Results.Problem($"Post image upload failed: {uploadError}");

            update = update.Set(x => x.ImageUrl, uploadedUrl!);
            imageUploaded = true;
        }
        else if (request.RemoveImage)
        {
            update = update.Set(x => x.ImageUrl, string.Empty);
        }

        Post? updatedPost;
        try
        {
            updatedPost = await posts.FindOneAndUpdateAsync(
                filter,
                update,
                new FindOneAndUpdateOptions<Post> { ReturnDocument = ReturnDocument.After });
        }
        catch
        {
            // Only clean up a newly created asset; don't delete a slot that overwrote an existing image
            if (imageUploaded && string.IsNullOrWhiteSpace(oldImageUrl))
                await CloudinaryImageHelper.TryDeleteImageAsync(cloudinary, $"posts/{post.Id}");

            throw;
        }

        if (updatedPost == null)
        {
            if (imageUploaded && string.IsNullOrWhiteSpace(oldImageUrl))
                await CloudinaryImageHelper.TryDeleteImageAsync(cloudinary, $"posts/{post.Id}");

            return Results.NotFound(new { message = "Post not found." });
        }

        if (request.RemoveImage)
            await CloudinaryImageHelper.TryDeleteImageIfCloudinaryAsync(cloudinary, oldImageUrl, $"posts/{post.Id}");

        return Results.Ok(new
        {
            message = "Post updated successfully.",
            post = updatedPost
        });
    }

private static async Task<IResult> DeletePost(string id, ClaimsPrincipal user, IMongoCollection<Post> posts,IMongoCollection<Community> communities, IMongoCollection<Comment> comments, IMongoCollection<Vote> votes, Func<Cloudinary> cloudinaryFactory)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid post ID format." });

        var post = await posts.Find(x => x.Id == id).FirstOrDefaultAsync();

        if (post == null)
            return Results.NotFound(new { message = "Post not found." });

        // Author, community owner or moderator can delete
        var community = await communities.Find(x => x.Id == post.CommunityId).FirstOrDefaultAsync();
        var isAuthor = post.AuthorId == userId;
        var isModerator = community != null &&(community.OwnerId == userId || community.ModeratorIds.Contains(userId));

        if (!isAuthor && !isModerator)
            return Results.Forbid();

        // Delete the post first, so a failure here leaves everything untouched
        var result = await posts.DeleteOneAsync(x => x.Id == id);

        if (result.DeletedCount == 0)
            return Results.NotFound(new { message = "Post not found." });

        // Collect the IDs of this post's comments (replies have the same PostId, so they're included)
        var commentIds = await comments.Find(x => x.PostId == id).Project(x => x.Id).ToListAsync();

        // Votes on the post, and votes on any of its comments
        var voteFilter = Builders<Vote>.Filter.Eq(x => x.PostId, id) | Builders<Vote>.Filter.In(x => x.CommentId, commentIds);

        var deletedVotes = await votes.DeleteManyAsync(voteFilter);
        var deletedComments = await comments.DeleteManyAsync(x => x.PostId == id);
        if (!string.IsNullOrEmpty(post.ImageUrl))
            await CloudinaryImageHelper.TryDeleteImageIfCloudinaryAsync(
                cloudinaryFactory(), post.ImageUrl, $"posts/{id}");
        return Results.Ok(new
        {
            message = "Post deleted successfully.",
            id,
            deletedComments = deletedComments.DeletedCount,
            deletedVotes = deletedVotes.DeletedCount
        });
    }
}