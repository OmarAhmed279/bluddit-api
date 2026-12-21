using System.Net;

namespace Bluddit.Api.Tests;

[Collection("Api")]
public class AuthTests(ApiFixture api)
{
    [Fact]
    public async Task ValidToken_Returns200() =>
        Assert.Equal(HttpStatusCode.OK, (await api.Alice.Client.PostAsync("/auth", null)).StatusCode);

    [Fact]
    public async Task Register_TakenUsername_Returns409()
    {
        var res = await api.Anonymous.PostAsJsonAsync("/users",
            new { username = api.Alice.Username, password = "TestPassword123!" });
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
    }

    [Fact]
    public async Task Login_WrongPassword_Returns401()
    {
        var res = await api.Anonymous.PostAsJsonAsync("/auth/login",
            new { username = api.Alice.Username, password = "wrong-password" });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Login_UnknownUser_Returns401()
    {
        var res = await api.Anonymous.PostAsJsonAsync("/auth/login",
            new { username = ApiFixture.Unique("nobody"), password = "TestPassword123!" });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task GarbageToken_Returns401()
    {
        using var client = api.ClientWithToken("not.a.token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/auth", null)).StatusCode);
    }

    // Admin's contents with Bob's signature: the signature no longer matches
    [Fact]
    public async Task EditedToken_Returns401()
    {
        var bob = api.Bob.Token.Split('.');
        var admin = api.Admin.Token.Split('.');
        using var client = api.ClientWithToken($"{bob[0]}.{admin[1]}.{bob[2]}");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/auth", null)).StatusCode);
    }
}
