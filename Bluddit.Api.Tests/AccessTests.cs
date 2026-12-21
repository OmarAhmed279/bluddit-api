using System.Net;
using System.Text.Json;

namespace Bluddit.Api.Tests;

// Rules shared by many endpoints: login needed, bad IDs, missing items, sorting and limits
[Collection("Api")]
public class AccessTests(ApiFixture api)
{
    private const string Id = ApiFixture.MissingId;

    [Theory]
    [InlineData("POST", "/auth")]
    [InlineData("PUT", $"/users/{Id}")]
    [InlineData("PUT", $"/users/{Id}/password")]
    [InlineData("DELETE", $"/users/{Id}")]
    [InlineData("POST", "/posts")]
    [InlineData("PUT", $"/posts/{Id}")]
    [InlineData("DELETE", $"/posts/{Id}")]
    [InlineData("POST", "/comments")]
    [InlineData("PUT", $"/comments/{Id}")]
    [InlineData("DELETE", $"/comments/{Id}")]
    [InlineData("POST", "/communities")]
    [InlineData("PUT", $"/communities/{Id}")]
    [InlineData("DELETE", $"/communities/{Id}")]
    [InlineData("POST", "/votes")]
    [InlineData("PUT", $"/votes/{Id}")]
    [InlineData("DELETE", $"/votes/{Id}")]
    public async Task PrivateRoute_WithoutToken_Returns401(string method, string url)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), url);
        request.Content = JsonContent.Create(new { });
        var res = await api.Anonymous.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Theory]
    [InlineData("/users/abc")]
    [InlineData("/users/abc/posts")]
    [InlineData("/users/abc/comments")]
    [InlineData("/users/abc/votes")]
    [InlineData("/posts/abc")]
    [InlineData("/posts/abc/comments")]
    [InlineData("/posts/abc/votes")]
    [InlineData("/comments/abc")]
    [InlineData("/communities/abc")]
    [InlineData("/communities/abc/posts")]
    public async Task Get_InvalidId_Returns400(string url) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await api.Anonymous.GetAsync(url)).StatusCode);

    [Theory]
    [InlineData("/users/abc")]
    [InlineData("/posts/abc")]
    [InlineData("/comments/abc")]
    [InlineData("/communities/abc")]
    [InlineData("/votes/abc")]
    public async Task Delete_InvalidId_Returns400(string url) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await api.Admin.Client.DeleteAsync(url)).StatusCode);

    [Theory]
    [InlineData("/users")]
    [InlineData("/posts")]
    [InlineData("/comments")]
    [InlineData("/communities")]
    public async Task Get_UnknownId_Returns404(string url) =>
        Assert.Equal(HttpStatusCode.NotFound, (await api.Anonymous.GetAsync($"{url}/{Id}")).StatusCode);

    [Theory]
    [InlineData("/users")]
    [InlineData("/posts")]
    [InlineData("/comments")]
    [InlineData("/communities")]
    [InlineData("/votes")]
    public async Task Delete_UnknownId_Returns404(string url) =>
        Assert.Equal(HttpStatusCode.NotFound, (await api.Admin.Client.DeleteAsync($"{url}/{Id}")).StatusCode);

    [Theory]
    [InlineData("/users?sortBy=banana")]
    [InlineData("/users?sortBy=karma&order=5")]
    [InlineData("/posts?sortBy=banana")]
    [InlineData("/posts?sortBy=date&order=5")]
    [InlineData("/comments?sortBy=banana")]
    [InlineData("/comments?sortBy=date&order=5")]
    [InlineData("/communities?sortBy=banana")]
    [InlineData("/communities?sortBy=name&order=5")]
    [InlineData($"/posts/{Id}/comments?sortBy=banana")]
    [InlineData($"/posts/{Id}/comments?order=5")]
    [InlineData($"/communities/{Id}/posts?sortBy=banana")]
    [InlineData($"/communities/{Id}/posts?order=5")]
    public async Task Get_InvalidSort_Returns400(string url) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await api.Anonymous.GetAsync(url)).StatusCode);

    [Theory]
    [InlineData($"/users/{Id}/posts?num=0")]
    [InlineData($"/users/{Id}/comments?num=0")]
    [InlineData($"/users/{Id}/votes?num=-1")]
    [InlineData("/posts/search?name=a&num=0")]
    public async Task Get_InvalidNum_Returns400(string url) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await api.Anonymous.GetAsync(url)).StatusCode);

    [Theory]
    [InlineData("/users")]
    [InlineData("/posts")]
    [InlineData("/communities")]
    public async Task Get_WithNum_LimitsResults(string url)
    {
        var list = await api.Anonymous.GetFromJsonAsync<JsonElement>($"{url}?num=1");
        Assert.Equal(1, list.GetArrayLength());
    }

    [Theory]
    [InlineData("/posts")]
    [InlineData("/users")]
    public async Task Get_SortedByDate_IsInOrder(string url)
    {
        var newestFirst = await DatesAsync($"{url}?sortBy=date&order=-1&num=20");
        Assert.Equal(newestFirst.OrderByDescending(x => x), newestFirst);

        var oldestFirst = await DatesAsync($"{url}?sortBy=date&order=1&num=20");
        Assert.Equal(oldestFirst.OrderBy(x => x), oldestFirst);
    }

    private async Task<List<DateTime>> DatesAsync(string url)
    {
        var list = await api.Anonymous.GetFromJsonAsync<JsonElement>(url);
        return list.EnumerateArray().Select(x => x.GetProperty("creationDate").GetDateTime()).ToList();
    }
}
