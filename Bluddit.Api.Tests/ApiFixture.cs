using System.Net.Http.Headers;
using System.Text.Json;
using Bluddit.Api.Models;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace Bluddit.Api.Tests;

public record TestUser(string Id, string Username, string Password, string Token, HttpClient Client);

// Every class marked [Collection("Api")] shares one ApiFixture
[CollectionDefinition("Api")]
public class ApiCollection : ICollectionFixture<ApiFixture>;

// Starts the app once, creates test data, and deletes that data at the end.
public class ApiFixture : IAsyncLifetime
{
    public const string MissingId = "000000000000000000000000"; // valid format, but nothing has it

    private readonly WebApplicationFactory<Program> _factory = new();
    private readonly List<string> _userIds = [];

    public HttpClient Anonymous { get; private set; } = null!;
    public TestUser Alice { get; private set; } = null!; // owns the community and the post
    public TestUser Bob { get; private set; } = null!; // a normal user with no special rights here
    public TestUser Admin { get; private set; } = null!;
    public string CommunityId { get; private set; } = "";
    public string PostId { get; private set; } = "";

    public async Task InitializeAsync()
    {
        Anonymous = _factory.CreateClient();
        Alice = await NewUserAsync();
        Bob = await NewUserAsync();
        Admin = await NewUserAsync(admin: true);
        CommunityId = await NewCommunityAsync(Alice);
        await JoinAsync(Alice, CommunityId);
        PostId = await NewPostAsync(Alice);
    }

    // Only deletes things made by this run's test users
    public async Task DisposeAsync()
    {
        await Collection<Vote>().DeleteManyAsync(Builders<Vote>.Filter.In(x => x.UserId, _userIds));
        await Collection<Comment>().DeleteManyAsync(Builders<Comment>.Filter.In(x => x.AuthorId, _userIds));
        await Collection<Post>().DeleteManyAsync(Builders<Post>.Filter.In(x => x.AuthorId, _userIds));
        await Collection<Community>().DeleteManyAsync(Builders<Community>.Filter.In(x => x.OwnerId, _userIds));
        await Collection<User>().DeleteManyAsync(Builders<User>.Filter.In(x => x.Id, _userIds));
        await _factory.DisposeAsync();
    }

    public static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..20];

    // Remember a user so it gets deleted at the end
    public void Track(string userId) => _userIds.Add(userId);

    public async Task<TestUser> NewUserAsync(bool admin = false)
    {
        var username = Unique("tu");
        const string password = "TestPassword123!";

        var register = await Anonymous.PostAsJsonAsync("/users", new { username, password });
        register.EnsureSuccessStatusCode();
        var id = (await register.JsonAsync()).GetProperty("id").GetString()!;
        Track(id);

        // The API can't make admins, so set it directly in the database before logging in
        if (admin)
            await Collection<User>().UpdateOneAsync(x => x.Id == id,
                Builders<User>.Update.Set(x => x.IsAdministrator, true));

        var login = await Anonymous.PostAsJsonAsync("/auth/login", new { username, password });
        login.EnsureSuccessStatusCode();
        var token = (await login.JsonAsync()).GetProperty("token").GetString()!;

        return new TestUser(id, username, password, token, ClientWithToken(token));
    }

    public HttpClient ClientWithToken(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    // The API has no "join community" endpoint yet, so do it directly in the database
    public async Task JoinAsync(TestUser user, string communityId) =>
        await Collection<User>().UpdateOneAsync(x => x.Id == user.Id,
            Builders<User>.Update.Set(x => x.CommunityMemberships,
                new List<CommunityMembership> { new() { CommunityId = communityId } }));

    public async Task<string> NewCommunityAsync(TestUser owner, string? name = null) =>
        await CreateAsync(owner, "/communities", new { name = name ?? Unique("tc"), description = "test" });

    public async Task<string> NewCommentAsync(TestUser author, string postId, string? parentId = null) =>
        await CreateAsync(author, "/comments", new { postId, parentId, content = "test comment" });

    public async Task<string> NewVoteAsync(TestUser voter, string postId, int value = 1) =>
        await CreateAsync(voter, "/votes", new { postId, value });

    // The author must have joined CommunityId first
    public async Task<string> NewPostAsync(TestUser author, string title = "Test post")
    {
        var res = await author.Client.PostAsJsonAsync("/posts",
            new { communityId = CommunityId, title, body = "Test body" });
        res.EnsureSuccessStatusCode();
        return (await res.JsonAsync()).GetProperty("post").GetProperty("id").GetString()!;
    }

    private static async Task<string> CreateAsync(TestUser user, string url, object body)
    {
        var res = await user.Client.PostAsJsonAsync(url, body);
        res.EnsureSuccessStatusCode();
        return (await res.JsonAsync()).GetProperty("id").GetString()!;
    }

    private IMongoCollection<T> Collection<T>() => _factory.Services.GetRequiredService<IMongoCollection<T>>();
}

public static class TestExtensions
{
    public static async Task<JsonElement> JsonAsync(this HttpResponseMessage res) =>
        await res.Content.ReadFromJsonAsync<JsonElement>();

    // Does this JSON list contain an item with this id?
    public static bool HasId(this JsonElement list, string id) =>
        list.EnumerateArray().Any(x => x.GetProperty("id").GetString() == id);
}
