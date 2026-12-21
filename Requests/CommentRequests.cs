using System.ComponentModel.DataAnnotations;

namespace Bluddit.Api.Requests;

public record CreateCommentRequest()
{
    public required string PostId { get; init; }
    public string? ParentId { get; init; }
    public required string Content { get; init; }
}

public record UpdateCommentRequest()
{
    [Required] public required string PostId { get; init; }
    [Required] public required string Content { get; init; }
};