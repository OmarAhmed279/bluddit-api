namespace Bluddit.Api.Requests;

public record CreateCommunityRequest()
{
    public required string OwnerId { get; init; }
    public required string Name { get; init; }
    public required string? Description { get; init; }
}
public record DeleteCommunityRequest();
public record UpdateCommunityRequest();