using System.Net;
using System.Text.Json;

namespace Bluddit.Api.Tests;

[Collection("Api")]
public class CommunityTests(ApiFixture api)
{
    [Fact]
    public async Task Create_SetsOwnerFromToken()
    {
        var id = await api.NewCommunityAsync(api.Bob);
        var json = await api.Anonymous.GetFromJsonAsync<JsonElement>($"/communities/{id}");
        Assert.Equal(api.Bob.Id, json.GetProperty("result").GetProperty("ownerId").GetString());
    }

    [Fact]
    public async Task Create_TakenName_Returns409()
    {
        var name = ApiFixture.Unique("tc");
        await api.NewCommunityAsync(api.Alice, name);
        var res = await api.Bob.Client.PostAsJsonAsync("/communities", new { name });
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task Create_InvalidNameLength_Returns400(int length)
    {
        var res = await api.Bob.Client.PostAsJsonAsync("/communities", new { name = new string('a', length) });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Update_ByOwner_ChangesOnlyWhatWasSent()
    {
        var name = ApiFixture.Unique("tc");
        var id = await api.NewCommunityAsync(api.Alice, name);

        var res = await api.Alice.Client.PutAsJsonAsync($"/communities/{id}", new { description = "changed" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var saved = (await api.Anonymous.GetFromJsonAsync<JsonElement>($"/communities/{id}")).GetProperty("result");
        Assert.Equal("changed", saved.GetProperty("description").GetString());
        Assert.Equal(name, saved.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Update_NotOwner_Returns403()
    {
        var res = await api.Bob.Client.PutAsJsonAsync($"/communities/{api.CommunityId}", new { description = "x" });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Update_Empty_Returns400()
    {
        var res = await api.Alice.Client.PutAsJsonAsync($"/communities/{api.CommunityId}", new { });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Update_UnknownId_Returns404()
    {
        var res = await api.Alice.Client.PutAsJsonAsync($"/communities/{ApiFixture.MissingId}",
            new { description = "x" });
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Delete_NotOwner_Returns403() =>
        Assert.Equal(HttpStatusCode.Forbidden,
            (await api.Bob.Client.DeleteAsync($"/communities/{api.CommunityId}")).StatusCode);

    [Fact]
    public async Task Delete_ByOwner_RemovesIt()
    {
        var id = await api.NewCommunityAsync(api.Alice);
        Assert.Equal(HttpStatusCode.OK, (await api.Alice.Client.DeleteAsync($"/communities/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Anonymous.GetAsync($"/communities/{id}")).StatusCode);
    }

    [Fact]
    public async Task Delete_ByAdmin_Returns200()
    {
        var id = await api.NewCommunityAsync(api.Alice);
        Assert.Equal(HttpStatusCode.OK, (await api.Admin.Client.DeleteAsync($"/communities/{id}")).StatusCode);
    }

    [Fact]
    public async Task Posts_ReturnsOnlyThatCommunitysPosts()
    {
        var posts = await api.Anonymous.GetFromJsonAsync<JsonElement>($"/communities/{api.CommunityId}/posts");
        Assert.True(posts.HasId(api.PostId));

        var emptyId = await api.NewCommunityAsync(api.Alice);
        var none = await api.Anonymous.GetFromJsonAsync<JsonElement>($"/communities/{emptyId}/posts");
        Assert.Equal(0, none.GetArrayLength());
    }
}
