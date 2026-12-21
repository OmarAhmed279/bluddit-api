using System.ComponentModel.DataAnnotations;

namespace Bluddit.Api.Requests;

//TODO: finish VoteRequests.cs
public record UpdateVoteRequest()
{
    [Required] public required string VoteId { get; init; }
    [Required] public required int Value { get; init; }
};

public record CreateVoteRequest
{
    [Required] public required string PostId { get; init; }
    [Required] public required int Value { get; init; }
};