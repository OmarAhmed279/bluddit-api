using System.ComponentModel.DataAnnotations;

namespace Bluddit.Api.Requests;

public record CreateCommunityRequest()
{
    [Required, StringLength(100, MinimumLength = 1)]
    public required string Name { get; init; }

    public string? Description { get; init; }
    public IFormFile? BannerImage { get; init; }
    public IFormFile? ProfileImage { get; init; }
    public List<string>? RulesList { get; init; }
}

public record UpdateCommunityRequest
{
    public string? Name { get; init; }
    public string? Description { get; init; }
    public IFormFile? BannerImage { get; init; }
    public IFormFile? ProfileImage { get; init; }
    
    public bool RemoveBannerImage { get; init; }
    
    public bool RemoveProfileImage { get; init; }
    public bool UpdateRules { get; init; }
    public List<string>? RulesList { get; init; }
}
