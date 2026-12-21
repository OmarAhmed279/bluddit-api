using System.Net;
using System.Text.Json;

namespace Bluddit.Api.Tests;

[Collection("Api")]
public class PostTests(ApiFixture api)
{
    [Fact]
    public async Task Create_AsMember_SetsAuthorFromToken()
    {
        var id = await api.NewPostAsync(api.Alice, "My title");
        var post = (await api.Anonymous.GetFromJsonAsync<JsonElement>($"/posts/{id}")).GetProperty("result");
        Assert.Equal(api.Alice.Id, post.GetProperty("authorId").GetString());
        Assert.Equal("My title", post.GetProperty("title").GetString());
    }

    [Fact]
    public async Task Create_NotMember_Returns403() =>
        Assert.Equal(HttpStatusCode.Forbidden, await CreateAsync(api.Bob, api.CommunityId, "Title", "Body"));

    [Fact]
    public async Task Create_UnknownCommunity_Returns404() =>
        Assert.Equal(HttpStatusCode.NotFound, await CreateAsync(api.Alice, ApiFixture.MissingId, "Title", "Body"));

    [Fact]
    public async Task Create_InvalidCommunityId_Returns400() =>
        Assert.Equal(HttpStatusCode.BadRequest, await CreateAsync(api.Alice, "abc", "Title", "Body"));

    [Theory]
    [InlineData(0, 10)] // no title
    [InlineData(301, 10)] // title too long
    [InlineData(10, 0)] // no body
    [InlineData(10, 40001)] // body too long
    public async Task Create_InvalidLengths_Returns400(int titleLength, int bodyLength) =>
        Assert.Equal(HttpStatusCode.BadRequest, await CreateAsync(api.Alice, api.CommunityId,
            new string('a', titleLength), new string('b', bodyLength)));

    [Fact]
    public async Task Update_ByAuthor_IsSaved()
    {
        var id = await api.NewPostAsync(api.Alice);
        var res = await api.Alice.Client.PutAsJsonAsync($"/posts/{id}", new { title = "New", body = "New body" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var post = (await api.Anonymous.GetFromJsonAsync<JsonElement>($"/posts/{id}")).GetProperty("result");
        Assert.Equal("New", post.GetProperty("title").GetString());
        Assert.Equal("New body", post.GetProperty("content").GetString());
    }

    [Fact]
    public async Task Update_NotAuthor_Returns403()
    {
        var res = await api.Bob.Client.PutAsJsonAsync($"/posts/{api.PostId}", new { title = "x", body = "x" });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Update_BlankTitle_Returns400()
    {
        var res = await api.Alice.Client.PutAsJsonAsync($"/posts/{api.PostId}", new { title = "   ", body = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Update_UnknownId_Returns404()
    {
        var res = await api.Alice.Client.PutAsJsonAsync($"/posts/{ApiFixture.MissingId}",
            new { title = "x", body = "x" });
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Delete_NotAuthorOrModerator_Returns403() =>
        Assert.Equal(HttpStatusCode.Forbidden,
            (await api.Bob.Client.DeleteAsync($"/posts/{api.PostId}")).StatusCode);

    [Fact]
    public async Task Delete_ByAuthor_RemovesIt()
    {
        var id = await api.NewPostAsync(api.Alice);
        Assert.Equal(HttpStatusCode.OK, (await api.Alice.Client.DeleteAsync($"/posts/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Anonymous.GetAsync($"/posts/{id}")).StatusCode);
    }

    [Fact]
    public async Task Delete_MembersPost_ByCommunityOwner_Returns200()
    {
        var member = await api.NewUserAsync();
        await api.JoinAsync(member, api.CommunityId);
        var id = await api.NewPostAsync(member);
        Assert.Equal(HttpStatusCode.OK, (await api.Alice.Client.DeleteAsync($"/posts/{id}")).StatusCode);
    }

    [Fact]
    public async Task Search_IgnoresCase()
    {
        var word = ApiFixture.Unique("word");
        var id = await api.NewPostAsync(api.Alice, $"Hello {word} there");
        var found = await api.Anonymous.GetFromJsonAsync<JsonElement>($"/posts/search?name={word.ToUpper()}");
        Assert.Equal(1, found.GetArrayLength());
        Assert.True(found.HasId(id));
    }

    // ".*" would match everything if it were treated as a regex
    [Fact]
    public async Task Search_TreatsSymbolsAsPlainText()
    {
        var found = await api.Anonymous.GetFromJsonAsync<JsonElement>("/posts/search?name=.*");
        Assert.False(found.HasId(api.PostId));
    }

    [Fact]
    public async Task Comments_ReturnsOnlyThatPostsComments()
    {
        var first = await api.NewPostAsync(api.Alice);
        var second = await api.NewPostAsync(api.Alice);
        var commentId = await api.NewCommentAsync(api.Bob, first);

        Assert.True((await api.Anonymous.GetFromJsonAsync<JsonElement>($"/posts/{first}/comments")).HasId(commentId));
        Assert.Equal(0,
            (await api.Anonymous.GetFromJsonAsync<JsonElement>($"/posts/{second}/comments")).GetArrayLength());
    }

    private static async Task<HttpStatusCode> CreateAsync(TestUser user, string communityId, string title,
        string body) =>
        (await user.Client.PostAsJsonAsync("/posts", new { communityId, title, body })).StatusCode;
}
