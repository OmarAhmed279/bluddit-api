using System.ComponentModel.DataAnnotations;

namespace Bluddit.Api.Requests;

//TODO: finish VoteRequests.cs
public record UpdateVoteRequest();

public record CreateVoteRequest
{
    [Required]
    public required string PostId { get; init; }
    //public required string AuthorId { get; init; } I think this is unnecessary because JWT token has userid
    [Required]
    public required int Value { get; init; }
};