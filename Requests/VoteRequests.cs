using System.ComponentModel.DataAnnotations;

namespace Bluddit.Api.Requests;

public record UpdateVoteRequest()
{
    [Required] public required int Value { get; init; }
};

public record CreateVoteRequest
{
    public string? PostId { get; init; }
    public string? CommentId { get; init; }
    [Required] public required int Value { get; init; }
};