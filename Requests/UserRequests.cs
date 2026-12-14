using System.ComponentModel.DataAnnotations;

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
}

public record ChangePasswordRequest
{
    [Required]
    public string CurrentPassword { get; init; } = string.Empty;

    [Required]
    [MinLength(8)]
    public string NewPassword { get; init; } = string.Empty;
}