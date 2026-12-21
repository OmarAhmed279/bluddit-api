using System.Net;
using System.Text.Json;

namespace Bluddit.Api.Tests;

// These describe how the API SHOULD behave. They fail until the bug is fixed.
// After fixing one, move its test into the matching file (VoteTests, UserTests, ...).
//   Run only these:     dotnet test Bluddit.Api.Tests --filter "Category=KnownBug"
//   Run all the others: dotnet test Bluddit.Api.Tests --filter "Category!=KnownBug"
[Collection("Api")]
[Trait("Category", "KnownBug")]
public class KnownBugTests(ApiFixture api)
{
    // UserEndpoints GetAll and GetById return the whole User object
    [Fact]
    public async Task Users_DoNotExposePasswordHash()
    {
        var one = await api.Anonymous.GetStringAsync($"/users/{api.Alice.Id}");
        var list = await api.Anonymous.GetStringAsync("/users?num=1");
        Assert.False(one.Contains("passwordHash"), "GET /users/{id} returns passwordHash");
        Assert.False(list.Contains("passwordHash"), "GET /users returns passwordHash");
    }

    // PostEndpoints GetVotesByPostId is missing an await
    [Fact]
    public async Task PostVotes_ReturnsAList()
    {
        var voter = await api.NewUserAsync();
        var voteId = await api.NewVoteAsync(voter, api.PostId);
        var votes = await api.Anonymous.GetFromJsonAsync<JsonElement>($"/posts/{api.PostId}/votes");
        Assert.Equal(JsonValueKind.Array, votes.ValueKind);
        Assert.True(votes.HasId(voteId));
    }

    // VoteEndpoints CreateVote never updates the post
    [Fact]
    public async Task Upvote_IncreasesPostUpvotes()
    {
        var postId = await api.NewPostAsync(api.Alice);
        await api.NewVoteAsync(api.Bob, postId, 1);
        var post = (await api.Anonymous.GetFromJsonAsync<JsonElement>($"/posts/{postId}")).GetProperty("result");
        Assert.Equal(1, post.GetProperty("upvotes").GetInt32());
    }

    // VoteEndpoints CreateVote doesn't check for an existing vote
    [Fact]
    public async Task VotingTwice_KeepsOneVote()
    {
        var voter = await api.NewUserAsync();
        var body = new { postId = api.PostId, value = 1 };
        await voter.Client.PostAsJsonAsync("/votes", body);
        await voter.Client.PostAsJsonAsync("/votes", body);
        var votes = await api.Anonymous.GetFromJsonAsync<JsonElement>($"/users/{voter.Id}/votes");
        Assert.Equal(1, votes.GetArrayLength());
    }

    // VoteEndpoints UpdateVote doesn't check the value
    [Fact]
    public async Task UpdateVote_InvalidValue_Returns400()
    {
        var voter = await api.NewUserAsync();
        var voteId = await api.NewVoteAsync(voter, api.PostId);
        var res = await voter.Client.PutAsJsonAsync($"/votes/{voteId}", new { voteId, value = 99 });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    // Nothing adds the owner (or anyone else) to CommunityMemberships
    [Fact]
    public async Task CommunityOwner_CanPostInOwnCommunity()
    {
        var owner = await api.NewUserAsync();
        var communityId = await api.NewCommunityAsync(owner);
        var res = await owner.Client.PostAsJsonAsync("/posts", new { communityId, title = "Hi", body = "First post" });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
    }

    // RegisterRequest has no validation rules
    [Fact]
    public async Task Register_EmptyPassword_Returns400()
    {
        var res = await api.Anonymous.PostAsJsonAsync("/users",
            new { username = ApiFixture.Unique("tu"), password = "" });
        if (res.IsSuccessStatusCode)
            api.Track((await res.JsonAsync()).GetProperty("id").GetString()!);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    // CommunityEndpoints UpdateCommunity doesn't check if the new name is taken
    [Fact]
    public async Task RenameCommunity_ToTakenName_Returns409()
    {
        var name = ApiFixture.Unique("tc");
        await api.NewCommunityAsync(api.Alice, name);
        var otherId = await api.NewCommunityAsync(api.Alice);
        var res = await api.Alice.Client.PutAsJsonAsync($"/communities/{otherId}", new { name });
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
    }
}
