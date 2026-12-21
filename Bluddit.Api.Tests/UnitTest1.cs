using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Bluddit.Api.Tests;

public class BludditEndpointTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    private async Task<(string UserId, string Token)> RegisterAndLoginAsync()
    {
        var username = $"testuser_{Guid.NewGuid():N}";
        var password = "TestPassword123!";

        // POST /users (AuthEndpoints.Register)
        var registerRes = await _client.PostAsJsonAsync("/users", new { username, password });
        Assert.Equal(HttpStatusCode.Created, registerRes.StatusCode);
        var registerJson = await registerRes.Content.ReadFromJsonAsync<JsonElement>();
        var userId = registerJson.GetProperty("id").GetString()!;

        // POST /auth/login (AuthEndpoints.Login)
        var loginRes = await _client.PostAsJsonAsync("/auth/login", new { username, password });
        Assert.Equal(HttpStatusCode.OK, loginRes.StatusCode);
        var loginJson = await loginRes.Content.ReadFromJsonAsync<JsonElement>();
        var token = loginJson.GetProperty("token").GetString()!;

        return (userId, token);
    }

    private void SetAuth(string token) =>
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    [Fact]
    public async Task PublicEndpoints_ReturnOk()
    {
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/posts")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/users")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/communities")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/comments")).StatusCode);
    }

    [Fact]
    public async Task AuthProtectedEndpoint_WithoutToken_Returns401()
    {
        _client.DefaultRequestHeaders.Authorization = null;
        var res = await _client.PostAsync("/auth", null);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task GetById_WithInvalidObjectId_Returns400()
    {
        var res = await _client.GetAsync("/posts/not-a-valid-object-id");
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Auth_RegisterLoginAndCheckAuth_Succeeds()
    {
        var (_, token) = await RegisterAndLoginAsync();
        SetAuth(token);

        var checkRes = await _client.PostAsync("/auth", null);
        Assert.Equal(HttpStatusCode.OK, checkRes.StatusCode);
    }

    [Fact]
    public async Task Community_CreateUpdateDelete_Flow()
    {
        var (_, token) = await RegisterAndLoginAsync();
        SetAuth(token);

        // Create
        var name = $"comm_{Guid.NewGuid():N}";
        var createRes = await _client.PostAsJsonAsync("/communities", new
        {
            name,
            description = "Integration test community"
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var communityId = (await createRes.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetString()!;

        // Get by ID
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"/communities/{communityId}")).StatusCode);

        // Update
        var updateRes = await _client.PutAsJsonAsync($"/communities/{communityId}", new
        {
            name,
            description = "Updated description"
        });
        Assert.Equal(HttpStatusCode.OK, updateRes.StatusCode);

        // Delete
        Assert.Equal(HttpStatusCode.OK, (await _client.DeleteAsync($"/communities/{communityId}")).StatusCode);
    }

    [Fact]
    public async Task Posts_Search_EmptyTerm_Returns400()
    {
        var res = await _client.GetAsync("/posts/search?name=");
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Vote_WithInvalidValue_Returns400()
    {
        var (_, token) = await RegisterAndLoginAsync();
        SetAuth(token);

        var res = await _client.PostAsJsonAsync("/votes", new
        {
            postId = "507f1f77bcf86cd799439011",
            value = 99
        });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }
}
