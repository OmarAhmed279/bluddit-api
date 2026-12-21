using System.Security.Claims;
using Bluddit.Api.Models;
using Bluddit.Api.Requests;
using CloudinaryDotNet;
using CloudinaryDotNet.Actions;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Bluddit.Api.Endpoints;

public static class CommunityEndpoints
{
    private static readonly string[] AllowedImageTypes = ["image/jpeg", "image/png", "image/webp"];
    private const long MaxImageSizeBytes = 5 * 1024 * 1024; // 5 MB

    public static void MapCommunityEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/communities");

        //public
        group.MapGet("/", GetAll);
        group.MapGet("/{id}", GetById);
        group.MapGet("{id}/posts", GetPostsByCommunityId);

        //private
        group.MapPost("/", CreateCommunity).RequireAuthorization().DisableAntiforgery();
        group.MapPut("/{id}", UpdateCommunity).RequireAuthorization().DisableAntiforgery();
        group.MapPut("/{id}/membership", JoinCommunity).RequireAuthorization();
        group.MapDelete("/{id}/membership", LeaveCommunity).RequireAuthorization();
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
                        result = result.SortBy(x => x.Upvotes);
                        break;
                    case -1:
                        result = result.SortByDescending(x => x.Upvotes);
                        break;
                    case null:
                        result = result.SortBy(x => x.Upvotes);
                        break;
                    default:
                        return Results.BadRequest(new { message = "Invalid order format." });
                }

                break;
            case "date":
                switch (order)
                {
                    case 1:
                        result = result.SortBy(x => x.CreationDate);
                        break;
                    case -1:
                        result = result.SortByDescending(x => x.CreationDate);
                        break;
                    case null:
                        result = result.SortBy(x => x.CreationDate);
                        break;
                    default:
                        return Results.BadRequest(new { message = "Invalid order format." });
                }

                break;
            case null:
                switch (order)
                {
                    case 1:
                        result = result.SortBy(x => x.Upvotes);
                        break;
                    case -1:
                        result = result.SortByDescending(x => x.Upvotes);
                        break;
                    case null:
                        result = result.SortBy(x => x.Upvotes);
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

    private static async Task<IResult> CreateCommunity(HttpRequest httpRequest, ClaimsPrincipal user,
        IMongoCollection<Community> communities, IMongoCollection<User> users, Func<Cloudinary> cloudinary)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        CreateCommunityRequest? request;
        try
        {
            if (httpRequest.HasFormContentType)
            {
                var form = await httpRequest.ReadFormAsync();
                request = new CreateCommunityRequest
                {
                    Name = form["name"].ToString(),
                    Description = form["description"].ToString(),
                    BannerImage = form.Files.GetFile("bannerImage"),
                    ProfileImage = form.Files.GetFile("profileImage"),
                    RulesList = form["rulesList"].Select(rule => rule ?? "").ToList()
                };
            }
            else if (httpRequest.HasJsonContentType())
                request = await httpRequest.ReadFromJsonAsync<CreateCommunityRequest>();
            else
                return Results.BadRequest(new { message = "Send a JSON or form request." });
        }
        catch (System.Text.Json.JsonException)
        {
            return Results.BadRequest(new { message = "Invalid community request." });
        }

        if (request is null) return Results.BadRequest(new { message = "Invalid community request." });
        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100)
            return Results.BadRequest(new { message = "Community name must be between 1 and 100 characters." });

        var rules = (request.RulesList ?? []).Select(rule => rule?.Trim() ?? "").ToList();
        if (rules.Count > 20 || rules.Any(rule => rule.Length is < 1 or > 500))
            return Results.BadRequest(new { message = "Provide up to 20 rules of 1–500 characters each." });

        if (!await users.Find(x => x.Id == userId).AnyAsync())
            return Results.Unauthorized();

        var exists = await communities
            .Find(x => x.Name == name)
            .AnyAsync();

        if (exists)
            return Results.Conflict(new { message = "Community already exists." });

        if (request.BannerImage != null &&
            await ValidateImageAsync(request.BannerImage, "Banner image") is { } bannerError)
            return bannerError;

        if (request.ProfileImage != null &&
            await ValidateImageAsync(request.ProfileImage, "Profile image") is { } profileError)
            return profileError;

        var communityId = ObjectId.GenerateNewId().ToString();
        string? bannerImageUrl = null;
        string? profileImageUrl = null;

        if (request.BannerImage != null)
        {
            await using var stream = request.BannerImage.OpenReadStream();
            var uploadResult = await cloudinary().UploadAsync(new ImageUploadParams
            {
                File = new FileDescription(request.BannerImage.FileName, stream),
                PublicId = $"communities/{communityId}/banner",
                Overwrite = true,
                Invalidate = true
            });

            if (uploadResult.Error != null)
                return Results.Problem($"Banner image upload failed: {uploadResult.Error.Message}");

            if (uploadResult.SecureUrl == null)
                return Results.Problem("Banner image upload failed: Cloudinary did not return a URL.");

            bannerImageUrl = uploadResult.SecureUrl.ToString();
        }

        if (request.ProfileImage != null)
        {
            await using var stream = request.ProfileImage.OpenReadStream();
            var uploadResult = await cloudinary().UploadAsync(new ImageUploadParams
            {
                File = new FileDescription(request.ProfileImage.FileName, stream),
                PublicId = $"communities/{communityId}/profile",
                Overwrite = true,
                Invalidate = true
            });

            if (uploadResult.Error != null || uploadResult.SecureUrl == null)
            {
                if (bannerImageUrl != null)
                    await TryDeleteCloudinaryImageAsync(cloudinary, $"communities/{communityId}/banner");

                var detail = uploadResult.Error?.Message ?? "Cloudinary did not return a URL.";
                return Results.Problem($"Profile image upload failed: {detail}");
            }

            profileImageUrl = uploadResult.SecureUrl.ToString();
        }

        var community = new Community
        {
            Id = communityId,
            OwnerId = userId,
            Name = name,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            RulesList = rules,
            BannerImageUrl = bannerImageUrl,
            ProfileImageUrl = profileImageUrl
        };

        var inserted = false;
        try
        {
            await communities.InsertOneAsync(community);
            inserted = true;
            if (!await ChangeMembership(userId, communityId, true, users, communities))
                throw new InvalidOperationException("Community owner no longer exists.");
            community.MemberCount = 1;
        }
        catch
        {
            if (inserted) await communities.DeleteOneAsync(x => x.Id == communityId);
            if (bannerImageUrl != null)
                await TryDeleteCloudinaryImageAsync(cloudinary, $"communities/{communityId}/banner");

            if (profileImageUrl != null)
                await TryDeleteCloudinaryImageAsync(cloudinary, $"communities/{communityId}/profile");

            throw;
        }

        return Results.Created($"/communities/{community.Id}", new
        {
            message = "Community created successfully.",
            community.Id,
            community
        });
    }

    private static Task<IResult> JoinCommunity(string id, ClaimsPrincipal user,
        IMongoCollection<User> users, IMongoCollection<Community> communities) =>
        SetMembership(id, user, users, communities, true);

    private static Task<IResult> LeaveCommunity(string id, ClaimsPrincipal user,
        IMongoCollection<User> users, IMongoCollection<Community> communities) =>
        SetMembership(id, user, users, communities, false);

    private static async Task<IResult> SetMembership(string id, ClaimsPrincipal user,
        IMongoCollection<User> users, IMongoCollection<Community> communities, bool join)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();
        if (!ObjectId.TryParse(id, out _)) return Results.BadRequest(new { message = "Invalid community ID." });
        if (!await communities.Find(x => x.Id == id).AnyAsync())
            return Results.NotFound(new { message = "Community not found." });
        if (!await ChangeMembership(userId, id, join, users, communities))
            return Results.NotFound(new { message = "User not found." });
        return Results.Ok(new { joined = join });
    }

    private static async Task<bool> ChangeMembership(string userId, string id, bool join,
        IMongoCollection<User> users, IMongoCollection<Community> communities)
    {
        // MongoDB array operators require an array when older users have null memberships.
        await users.UpdateOneAsync(x => x.Id == userId && x.CommunityMemberships == null,
            Builders<User>.Update.Set(x => x.CommunityMemberships, new List<CommunityMembership>()));
        var member = Builders<User>.Filter.ElemMatch(x => x.CommunityMemberships,
            m => m.CommunityId == id);
        var filter = Builders<User>.Filter.Eq(x => x.Id, userId) &
                     (join ? !member : member);
        var update = join
            ? Builders<User>.Update.AddToSet(x => x.CommunityMemberships,
                new CommunityMembership { CommunityId = id })
            : Builders<User>.Update.PullFilter(x => x.CommunityMemberships, m => m.CommunityId == id);
        var result = await users.UpdateOneAsync(filter, update);
        if (result.ModifiedCount > 0)
            await communities.UpdateOneAsync(x => x.Id == id,
                Builders<Community>.Update.Inc(x => x.MemberCount, join ? 1 : -1));
        return result.MatchedCount > 0 || await users.Find(x => x.Id == userId).AnyAsync();
    }

    private static async Task<IResult> UpdateCommunity(
        string id,
        ClaimsPrincipal user,
        [FromForm] UpdateCommunityRequest request,
        IMongoCollection<Community> communities,
        Func<Cloudinary> cloudinary)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out _))
            return Results.BadRequest(new { message = "Invalid ID format." });

        var community = await communities.Find(x => x.Id == id).FirstOrDefaultAsync();
        if (community == null)
            return Results.NotFound(new { message = "Community not found." });

        if (community.OwnerId != userId)
            return Results.Forbid();

        var hasBanner = request.BannerImage != null;
        var hasProfile = request.ProfileImage != null;

        if (hasBanner && request.RemoveBannerImage)
            return Results.BadRequest(new { message = "Cannot upload and remove the banner image in the same request." });

        if (hasProfile && request.RemoveProfileImage)
            return Results.BadRequest(new { message = "Cannot upload and remove the profile image in the same request." });

        if (request.Name == null && request.Description == null && !hasBanner && !hasProfile &&
            !request.RemoveBannerImage && !request.RemoveProfileImage && !request.UpdateRules)
            return Results.BadRequest(new { message = "Update Request is empty." });

        if (request.UpdateRules)
        {
            var rules = (request.RulesList ?? []).Select(rule => rule?.Trim() ?? "").ToList();
            if (rules.Count > 20 || rules.Any(rule => rule.Length is < 1 or > 500))
                return Results.BadRequest(new { message = "Provide up to 20 rules of 1–500 characters each." });
            community.RulesList = rules;
        }

        if (request.Name != null)
        {
            var name = request.Name.Trim();
            if (string.IsNullOrWhiteSpace(name))
                return Results.BadRequest(new { message = "Community name cannot be empty." });

            if (name != community.Name)
            {
                var exists = await communities.Find(x => x.Name == name && x.Id != id).AnyAsync();
                if (exists)
                    return Results.Conflict(new { message = "Community already exists." });
            }

            community.Name = name;
        }

        if (hasBanner && await ValidateImageAsync(request.BannerImage!, "Banner image") is { } bannerError)
            return bannerError;

        if (hasProfile && await ValidateImageAsync(request.ProfileImage!, "Profile image") is { } profileError)
            return profileError;

        var oldBannerUrl = community.BannerImageUrl;
        var oldProfileUrl = community.ProfileImageUrl;
        var bannerUploaded = false;
        var profileUploaded = false;

        if (hasBanner)
        {
            await using var stream = request.BannerImage!.OpenReadStream();
            var uploadResult = await cloudinary().UploadAsync(new ImageUploadParams
            {
                File = new FileDescription(request.BannerImage.FileName, stream),
                PublicId = $"communities/{community.Id}/banner",
                Overwrite = true,
                Invalidate = true
            });

            if (uploadResult.Error != null)
                return Results.Problem($"Banner image upload failed: {uploadResult.Error.Message}");

            if (uploadResult.SecureUrl == null)
                return Results.Problem("Banner image upload failed: Cloudinary did not return a URL.");

            community.BannerImageUrl = uploadResult.SecureUrl.ToString();
            bannerUploaded = true;
        }

        if (hasProfile)
        {
            await using var stream = request.ProfileImage!.OpenReadStream();
            var uploadResult = await cloudinary().UploadAsync(new ImageUploadParams
            {
                File = new FileDescription(request.ProfileImage.FileName, stream),
                PublicId = $"communities/{community.Id}/profile",
                Overwrite = true,
                Invalidate = true
            });

            if (uploadResult.Error != null || uploadResult.SecureUrl == null)
            {
                var detail = uploadResult.Error?.Message ?? "Cloudinary did not return a URL.";

                if (bannerUploaded)
                {
                    if (string.IsNullOrWhiteSpace(oldBannerUrl))
                    {
                        await TryDeleteCloudinaryImageAsync(cloudinary, $"communities/{community.Id}/banner");
                    }
                    else
                    {
                        // Fixed PublicId already overwrote the live banner in Cloudinary, so keep Mongo synced
                        await communities.UpdateOneAsync(
                            x => x.Id == community.Id,
                            Builders<Community>.Update.Set(x => x.BannerImageUrl, community.BannerImageUrl));

                        return Results.Problem($"Banner image was updated, but profile image upload failed: {detail}");
                    }
                }

                return Results.Problem($"Profile image upload failed: {detail}");
            }

            community.ProfileImageUrl = uploadResult.SecureUrl.ToString();
            profileUploaded = true;
        }

        if (request.RemoveBannerImage)
            community.BannerImageUrl = null;

        if (request.RemoveProfileImage)
            community.ProfileImageUrl = null;

        if (request.Description != null)
            community.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();

        try
        {
            var update = Builders<Community>.Update
                .Set(x => x.Name, community.Name)
                .Set(x => x.Description, community.Description)
                .Set(x => x.BannerImageUrl, community.BannerImageUrl)
                .Set(x => x.ProfileImageUrl, community.ProfileImageUrl);
            if (request.UpdateRules) update = update.Set(x => x.RulesList, community.RulesList);
            await communities.UpdateOneAsync(x => x.Id == community.Id, update);
        }
        catch
        {
            // Only clean up newly created assets; don't delete slots that overwrote an existing image
            if (bannerUploaded && string.IsNullOrWhiteSpace(oldBannerUrl))
                await TryDeleteCloudinaryImageAsync(cloudinary, $"communities/{community.Id}/banner");

            if (profileUploaded && string.IsNullOrWhiteSpace(oldProfileUrl))
                await TryDeleteCloudinaryImageAsync(cloudinary, $"communities/{community.Id}/profile");

            throw;
        }

        if (request.RemoveBannerImage && IsCloudinaryUrl(oldBannerUrl))
            await TryDeleteCloudinaryImageAsync(cloudinary, $"communities/{community.Id}/banner");

        if (request.RemoveProfileImage && IsCloudinaryUrl(oldProfileUrl))
            await TryDeleteCloudinaryImageAsync(cloudinary, $"communities/{community.Id}/profile");

        return Results.Ok(new
        {
            message = "Community updated successfully.",
            community
        });
    }

    private static async Task<IResult> DeleteCommunity(
        string id,
        ClaimsPrincipal user,
        IMongoCollection<Community> communities,
        Func<Cloudinary> cloudinary)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var isAdmin = user.IsInRole("admin");

        if (string.IsNullOrWhiteSpace(userId))
            return Results.Unauthorized();

        if (!ObjectId.TryParse(id, out _))
        {
            return Results.BadRequest(new { message = "Invalid ID format." });
        }

        var community = await communities.Find(x => x.Id == id).FirstOrDefaultAsync();

        if (community == null)
        {
            return Results.NotFound(new { message = "Community not found." });
        }

        if (!isAdmin && community.OwnerId != userId)
        {
            return Results.Forbid();
        }

        var result = await communities.DeleteOneAsync(x => x.Id == id);
        if (result.DeletedCount == 0)
            return Results.NotFound(new { message = $"Community '{id}' not found." });

        if (IsCloudinaryUrl(community.BannerImageUrl))
            await TryDeleteCloudinaryImageAsync(cloudinary, $"communities/{id}/banner");

        if (IsCloudinaryUrl(community.ProfileImageUrl))
            await TryDeleteCloudinaryImageAsync(cloudinary, $"communities/{id}/profile");

        return Results.Ok(new { message = "Community deleted successfully.", id });
    }

    private static async Task<IResult?> ValidateImageAsync(IFormFile file, string label)
    {
        if (file.Length == 0)
            return Results.BadRequest(new { message = $"{label}: file cannot be empty." });

        if (!AllowedImageTypes.Contains(file.ContentType, StringComparer.OrdinalIgnoreCase))
            return Results.BadRequest(new { message = $"{label}: only JPG, PNG, and WebP images are allowed." });

        if (file.Length > MaxImageSizeBytes)
            return Results.BadRequest(new { message = $"{label}: image size cannot exceed 5 MB." });

        var header = new byte[12];
        await using var stream = file.OpenReadStream();
        var bytesRead = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false);

        var isJpeg = bytesRead >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;
        var isPng = bytesRead >= 8 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E &&
                    header[3] == 0x47 && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A &&
                    header[7] == 0x0A;
        var isWebp = bytesRead >= 12 && header[0] == (byte)'R' && header[1] == (byte)'I' &&
                     header[2] == (byte)'F' && header[3] == (byte)'F' &&
                     header[8] == (byte)'W' && header[9] == (byte)'E' &&
                     header[10] == (byte)'B' && header[11] == (byte)'P';

        if (!isJpeg && !isPng && !isWebp)
            return Results.BadRequest(new { message = $"{label}: invalid or unsupported image file." });

        return null;
    }

    private static bool IsCloudinaryUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) &&
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Host.Equals("res.cloudinary.com", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.EndsWith(".cloudinary.com", StringComparison.OrdinalIgnoreCase));

    private static async Task TryDeleteCloudinaryImageAsync(Func<Cloudinary> cloudinary, string publicId)
    {
        try
        {
            await cloudinary().DestroyAsync(new DeletionParams(publicId));
        }
        catch
        {
            // Best-effort cleanup so a Cloudinary failure doesn't mask the primary result
        }
    }
}
