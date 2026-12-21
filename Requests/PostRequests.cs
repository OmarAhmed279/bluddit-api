using System.ComponentModel.DataAnnotations;

namespace Bluddit.Api.Requests;

public record CreatePostRequest
{
    public required string CommunityId { get; init; }
    //public required string AuthorId { get; init; } I think this is unnecessary because JWT token has userid
    [Required, StringLength(300, MinimumLength = 1)]
    public required string Title {get; init; }
    [Required, StringLength(40000, MinimumLength = 1)]
    public required string Body {get; init; }
    public IFormFile? Image { get; init; }
}

public record UpdatePostRequest()
{
    [Required, StringLength(300, MinimumLength = 1)]
    public required string Title { get; init; }

    [Required, StringLength(40000)]
    public required string Body { get; init; } = string.Empty;
}
