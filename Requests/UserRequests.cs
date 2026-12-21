using System.ComponentModel.DataAnnotations;
using Bluddit.Api.Models;

namespace Bluddit.Api.Requests;

public record UpdateUserRequest
{
    [Required]
    [StringLength(30, MinimumLength = 3,
        ErrorMessage = "Username must be between 3 and 30 characters.")]
    public string Username { get; init; } = string.Empty;

    [StringLength(500,
        ErrorMessage = "Biography cannot exceed 500 characters.")]
    public string? Biography { get; init; }
    
    public List<CommunityMembership>? CommunityMemberships { get; set; }
    public bool? IsAdmin { get; set; }
    
    public IFormFile? ProfileImage { get; init; }
    public bool RemoveProfileImage { get; init; }
    public bool ClearCommunityMemberships { get; init; }
}

public record ChangePasswordRequest
{
    [Required] public string CurrentPassword { get; init; } = string.Empty;

    [Required] [MinLength(8)] public string NewPassword { get; init; } = string.Empty;
}