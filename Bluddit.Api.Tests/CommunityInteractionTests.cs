using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Bluddit.Api.Models;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace Bluddit.Api.Tests;

public class CommunityInteractionTests
{
    [Fact]
    public async Task Create_Join_EditRules_Leave()
    {
        await using var factory = new WebApplicationFactory<Program>();
        using var anonymous = factory.CreateClient();
        var users = new List<string>();
        string? communityId = null;
        try
        {
            async Task<HttpClient> NewUser()
            {
                var username = ApiFixture.Unique("tu");
                const string password = "TestPassword123!";
                var register = await anonymous.PostAsJsonAsync("/users", new { username, password });
                register.EnsureSuccessStatusCode();
                var id = (await register.JsonAsync()).GetProperty("id").GetString()!;
                users.Add(id);
                var login = await anonymous.PostAsJsonAsync("/auth/login", new { username, password });
                login.EnsureSuccessStatusCode();
                var client = factory.CreateClient();
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                    "Bearer", (await login.JsonAsync()).GetProperty("token").GetString());
                return client;
            }

            using var owner = await NewUser();
            using var member = await NewUser();
            using var form = new MultipartFormDataContent
            {
                { new StringContent(ApiFixture.Unique("tc")), "name" },
                { new StringContent("Stay on topic"), "rulesList" },
                { new StringContent("Be kind"), "rulesList" }
            };
            var create = await owner.PostAsync("/communities", form);
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            communityId = (await create.JsonAsync()).GetProperty("community").GetProperty("id").GetString()!;
            var created = await anonymous.GetFromJsonAsync<JsonElement>($"/communities/{communityId}");
            var createdRules = created.GetProperty("result").GetProperty("rulesList");
            Assert.Equal("Stay on topic", createdRules[0].GetString());
            Assert.Equal("Be kind", createdRules[1].GetString());
            Assert.Equal(HttpStatusCode.OK, (await member.PutAsync($"/communities/{communityId}/membership", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await member.PutAsync($"/communities/{communityId}/membership", null)).StatusCode);

            using var rules = new MultipartFormDataContent
            {
                { new StringContent("true"), "updateRules" },
                { new StringContent("Be respectful"), "rulesList[0]" }
            };
            Assert.Equal(HttpStatusCode.Forbidden, (await member.PutAsync($"/communities/{communityId}", rules)).StatusCode);
            using var ownerRules = new MultipartFormDataContent
            {
                { new StringContent("true"), "updateRules" },
                { new StringContent("Be respectful"), "rulesList[0]" }
            };
            Assert.Equal(HttpStatusCode.OK, (await owner.PutAsync($"/communities/{communityId}", ownerRules)).StatusCode);
            var saved = await anonymous.GetFromJsonAsync<JsonElement>($"/communities/{communityId}");
            Assert.Equal("Be respectful", saved.GetProperty("result").GetProperty("rulesList")[0].GetString());
            Assert.Equal(2, saved.GetProperty("result").GetProperty("memberCount").GetInt32());
            Assert.Equal(HttpStatusCode.OK, (await member.DeleteAsync($"/communities/{communityId}/membership")).StatusCode);
        }
        finally
        {
            var dbUsers = factory.Services.GetRequiredService<IMongoCollection<User>>();
            var dbCommunities = factory.Services.GetRequiredService<IMongoCollection<Community>>();
            if (communityId != null) await dbCommunities.DeleteOneAsync(x => x.Id == communityId);
            await dbUsers.DeleteManyAsync(Builders<User>.Filter.In(x => x.Id, users));
        }
    }
}
