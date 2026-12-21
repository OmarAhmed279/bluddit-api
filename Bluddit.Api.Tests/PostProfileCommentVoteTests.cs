using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Bluddit.Api.Models;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace Bluddit.Api.Tests;

public class PostProfileCommentVoteTests
{
    [Fact]
    public async Task CreatedPost_AppearsOnProfile_AndCommentVotesChangeOnlyComment()
    {
        await using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var username = ApiFixture.Unique("pv");
        const string password = "TestPassword123!";
        var register = await client.PostAsJsonAsync("/users", new { username, password });
        register.EnsureSuccessStatusCode();
        var userId = (await register.JsonAsync()).GetProperty("id").GetString()!;
        try
        {
            var login = await client.PostAsJsonAsync("/auth/login", new { username, password });
            login.EnsureSuccessStatusCode();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer", (await login.JsonAsync()).GetProperty("token").GetString());
            using var communityForm = new MultipartFormDataContent
            {
                { new StringContent(ApiFixture.Unique("pc")), "name" }
            };
            var community = await client.PostAsync("/communities", communityForm);
            community.EnsureSuccessStatusCode();
            var communityId = (await community.JsonAsync()).GetProperty("community").GetProperty("id").GetString()!;
            using var postForm = new MultipartFormDataContent
            {
                { new StringContent(communityId), "communityId" },
                { new StringContent("Profile test"), "title" },
                { new StringContent("Test body"), "body" }
            };
            var post = await client.PostAsync("/posts", postForm);
            Assert.Equal(HttpStatusCode.Created, post.StatusCode);
            var postId = (await post.JsonAsync()).GetProperty("post").GetProperty("id").GetString()!;
            var profilePosts = await client.GetFromJsonAsync<JsonElement>($"/users/{userId}/posts");
            Assert.True(profilePosts.HasId(postId));

            var comment = await client.PostAsJsonAsync("/comments", new { postId, content = "A comment" });
            comment.EnsureSuccessStatusCode();
            var commentId = (await comment.JsonAsync()).GetProperty("id").GetString()!;
            var vote = await client.PostAsJsonAsync("/votes", new { commentId, value = 1 });
            Assert.Equal(HttpStatusCode.Created, vote.StatusCode);
            var voteId = (await vote.JsonAsync()).GetProperty("id").GetString()!;
            var savedComment = (await client.GetFromJsonAsync<JsonElement>($"/comments/{commentId}")).GetProperty("result");
            Assert.Equal(1, savedComment.GetProperty("upvotes").GetInt32());
            Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/votes/{voteId}", new { value = -1 })).StatusCode);
            savedComment = (await client.GetFromJsonAsync<JsonElement>($"/comments/{commentId}")).GetProperty("result");
            Assert.Equal(0, savedComment.GetProperty("upvotes").GetInt32());
            Assert.Equal(1, savedComment.GetProperty("downvotes").GetInt32());
            Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/votes/{voteId}")).StatusCode);
            savedComment = (await client.GetFromJsonAsync<JsonElement>($"/comments/{commentId}")).GetProperty("result");
            Assert.Equal(0, savedComment.GetProperty("downvotes").GetInt32());
            var savedPost = (await client.GetFromJsonAsync<JsonElement>($"/posts/{postId}")).GetProperty("result");
            Assert.Equal(0, savedPost.GetProperty("upvotes").GetInt32());
            Assert.Equal(0, savedPost.GetProperty("downvotes").GetInt32());
            var postVote = await client.PostAsJsonAsync("/votes", new { postId, value = 1 });
            Assert.Equal(HttpStatusCode.Created, postVote.StatusCode);
            var secondCommentVote = await client.PostAsJsonAsync("/votes", new { commentId, value = -1 });
            Assert.Equal(HttpStatusCode.Created, secondCommentVote.StatusCode);
            savedPost = (await client.GetFromJsonAsync<JsonElement>($"/posts/{postId}")).GetProperty("result");
            Assert.Equal(1, savedPost.GetProperty("upvotes").GetInt32());
            Assert.Equal(0, savedPost.GetProperty("downvotes").GetInt32());
        }
        finally
        {
            var services = factory.Services;
            await services.GetRequiredService<IMongoCollection<Vote>>().DeleteManyAsync(x => x.UserId == userId);
            await services.GetRequiredService<IMongoCollection<Comment>>().DeleteManyAsync(x => x.AuthorId == userId);
            await services.GetRequiredService<IMongoCollection<Post>>().DeleteManyAsync(x => x.AuthorId == userId);
            await services.GetRequiredService<IMongoCollection<Community>>().DeleteManyAsync(x => x.OwnerId == userId);
            await services.GetRequiredService<IMongoCollection<User>>().DeleteManyAsync(x => x.Id == userId);
        }
    }
}
