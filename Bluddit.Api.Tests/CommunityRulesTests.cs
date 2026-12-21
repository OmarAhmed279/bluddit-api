using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Bluddit.Api.Tests;

public class CommunityRulesTests
{
    [Fact]
    public async Task CreateAndEditRules_Persist()
    {
        await using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var username = ApiFixture.Unique("ru");
        const string password = "TestPassword123!";
        var registration = await client.PostAsJsonAsync("/users", new { username, password });
        registration.EnsureSuccessStatusCode();
        var userId = (await registration.JsonAsync()).GetProperty("id").GetString()!;
        string? communityId = null;
        try
        {
            var login = await client.PostAsJsonAsync("/auth/login", new { username, password });
            login.EnsureSuccessStatusCode();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer", (await login.JsonAsync()).GetProperty("token").GetString());
            using var create = new MultipartFormDataContent
            {
                { new StringContent(ApiFixture.Unique("rc")), "name" },
                { new StringContent("Be respectful\nKeep discussions civil."), "rulesList" }
            };
            var response = await client.PostAsync("/communities", create);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            communityId = (await response.JsonAsync()).GetProperty("community").GetProperty("id").GetString()!;
            var saved = (await client.GetFromJsonAsync<JsonElement>($"/communities/{communityId}")).GetProperty("result");
            Assert.Equal("Be respectful\nKeep discussions civil.", saved.GetProperty("rulesList")[0].GetString());

            using var edit = new MultipartFormDataContent
            {
                { new StringContent("true"), "updateRules" },
                { new StringContent("Stay on topic\nKeep posts relevant."), "rulesList[0]" }
            };
            Assert.Equal(HttpStatusCode.OK, (await client.PutAsync($"/communities/{communityId}", edit)).StatusCode);
            saved = (await client.GetFromJsonAsync<JsonElement>($"/communities/{communityId}")).GetProperty("result");
            Assert.Equal("Stay on topic\nKeep posts relevant.", saved.GetProperty("rulesList")[0].GetString());
        }
        finally
        {
            if (communityId != null) await client.DeleteAsync($"/communities/{communityId}");
            await client.DeleteAsync($"/users/{userId}");
        }
    }
}
