using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Bluddit.Api.Tests;

public class ProfileUpdateTests
{
    [Fact]
    public async Task ProfileUpdates_PersistWithoutImageService()
    {
        await using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var username = ApiFixture.Unique("pu");
        const string password = "TestPassword123!";
        var registration = await client.PostAsJsonAsync("/users", new { username, password });
        registration.EnsureSuccessStatusCode();
        var id = (await registration.JsonAsync()).GetProperty("id").GetString()!;
        try
        {
            var login = await client.PostAsJsonAsync("/auth/login", new { username, password });
            login.EnsureSuccessStatusCode();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer", (await login.JsonAsync()).GetProperty("token").GetString());

            using var update = new MultipartFormDataContent
            {
                { new StringContent(username), "username" },
                { new StringContent("Updated biography"), "biography" },
                { new StringContent("true"), "removeProfileImage" }
            };
            var response = await client.PutAsync($"/users/{id}", update);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var saved = (await client.GetFromJsonAsync<JsonElement>($"/users/{id}")).GetProperty("result");
            Assert.Equal("Updated biography", saved.GetProperty("biography").GetString());
            Assert.Equal("", saved.GetProperty("profileImage").GetString());
        }
        finally
        {
            await client.DeleteAsync($"/users/{id}");
        }
    }
}
