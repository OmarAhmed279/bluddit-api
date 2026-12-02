namespace  Bluddit.Api.Requests;

public record CreateCommentRequest()
{   
    public required string AuthorId  {get; init;}
    public required string PostId {get; init;}
    public string? ParentId {get; init;}
    public required string Content {get; init;}
}

public record UpdateCommentRequest();

public record DeleteCommentRequest();

