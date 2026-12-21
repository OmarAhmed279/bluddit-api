using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Bluddit.Api.Tests;

// Uses the real database and makes one real Gemini call (in Summary_RealPost_ReturnsSummary).
public class GeminiEndpointTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>, IAsyncLifetime
{
    private readonly HttpClient _client = factory.CreateClient();
    private string _userId = "";

    // Runs before each test: make a user and log in
    public async Task InitializeAsync()
    {
        var username = $"testuser_{Guid.NewGuid():N}";
        var password = "TestPassword123!";

        var register = await _client.PostAsJsonAsync("/users", new { username, password });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        _userId = (await register.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;

        var login = await _client.PostAsJsonAsync("/auth/login", new { username, password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    // Runs after each test: delete that same user
    public async Task DisposeAsync()
    {
        if (_userId != "")
            await _client.DeleteAsync($"/users/{_userId}");
    }

    [Fact]
    public async Task Summary_WithoutToken_Returns401()
    {
        using var anonymous = factory.CreateClient();
        var res = await anonymous.PostAsync("/ai/posts/507f1f77bcf86cd799439011/summary", null);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Summary_InvalidId_Returns400()
    {
        var res = await _client.PostAsync("/ai/posts/abc/summary", null);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Summary_UnknownPost_Returns404()
    {
        var res = await _client.PostAsync("/ai/posts/000000000000000000000000/summary", null);
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Summary_RealPost_ReturnsSummary()
    {
        Assert.False(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GEMINI_API_KEY")),
            "GEMINI_API_KEY is missing from .env");

        var posts = await _client.GetFromJsonAsync<JsonElement>("/posts?num=1");
        Assert.True(posts.GetArrayLength() > 0, "No posts in the database. Add or seed some first.");
        var postId = posts[0].GetProperty("id").GetString();

        var res = await _client.PostAsync($"/ai/posts/{postId}/summary", null);
        var body = await res.Content.ReadAsStringAsync();
        Assert.True(res.StatusCode == HttpStatusCode.OK, $"Got {(int)res.StatusCode}: {body}");

        var summary = JsonDocument.Parse(body).RootElement.GetProperty("summary").GetString();
        Assert.False(string.IsNullOrWhiteSpace(summary));
    }
}
