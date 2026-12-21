using System.Net;
using System.Text.Json;

namespace Bluddit.Api.Tests;

[Collection("Api")]
public class VoteTests(ApiFixture api)
{
    [Theory]
    [InlineData(1, HttpStatusCode.Created)]
    [InlineData(-1, HttpStatusCode.Created)]
    [InlineData(0, HttpStatusCode.BadRequest)]
    [InlineData(2, HttpStatusCode.BadRequest)]
    public async Task Create_OnlyAllowsUpOrDown(int value, HttpStatusCode expected)
    {
        var voter = await api.NewUserAsync();
        var res = await voter.Client.PostAsJsonAsync("/votes", new { postId = api.PostId, value });
        Assert.Equal(expected, res.StatusCode);
    }

    [Theory]
    [InlineData("abc", HttpStatusCode.BadRequest)]
    [InlineData(ApiFixture.MissingId, HttpStatusCode.NotFound)]
    public async Task Create_BadPost_Fails(string postId, HttpStatusCode expected)
    {
        var res = await api.Bob.Client.PostAsJsonAsync("/votes", new { postId, value = 1 });
        Assert.Equal(expected, res.StatusCode);
    }

    [Fact]
    public async Task Update_ByVoter_IsSaved()
    {
        var voter = await api.NewUserAsync();
        var voteId = await api.NewVoteAsync(voter, api.PostId, 1);

        var res = await voter.Client.PutAsJsonAsync($"/votes/{voteId}", new { voteId, value = -1 });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var votes = await api.Anonymous.GetFromJsonAsync<JsonElement>($"/users/{voter.Id}/votes");
        Assert.Equal(-1, votes[0].GetProperty("value").GetInt32());
    }

    [Fact]
    public async Task UpdateAndDelete_SomeoneElsesVote_Return403()
    {
        var voter = await api.NewUserAsync();
        var voteId = await api.NewVoteAsync(voter, api.PostId);

        var update = await api.Bob.Client.PutAsJsonAsync($"/votes/{voteId}", new { voteId, value = -1 });
        Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Bob.Client.DeleteAsync($"/votes/{voteId}")).StatusCode);
    }

    [Fact]
    public async Task Delete_ByVoter_RemovesIt()
    {
        var voter = await api.NewUserAsync();
        var voteId = await api.NewVoteAsync(voter, api.PostId);
        Assert.Equal(HttpStatusCode.OK, (await voter.Client.DeleteAsync($"/votes/{voteId}")).StatusCode);

        var votes = await api.Anonymous.GetFromJsonAsync<JsonElement>($"/users/{voter.Id}/votes");
        Assert.Equal(0, votes.GetArrayLength());
    }
}
