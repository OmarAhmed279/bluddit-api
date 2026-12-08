namespace  Bluddit.Api.Requests;

public record CreateCommentRequest()
{   
    //public required string AuthorId  {get; init;} we get authorid from JWT token, so i removed this -omar
    public required string PostId {get; init;}
    public string? ParentId {get; init;}
    public required string Content {get; init;}
}

public record UpdateCommentRequest();

