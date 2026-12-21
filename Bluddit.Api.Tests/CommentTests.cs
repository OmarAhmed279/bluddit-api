using System.Net;
using System.Text.Json;

namespace Bluddit.Api.Tests;

[Collection("Api")]
public class CommentTests(ApiFixture api)
{
    [Fact]
    public async Task Create_Reply_SavesParentAndAuthor()
    {
        var parentId = await api.NewCommentAsync(api.Alice, api.PostId);
        var replyId = await api.NewCommentAsync(api.Bob, api.PostId, parentId);

        var reply = (await api.Anonymous.GetFromJsonAsync<JsonElement>($"/comments/{replyId}")).GetProperty("result");
        Assert.Equal(parentId, reply.GetProperty("parentId").GetString());
        Assert.Equal(api.Bob.Id, reply.GetProperty("authorId").GetString());
    }

    [Theory]
    [InlineData("abc", HttpStatusCode.BadRequest)]
    [InlineData(ApiFixture.MissingId, HttpStatusCode.NotFound)]
    public async Task Create_BadPost_Fails(string postId, HttpStatusCode expected)
    {
        var res = await api.Bob.Client.PostAsJsonAsync("/comments", new { postId, content = "x" });
        Assert.Equal(expected, res.StatusCode);
    }

    [Theory]
    [InlineData("abc", HttpStatusCode.BadRequest)]
    [InlineData(ApiFixture.MissingId, HttpStatusCode.NotFound)]
    public async Task Create_BadParent_Fails(string parentId, HttpStatusCode expected)
    {
        var res = await api.Bob.Client.PostAsJsonAsync("/comments",
            new { postId = api.PostId, parentId, content = "x" });
        Assert.Equal(expected, res.StatusCode);
    }

    [Fact]
    public async Task Update_ByAuthor_IsSaved()
    {
        var id = await api.NewCommentAsync(api.Bob, api.PostId);
        var res = await api.Bob.Client.PutAsJsonAsync($"/comments/{id}",
            new { postId = api.PostId, content = "edited" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var saved = (await api.Anonymous.GetFromJsonAsync<JsonElement>($"/comments/{id}")).GetProperty("result");
        Assert.Equal("edited", saved.GetProperty("content").GetString());
    }

    [Fact]
    public async Task UpdateAndDelete_NotAuthor_Return403()
    {
        var id = await api.NewCommentAsync(api.Alice, api.PostId);
        var update = await api.Bob.Client.PutAsJsonAsync($"/comments/{id}",
            new { postId = api.PostId, content = "hacked" });
        Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Bob.Client.DeleteAsync($"/comments/{id}")).StatusCode);
    }

    [Fact]
    public async Task Delete_ByAuthor_RemovesIt()
    {
        var id = await api.NewCommentAsync(api.Bob, api.PostId);
        Assert.Equal(HttpStatusCode.OK, (await api.Bob.Client.DeleteAsync($"/comments/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Anonymous.GetAsync($"/comments/{id}")).StatusCode);
    }

    [Fact]
    public async Task Delete_ByAdmin_Returns200()
    {
        var id = await api.NewCommentAsync(api.Bob, api.PostId);
        Assert.Equal(HttpStatusCode.OK, (await api.Admin.Client.DeleteAsync($"/comments/{id}")).StatusCode);
    }
}
