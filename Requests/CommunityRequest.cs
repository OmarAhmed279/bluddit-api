using System.ComponentModel.DataAnnotations;

namespace Bluddit.Api.Requests;

public record CreateCommunityRequest()
{
    [Required, StringLength(100, MinimumLength = 1)]
    public required string Name { get; init; }

    public string? Description { get; init; }
}

public record UpdateCommunityRequest()
{
    public string? Name { get; init; }
    public string? Description { get; init; }
};