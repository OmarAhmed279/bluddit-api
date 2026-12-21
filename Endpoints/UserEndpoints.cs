using System.Security.Claims;
using Bluddit.Api.Models;
using Bluddit.Api.Requests;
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
        group.MapPut("/{id}", UpdateUser).RequireAuthorization();
        group.MapPut("/{id}/password", ChangePassword).RequireAuthorization();
        group.MapDelete("/{id}", DeleteUser).RequireAuthorization();
    }

    private static async Task<IResult> GetAll(string? sortBy, int? order, int? num, IMongoCollection<User> users)
    {
        var result = users.Find(x => true);
        switch (sortBy)
        {
            case "karma":
                switch (order)
                {
                    case 1:
                        result.SortBy(x => x.Karma);
                        break;
                    case -1:
                        result.SortByDescending(x => x.Karma);
                        break;
                    case null:
                        result.SortBy(x => x.Karma);
                        break;
                    default:
                        return Results.BadRequest(new { message = "Invalid order format." });
                }

                break;
            case "username":
                switch (order)
                {
                    case 1:
                        result.SortBy(x => x.Username);
                        break;
                    case -1:
                        result.SortByDescending(x => x.Username);
                        break;
                    case null:
                        result.SortBy(x => x.Username);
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

    private static async Task<IResult> GetById(string id, IMongoCollection<User> users)
    {
        //TODO: don't send entire User object, sanitize it because not all information should be sent
        if (!ObjectId.TryParse(id, out _))
        {
            return Results.BadRequest(new { message = "Invalid ID format." });
        }

        var result = await users.Find(x => x.Id == id).FirstOrDefaultAsync();
        return result != null
            ? Results.Ok(new { message = "User found.", result })
            : Results.NotFound(new { message = "User not found." });
    }

    private static async Task<IResult> GetVotesByUserId(string id, int? num, IMongoCollection<Vote> votes)
    {
        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid user ID format." });

        if (num.HasValue && num.Value <= 0)
            return Results.BadRequest(new { message = "Number of votes must be greater than zero." });

        var filter = Builders<Vote>.Filter.Eq(x => x.UserId, id);

        IFindFluent<Vote, Vote> query = votes.Find(filter).SortByDescending(x => x.CreationDate);

        if (num.HasValue)
            query = query.Limit(num.Value);

        var result = await query.ToListAsync();

        return Results.Ok(result);
    }

    private static async Task<IResult> GetPostsByUserId(string id, int? num, IMongoCollection<Post> posts)
    {
        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid user ID format." });

        if (num.HasValue && num.Value <= 0)
            return Results.BadRequest(new { message = "Number of posts must be greater than zero." });

        var filter = Builders<Post>.Filter.Eq(x => x.AuthorId, id);

        IFindFluent<Post, Post> query = posts.Find(filter).SortByDescending(x => x.CreationDate);

        if (num.HasValue)
            query = query.Limit(num.Value);

        var result = await query.ToListAsync();

        return Results.Ok(result);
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

        var result = await query.ToListAsync();

        return Results.Ok(result);
    }
    
    private static async Task<IResult> UpdateUser(
        string id,
        UpdateUserRequest request,
        ClaimsPrincipal user,
        IMongoCollection<User> users,
        IMongoCollection<Community> communities)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var isAdmin = user.IsInRole("admin");

        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid ID format." });

        if (!isAdmin && userId != id)
            return Results.Forbid();

        var existingUser = await users.Find(x => x.Id == id).FirstOrDefaultAsync();

        if (existingUser == null)
            return Results.NotFound(new { message = "User not found." });
        
        var username = request.Username.Trim();

        var usernameExists = await users
            .Find(x => x.Username.ToLower() == username.ToLower() && x.Id != id)
            .AnyAsync();

        if (usernameExists)
            return Results.Conflict(new { message = "Username is already taken." });
        
        var biography = string.IsNullOrWhiteSpace(request.Biography) ? null : request.Biography.Trim();
        if (biography?.Length > 500)
            return Results.BadRequest(new { message = "Biography cannot exceed 500 characters." });
        
        var update = Builders<User>.Update
            .Set(x => x.Username, username)
            .Set(x => x.Biography, biography);
        
        var profileImage = existingUser.ProfileImage;
        if (request.ProfileImageUrl != null)
        {
            profileImage = request.ProfileImageUrl.Trim();
            update = update.Set(x => x.ProfileImage, profileImage);
        }
        
        var isAdministrator = existingUser.IsAdministrator;
        if (request.IsAdmin.HasValue)
        {
            if (!isAdmin)
                return Results.Forbid();

            isAdministrator = request.IsAdmin.Value;
            update = update.Set(x => x.IsAdministrator, isAdministrator);
        }
        
        var updatedMemberships = existingUser.CommunityMemberships;
        if (request.CommunityMemberships != null)
        {
            foreach (var membership in request.CommunityMemberships)
            {
                if (!ObjectId.TryParse(membership.CommunityId, out _))
                    return Results.BadRequest(new { message = $"Invalid community ID format: {membership.CommunityId}" });
            }

            var existingRoles = existingUser.CommunityMemberships?
                .ToDictionary(m => m.CommunityId, m => m.Role) ?? new();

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
            var newIds = updatedMemberships.Select(m => m.CommunityId).ToHashSet();

            var addedIds = newIds.Except(existingIds).ToList();
            var removedIds = existingIds.Except(newIds).ToList();

            if (addedIds.Count > 0)
            {
                await communities.UpdateManyAsync(
                    Builders<Community>.Filter.In(x => x.Id, addedIds),
                    Builders<Community>.Update.Inc(x => x.MemberCount, 1));
            }

            if (removedIds.Count > 0)
            {
                await communities.UpdateManyAsync(
                    Builders<Community>.Filter.In(x => x.Id, removedIds),
                    Builders<Community>.Update.Inc(x => x.MemberCount, -1));
            }

            update = update.Set(x => x.CommunityMemberships, updatedMemberships);
        }

        await users.UpdateOneAsync(x => x.Id == id, update);

        return Results.Ok(new
        {
            message = "User updated successfully.",
            userId = id,
            username,
            biography,
            profileImage,
            isAdministrator,
            communityMemberships = updatedMemberships
        });
    }


    private static async Task<IResult> ChangePassword(string id, ChangePasswordRequest request, ClaimsPrincipal user,
        IMongoCollection<User> users)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid ID format." });

        if (userId != id)
            return Results.Forbid();

        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 8)
            return Results.BadRequest(new { message = "New password must be at least 8 characters." });

        var existingUser = await users.Find(x => x.Id == id).FirstOrDefaultAsync();

        if (existingUser == null)
            return Results.NotFound(new { message = "User not found." });

        // Verify the current password using your existing password-hashing mechanism.
        if (!BCrypt.Net.BCrypt.Verify(request.CurrentPassword, existingUser.PasswordHash))
            return Results.BadRequest(new { message = "Current password is incorrect." });

        // Hash the new password before saving it.
        var newPasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);

        var update = Builders<User>.Update.Set(x => x.PasswordHash, newPasswordHash);

        await users.UpdateOneAsync(x => x.Id == id, update);

        return Results.Ok(new { message = "Password changed successfully." });
    }

    private static async Task<IResult> DeleteUser(string id, ClaimsPrincipal user, IMongoCollection<User> users)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var isAdmin = user.IsInRole("admin");

        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out _))
        {
            return Results.BadRequest(new { message = "Invalid ID format." });
        }

        if (!isAdmin && userId != id)
        {
            return Results.Forbid();
        }

        var result = await users.DeleteOneAsync(x => x.Id == id);
        return result.DeletedCount == 0
            ? Results.NotFound(new { message = $"Comment '{id}' not found." }) //this is definitely unnecessary
            : Results.Ok(new { message = "Comment deleted successfully.", id });
    }
}