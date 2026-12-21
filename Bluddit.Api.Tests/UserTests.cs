using System.Net;
using System.Text.Json;

namespace Bluddit.Api.Tests;

[Collection("Api")]
public class UserTests(ApiFixture api)
{
    [Fact]
    public async Task GetById_ReturnsUser()
    {
        var json = await api.Anonymous.GetFromJsonAsync<JsonElement>($"/users/{api.Alice.Id}");
        Assert.Equal(api.Alice.Username, json.GetProperty("result").GetProperty("username").GetString());
    }

    [Fact]
    public async Task Update_OwnProfile_IsSaved()
    {
        var user = await api.NewUserAsync();
        var username = ApiFixture.Unique("new");

        var res = await user.Client.PutAsJsonAsync($"/users/{user.Id}", new { username, biography = "hello" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var saved = (await api.Anonymous.GetFromJsonAsync<JsonElement>($"/users/{user.Id}")).GetProperty("result");
        Assert.Equal(username, saved.GetProperty("username").GetString());
        Assert.Equal("hello", saved.GetProperty("biography").GetString());
    }

    [Fact]
    public async Task Update_SomeoneElse_Returns403()
    {
        var res = await api.Bob.Client.PutAsJsonAsync($"/users/{api.Alice.Id}",
            new { username = ApiFixture.Unique("hack") });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Update_SomeoneElse_AsAdmin_Returns200()
    {
        var user = await api.NewUserAsync();
        var res = await api.Admin.Client.PutAsJsonAsync($"/users/{user.Id}",
            new { username = ApiFixture.Unique("adm") });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task Update_TakenUsername_IgnoresCase_Returns409()
    {
        var res = await api.Bob.Client.PutAsJsonAsync($"/users/{api.Bob.Id}",
            new { username = api.Alice.Username.ToUpper() });
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
    }

    [Theory]
    [InlineData(2, 0)] // username too short
    [InlineData(31, 0)] // username too long
    [InlineData(10, 501)] // biography too long
    public async Task Update_InvalidLengths_Returns400(int usernameLength, int biographyLength)
    {
        var res = await api.Bob.Client.PutAsJsonAsync($"/users/{api.Bob.Id}",
            new { username = new string('a', usernameLength), biography = new string('b', biographyLength) });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_OnlyNewPasswordWorks()
    {
        var user = await api.NewUserAsync();
        const string newPassword = "BrandNewPassword1!";

        var res = await user.Client.PutAsJsonAsync($"/users/{user.Id}/password",
            new { currentPassword = user.Password, newPassword });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        Assert.Equal(HttpStatusCode.OK, await LoginAsync(user.Username, newPassword));
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginAsync(user.Username, user.Password));
    }

    [Theory]
    [InlineData("wrong-password", "BrandNewPassword1!")]
    [InlineData("TestPassword123!", "short")]
    public async Task ChangePassword_InvalidInput_Returns400(string currentPassword, string newPassword)
    {
        var res = await api.Bob.Client.PutAsJsonAsync($"/users/{api.Bob.Id}/password",
            new { currentPassword, newPassword });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_SomeoneElse_EvenAdmin_Returns403()
    {
        var res = await api.Admin.Client.PutAsJsonAsync($"/users/{api.Alice.Id}/password",
            new { currentPassword = api.Alice.Password, newPassword = "BrandNewPassword1!" });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Delete_SomeoneElse_Returns403() =>
        Assert.Equal(HttpStatusCode.Forbidden,
            (await api.Bob.Client.DeleteAsync($"/users/{api.Alice.Id}")).StatusCode);

    [Fact]
    public async Task Delete_Self_RemovesUser()
    {
        var user = await api.NewUserAsync();
        Assert.Equal(HttpStatusCode.OK, (await user.Client.DeleteAsync($"/users/{user.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Anonymous.GetAsync($"/users/{user.Id}")).StatusCode);
    }

    [Fact]
    public async Task Delete_SomeoneElse_AsAdmin_Returns200()
    {
        var user = await api.NewUserAsync();
        Assert.Equal(HttpStatusCode.OK, (await api.Admin.Client.DeleteAsync($"/users/{user.Id}")).StatusCode);
    }

    [Fact]
    public async Task Posts_ReturnsOnlyThatUsersPosts()
    {
        var alice = await api.Anonymous.GetFromJsonAsync<JsonElement>($"/users/{api.Alice.Id}/posts");
        Assert.True(alice.HasId(api.PostId));

        var bob = await api.Anonymous.GetFromJsonAsync<JsonElement>($"/users/{api.Bob.Id}/posts");
        Assert.False(bob.HasId(api.PostId));
    }

    [Fact]
    public async Task Comments_NewestFirst_AndNumWorks()
    {
        var user = await api.NewUserAsync();
        await api.NewCommentAsync(user, api.PostId);
        await Task.Delay(20); // so the two dates differ
        var newest = await api.NewCommentAsync(user, api.PostId);

        var all = await api.Anonymous.GetFromJsonAsync<JsonElement>($"/users/{user.Id}/comments");
        Assert.Equal(2, all.GetArrayLength());

        var one = await api.Anonymous.GetFromJsonAsync<JsonElement>($"/users/{user.Id}/comments?num=1");
        Assert.Equal(1, one.GetArrayLength());
        Assert.True(one.HasId(newest));
    }

    [Fact]
    public async Task Votes_ReturnsThatUsersVotes()
    {
        var user = await api.NewUserAsync();
        var voteId = await api.NewVoteAsync(user, api.PostId, -1);

        var votes = await api.Anonymous.GetFromJsonAsync<JsonElement>($"/users/{user.Id}/votes");
        Assert.Equal(1, votes.GetArrayLength());
        Assert.True(votes.HasId(voteId));
        Assert.Equal(-1, votes[0].GetProperty("value").GetInt32());
    }

    private async Task<HttpStatusCode> LoginAsync(string username, string password) =>
        (await api.Anonymous.PostAsJsonAsync("/auth/login", new { username, password })).StatusCode;
}
