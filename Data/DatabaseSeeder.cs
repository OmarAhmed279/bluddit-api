using Bogus;
using MongoDB.Bson;
using MongoDB.Driver;
using Bluddit.Api.Models;

namespace Bluddit.Api.Data;

public static class DatabaseSeeder
{
    public static async Task SeedAsync(string connectionString, string databaseName)
    {
        var client = new MongoClient(connectionString);
        var database = client.GetDatabase(databaseName);

        var usersCol = database.GetCollection<User>("users");
        var communitiesCol = database.GetCollection<Community>("communities");
        var postsCol = database.GetCollection<Post>("posts");
        var commentsCol = database.GetCollection<Comment>("comments");
        var votesCol = database.GetCollection<Vote>("votes");

        // Guard clause: skip if already seeded
        if (await usersCol.CountDocumentsAsync(_ => true) > 0)
        {
            Console.WriteLine("Database already contains data. Skipping seed.");
            return;
        }

        var random = new Random();
        string NewId() => ObjectId.GenerateNewId().ToString();

        // 1. Users (with Pravatar)
        var userFaker = new Faker<User>()
            .RuleFor(u => u.Id, _ => NewId())
            .RuleFor(u => u.Username, f => f.Internet.UserName())
            .RuleFor(u => u.PasswordHash, f => f.Internet.Password())
            .RuleFor(u => u.ProfileImage, (_, u) => $"https://i.pravatar.cc/300?u={u.Id}")
            .RuleFor(u => u.Biography, f => f.Random.Bool(0.7f) ? f.Lorem.Sentence(10) : null)
            .RuleFor(u => u.Karma, f => f.Random.Int(-10, 5000))
            .RuleFor(u => u.IsAdministrator, f => f.Random.Bool(0.1f))
            .RuleFor(u => u.CommunityMemberships, _ => [])
            .RuleFor(u => u.CreationDate, f => f.Date.Past(2));

        var users = userFaker.Generate(25);
        var userIds = users.Select(u => u.Id!).ToList();

        // 2. Communities
        var communityFaker = new Faker<Community>()
            .RuleFor(c => c.Id, _ => NewId())
            .RuleFor(c => c.OwnerId, f => f.PickRandom(userIds))
            .RuleFor(c => c.ModeratorIds, (f, c) =>
                f.PickRandom(userIds.Where(id => id != c.OwnerId), f.Random.Int(1, 3)).ToList())
            .RuleFor(c => c.RulesList, f => f.Random.Bool(0.8f)
                ? Enumerable.Range(1, f.Random.Int(2, 5)).Select(_ => f.Lorem.Sentence(6)).ToList()
                : null)
            .RuleFor(c => c.Name, f => f.Lorem.Word() + f.Random.Number(1, 99))
            .RuleFor(c => c.Description, f => f.Random.Bool(0.85f) ? f.Lorem.Paragraph(1) : null)
            .RuleFor(c => c.CreationDate, f => f.Date.Past(1));

        var communities = communityFaker.Generate(6);
        var communityIds = communities.Select(c => c.Id!).ToList();

        // Wire up CommunityMemberships on Users so both sides match
        foreach (var community in communities)
        {
            foreach (var user in users)
            {
                if (user.Id == community.OwnerId || community.ModeratorIds.Contains(user.Id!))
                {
                    user.CommunityMemberships!.Add(new CommunityMembership
                    {
                        CommunityId = community.Id!,
                        Role = UserRole.Moderator
                    });
                }
                else if (random.NextDouble() < 0.5)
                {
                    user.CommunityMemberships!.Add(new CommunityMembership
                    {
                        CommunityId = community.Id!,
                        Role = UserRole.Normal
                    });
                }
            }
        }

        // 3. Posts (with Picsum)
        var postFaker = new Faker<Post>()
            .RuleFor(p => p.Id, _ => NewId())
            .RuleFor(p => p.AuthorId, f => f.PickRandom(userIds))
            .RuleFor(p => p.CommunityId, f => f.PickRandom(communityIds))
            .RuleFor(p => p.Title, f => f.Lorem.Sentence(6).TrimEnd('.'))
            .RuleFor(p => p.Content, f => f.Lorem.Paragraphs(f.Random.Int(1, 3)))
            .RuleFor(p => p.ImageUrl, (f, p) =>
                f.Random.Bool(0.7f) ? $"https://picsum.photos/seed/{p.Id}/800/600" : string.Empty)
            .RuleFor(p => p.Upvotes, _ => 0)
            .RuleFor(p => p.Downvotes, _ => 0)
            .RuleFor(p => p.CreationDate, f => f.Date.Recent(60));

        var posts = postFaker.Generate(50);

        // 4. Comments (mix of top-level and replies)
        var comments = new List<Comment>();
        var commentFaker = new Faker<Comment>()
            .RuleFor(c => c.Id, _ => NewId())
            .RuleFor(c => c.AuthorId, f => f.PickRandom(userIds))
            .RuleFor(c => c.Content, f => f.Lorem.Sentence(f.Random.Int(5, 25)))
            .RuleFor(c => c.Upvotes, _ => 0)
            .RuleFor(c => c.Downvotes, _ => 0)
            .RuleFor(c => c.CreationDate, f => f.Date.Recent(30));

        foreach (var post in posts)
        {
            var topLevelCount = random.Next(1, 5);
            var topLevelComments = commentFaker.Generate(topLevelCount);

            foreach (var comment in topLevelComments)
            {
                comment.PostId = post.Id!;
                comment.ParentId = null;
                comments.Add(comment);

                // 50% chance to add 1-2 nested replies
                if (random.NextDouble() < 0.5)
                {
                    var replies = commentFaker.Generate(random.Next(1, 3));
                    foreach (var reply in replies)
                    {
                        reply.PostId = post.Id!;
                        reply.ParentId = comment.Id;
                        comments.Add(reply);
                    }
                }
            }
        }

        // 5. Votes (Post votes & Comment votes, keeping Upvotes/Downvotes in sync)
        var votes = new List<Vote>();

        foreach (var post in posts)
        {
            var voters = userIds.OrderBy(_ => random.Next()).Take(random.Next(0, 12));
            foreach (var voterId in voters)
            {
                var value = random.NextDouble() < 0.75 ? 1 : -1;
                if (value == 1) post.Upvotes++; else post.Downvotes++;

                votes.Add(new Vote
                {
                    Id = NewId(),
                    UserId = voterId,
                    PostId = post.Id,
                    CommentId = null,
                    Value = value,
                    CreationDate = DateTime.UtcNow.AddDays(-random.Next(0, 30))
                });
            }
        }

        foreach (var comment in comments)
        {
            var voters = userIds.OrderBy(_ => random.Next()).Take(random.Next(0, 6));
            foreach (var voterId in voters)
            {
                var value = random.NextDouble() < 0.8 ? 1 : -1;
                if (value == 1) comment.Upvotes++; else comment.Downvotes++;

                votes.Add(new Vote
                {
                    Id = NewId(),
                    UserId = voterId,
                    PostId = null,
                    CommentId = comment.Id,
                    Value = value,
                    CreationDate = DateTime.UtcNow.AddDays(-random.Next(0, 30))
                });
            }
        }

        // Bulk insert everything in order
        await usersCol.InsertManyAsync(users);
        await communitiesCol.InsertManyAsync(communities);
        await postsCol.InsertManyAsync(posts);
        await commentsCol.InsertManyAsync(comments);
        if (votes.Count > 0)
            await votesCol.InsertManyAsync(votes);

        Console.WriteLine($"Seeded: {users.Count} users, {communities.Count} communities, {posts.Count} posts, {comments.Count} comments, {votes.Count} votes.");
    }
}
