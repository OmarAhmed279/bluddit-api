using System.Security.Claims;
using Bluddit.Api.Helpers;
using Bluddit.Api.Models;
using Bluddit.Api.Requests;
using CloudinaryDotNet;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Bluddit.Api.Endpoints;

public static class UserEndpoints
{
    public static void MapUserEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/users");

        //public
        group.MapGet("/", GetAll);
        group.MapGet("/{id}", GetById);
        group.MapGet("/{id}/votes", GetVotesByUserId);
        group.MapGet("/{id}/posts", GetPostsByUserId);
        group.MapGet("/{id}/comments", GetCommentsByUserId);

        //private
        group.MapPut("/{id}", UpdateUser).RequireAuthorization().DisableAntiforgery();
        group.MapPut("/{id}/password", ChangePassword).RequireAuthorization();
        group.MapDelete("/{id}", DeleteUser).RequireAuthorization();
    }

    private static async Task<IResult> GetAll(string? sortBy, int? order, int? num, IMongoCollection<User> users)
    {
        if (num is <= 0)
            return Results.BadRequest(new { message = "Number of users must be greater than zero." });

        var result = users.Find(x => true);
        switch (sortBy)
        {
            case "karma":
                switch (order)
                {
                    case 1:
                    case null:
                        result = result.SortBy(x => x.Karma);
                        break;
                    case -1:
                        result = result.SortByDescending(x => x.Karma);
                        break;
                    default:
                        return Results.BadRequest(new { message = "Invalid order format." });
                }

                break;
            case "username":
                switch (order)
                {
                    case 1:
                    case null:
                        result = result.SortBy(x => x.Username);
                        break;
                    case -1:
                        result = result.SortByDescending(x => x.Username);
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

    private static async Task<IResult> GetById(string id, IMongoCollection<User> users)
    {
        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid ID format." });

        var result = await users.Find(x => x.Id == id).FirstOrDefaultAsync();
        return result != null
            ? Results.Ok(new { message = "User found.", result })
            : Results.NotFound(new { message = "User not found." });
    }

    private static async Task<IResult> GetVotesByUserId(string id, int? num, IMongoCollection<Vote> votes)
    {
        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid user ID format." });

        if (num is <= 0)
            return Results.BadRequest(new { message = "Number of votes must be greater than zero." });

        var filter = Builders<Vote>.Filter.Eq(x => x.UserId, id);
        IFindFluent<Vote, Vote> query = votes.Find(filter).SortByDescending(x => x.CreationDate);

        if (num.HasValue)
            query = query.Limit(num.Value);

        return Results.Ok(await query.ToListAsync());
    }

    private static async Task<IResult> GetPostsByUserId(string id, int? num, IMongoCollection<Post> posts)
    {
        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid user ID format." });

        if (num is <= 0)
            return Results.BadRequest(new { message = "Number of posts must be greater than zero." });

        var filter = Builders<Post>.Filter.Eq(x => x.AuthorId, id);
        IFindFluent<Post, Post> query = posts.Find(filter).SortByDescending(x => x.CreationDate);

        if (num.HasValue)
            query = query.Limit(num.Value);

        return Results.Ok(await query.ToListAsync());
    }

    private static async Task<IResult> GetCommentsByUserId(string id, int? num, IMongoCollection<Comment> comments)
    {
        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid user ID format." });

        if (num is <= 0)
            return Results.BadRequest(new { message = "Number of comments must be greater than zero." });

        var filter = Builders<Comment>.Filter.Eq(x => x.AuthorId, id);
        IFindFluent<Comment, Comment> query = comments.Find(filter).SortByDescending(x => x.CreationDate);

        if (num.HasValue)
            query = query.Limit(num.Value);

        return Results.Ok(await query.ToListAsync());
    }

    private static async Task<IResult> UpdateUser(
        string id,
        [FromForm] UpdateUserRequest request,
        ClaimsPrincipal user,
        IMongoCollection<User> users,
        IMongoCollection<Community> communities,
        Func<Cloudinary> cloudinaryFactory)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var isAdmin = user.IsInRole("admin");

        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid ID format." });

        if (!isAdmin && userId != id)
            return Results.Forbid();

        if (request.IsAdmin.HasValue && !isAdmin)
            return Results.Forbid();

        var existingUser = await users.Find(x => x.Id == id).FirstOrDefaultAsync();
        if (existingUser == null)
            return Results.NotFound(new { message = "User not found." });

        var username = request.Username?.Trim() ?? string.Empty;
        if (username.Length is < 3 or > 30)
            return Results.BadRequest(new { message = "Username must be between 3 and 30 characters." });

        var normalizedUsername = username.ToLowerInvariant();
        var usernameExists = await users
            .Find(x => x.Username.ToLower() == normalizedUsername && x.Id != id)
            .AnyAsync();

        if (usernameExists)
            return Results.Conflict(new { message = "Username is already taken." });

        var biography = string.IsNullOrWhiteSpace(request.Biography) ? null : request.Biography.Trim();
        if (biography?.Length > 500)
            return Results.BadRequest(new { message = "Biography cannot exceed 500 characters." });

        var hasProfileImage = request.ProfileImage != null;
        if (hasProfileImage && request.RemoveProfileImage)
            return Results.BadRequest(new { message = "Cannot upload and remove the profile image in the same request." });

        if (hasProfileImage &&
            await CloudinaryImageHelper.ValidateImageAsync(request.ProfileImage!, "Profile image") is { } imageError)
            return imageError;

        var hasMemberships = request.CommunityMemberships is { Count: > 0 };
        if (hasMemberships && request.ClearCommunityMemberships)
            return Results.BadRequest(new { message = "Cannot update and clear community memberships in the same request." });

        List<CommunityMembership>? updatedMemberships = null;
        if (request.ClearCommunityMemberships)
        {
            updatedMemberships = [];
        }
        else if (request.CommunityMemberships != null)
        {
            foreach (var membership in request.CommunityMemberships)
            {
                if (membership is null || string.IsNullOrWhiteSpace(membership.CommunityId) ||
                    !ObjectId.TryParse(membership.CommunityId, out _))
                    return Results.BadRequest(new { message = $"Invalid community ID format: {membership?.CommunityId}" });
            }

            var existingRoles = existingUser.CommunityMemberships?
                .GroupBy(m => m.CommunityId)
                .ToDictionary(g => g.Key, g => g.First().Role) ?? new();

            updatedMemberships = request.CommunityMemberships
                .DistinctBy(m => m.CommunityId)
                .Select(m => new CommunityMembership
                {
                    CommunityId = m.CommunityId,
                    Role = isAdmin
                        ? m.Role
                        : existingRoles.GetValueOrDefault(m.CommunityId, UserRole.Normal)
                })
                .ToList();

            var existingIds = existingRoles.Keys.ToHashSet();
            var newlyAddedIds = updatedMemberships
                .Select(m => m.CommunityId)
                .Where(cid => !existingIds.Contains(cid))
                .ToList();

            if (newlyAddedIds.Count > 0)
            {
                var foundCount = await communities.CountDocumentsAsync(
                    Builders<Community>.Filter.In(x => x.Id, newlyAddedIds));

                if (foundCount != newlyAddedIds.Count)
                    return Results.NotFound(new { message = "One or more communities were not found." });
            }
        }

        var update = Builders<User>.Update
            .Set(x => x.Username, username)
            .Set(x => x.Biography, biography);

        if (request.IsAdmin.HasValue)
            update = update.Set(x => x.IsAdministrator, request.IsAdmin.Value);

        if (updatedMemberships != null)
            update = update.Set(x => x.CommunityMemberships, updatedMemberships);

        var oldProfileImage = existingUser.ProfileImage;
        var imageClient = hasProfileImage || (request.RemoveProfileImage && CloudinaryImageHelper.IsCloudinaryUrl(oldProfileImage))
            ? cloudinaryFactory() : null;
        string? uploadedProfileUrl = null;
        var imageUploaded = false;

        if (hasProfileImage)
        {
            var (uploadedUrl, uploadError) = await CloudinaryImageHelper.UploadImageAsync(
                imageClient!,
                request.ProfileImage!,
                $"users/{id}/profile");

            if (uploadError != null)
                return Results.Problem($"Profile image upload failed: {uploadError}");

            uploadedProfileUrl = uploadedUrl;
            update = update.Set(x => x.ProfileImage, uploadedUrl!);
            imageUploaded = true;
        }
        else if (request.RemoveProfileImage)
        {
            update = update.Set(x => x.ProfileImage, string.Empty);
        }

        User? previousUser;
        try
        {
            previousUser = await users.FindOneAndUpdateAsync(
                x => x.Id == id,
                update,
                new FindOneAndUpdateOptions<User> { ReturnDocument = ReturnDocument.Before });
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            if (imageUploaded && !CloudinaryImageHelper.IsCloudinaryUrl(oldProfileImage))
                await CloudinaryImageHelper.TryDeleteImageAsync(imageClient!, $"users/{id}/profile");

            return Results.Conflict(new { message = "Username is already taken." });
        }
        catch
        {
            if (imageUploaded && !CloudinaryImageHelper.IsCloudinaryUrl(oldProfileImage))
                await CloudinaryImageHelper.TryDeleteImageAsync(imageClient!, $"users/{id}/profile");

            throw;
        }

        if (previousUser == null)
        {
            if (imageUploaded && !CloudinaryImageHelper.IsCloudinaryUrl(oldProfileImage))
                await CloudinaryImageHelper.TryDeleteImageAsync(imageClient!, $"users/{id}/profile");

            return Results.NotFound(new { message = "User not found." });
        }

        if (updatedMemberships != null)
        {
            var prevIds = previousUser.CommunityMemberships?.Select(m => m.CommunityId).ToHashSet() ?? [];
            var nextIds = updatedMemberships.Select(m => m.CommunityId).ToHashSet();

            var addedIds = nextIds.Except(prevIds).ToList();
            var removedIds = prevIds.Except(nextIds).ToList();

            if (addedIds.Count > 0)
            {
                await communities.UpdateManyAsync(
                    Builders<Community>.Filter.In(x => x.Id, addedIds),
                    Builders<Community>.Update.Inc(x => x.MemberCount, 1));
            }

            if (removedIds.Count > 0)
            {
                await communities.UpdateManyAsync(
                    Builders<Community>.Filter.And(
                        Builders<Community>.Filter.In(x => x.Id, removedIds),
                        Builders<Community>.Filter.Gt(x => x.MemberCount, 0)),
                    Builders<Community>.Update.Inc(x => x.MemberCount, -1));
            }
        }

        if (request.RemoveProfileImage && imageClient != null)
        {
            await CloudinaryImageHelper.TryDeleteImageIfCloudinaryAsync(
                imageClient, previousUser.ProfileImage, $"users/{id}/profile");
        }

        var finalProfileImage = hasProfileImage
            ? uploadedProfileUrl!
            : request.RemoveProfileImage
                ? string.Empty
                : previousUser.ProfileImage;

        return Results.Ok(new
        {
            message = "User updated successfully.",
            userId = id,
            username,
            biography,
            profileImage = finalProfileImage,
            isAdministrator = request.IsAdmin ?? previousUser.IsAdministrator,
            communityMemberships = updatedMemberships ?? previousUser.CommunityMemberships
        });
    }

    private static async Task<IResult> ChangePassword(
        string id,
        ChangePasswordRequest request,
        ClaimsPrincipal user,
        IMongoCollection<User> users)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid ID format." });

        if (userId != id)
            return Results.Forbid();

        if (string.IsNullOrWhiteSpace(request.CurrentPassword))
            return Results.BadRequest(new { message = "Current password is required." });

        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 8)
            return Results.BadRequest(new { message = "New password must be at least 8 characters." });

        var existingUser = await users.Find(x => x.Id == id).FirstOrDefaultAsync();
        if (existingUser == null)
            return Results.NotFound(new { message = "User not found." });

        if (!BCrypt.Net.BCrypt.Verify(request.CurrentPassword, existingUser.PasswordHash))
            return Results.BadRequest(new { message = "Current password is incorrect." });

        var newPasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        await users.UpdateOneAsync(x => x.Id == id, Builders<User>.Update.Set(x => x.PasswordHash, newPasswordHash));

        return Results.Ok(new { message = "Password changed successfully." });
    }

    private static async Task<IResult> DeleteUser(
        string id,
        ClaimsPrincipal user,
        IMongoCollection<User> users,
        IMongoCollection<Community> communities,
        Func<Cloudinary> cloudinaryFactory)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var isAdmin = user.IsInRole("admin");

        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid ID format." });

        if (!isAdmin && userId != id)
            return Results.Forbid();

        var deletedUser = await users.FindOneAndDeleteAsync(x => x.Id == id);
        if (deletedUser == null)
            return Results.NotFound(new { message = $"User '{id}' not found." });

        var communityIds = deletedUser.CommunityMemberships?
            .Select(m => m.CommunityId)
            .Where(cid => ObjectId.TryParse(cid, out _))
            .Distinct()
            .ToList();

        if (communityIds is { Count: > 0 })
        {
            await communities.UpdateManyAsync(
                Builders<Community>.Filter.And(
                    Builders<Community>.Filter.In(x => x.Id, communityIds),
                    Builders<Community>.Filter.Gt(x => x.MemberCount, 0)),
                Builders<Community>.Update.Inc(x => x.MemberCount, -1));
        }

        if (CloudinaryImageHelper.IsCloudinaryUrl(deletedUser.ProfileImage))
            await CloudinaryImageHelper.TryDeleteImageIfCloudinaryAsync(
                cloudinaryFactory(), deletedUser.ProfileImage, $"users/{id}/profile");

        return Results.Ok(new { message = "User deleted successfully.", id });
    }
}
