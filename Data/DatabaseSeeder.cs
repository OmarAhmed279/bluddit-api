using Bogus;
using MongoDB.Bson;
using MongoDB.Driver;
using Bluddit.Api.Models;

namespace Bluddit.Api.Data;

public static class DatabaseSeeder
{
    public static async Task SeedAsync(string connectionString, string databaseName)
    {
        const int userCount = 80;
        const int communityCount = 16;
        const int postCount = 200;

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
        var faker = new Faker();
        var now = DateTime.UtcNow;

        string NewId() => ObjectId.GenerateNewId().ToString();

        DateTime RandomDateBetween(DateTime start, DateTime end)
        {
            if (start >= end) return end;
            var rangeTicks = end.Ticks - start.Ticks;
            return new DateTime(start.Ticks + (long)(random.NextDouble() * rangeTicks), DateTimeKind.Utc);
        }

        // Enforce unique usernames (case-insensitive) and 3-30 char limit matching UpdateUserRequest
        var usedUsernames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string GenerateUniqueUsername(Faker f)
        {
            for (var attempt = 0; attempt < 50; attempt++)
            {
                var raw = f.Internet.UserName().Trim();
                var candidate = raw.Length > 30 ? raw[..30] : raw;
                if (candidate.Length < 3) candidate = $"{candidate}usr";
                if (usedUsernames.Add(candidate)) return candidate;
            }

            var fallback = $"user_{random.Next(1000, 999999)}";
            while (!usedUsernames.Add(fallback))
                fallback = $"user_{random.Next(1000, 999999)}";
            return fallback;
        }

        // Enforce unique community names (1-100 chars) matching CreateCommunityRequest
        string[] topicNames =
        [
            "Technology", "Gaming", "Photography", "Cooking", "Fitness", "Movies",
            "Programming", "Music", "Travel", "Books", "Science", "Art",
            "Design", "History", "Finance", "Cars", "Space", "Nature",
            "Sports", "DIY", "Cats", "Dogs", "Coffee", "BoardGames"
        ];
        var shuffledTopics = new Queue<string>(topicNames.OrderBy(_ => random.Next()));
        var usedCommunityNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string GenerateUniqueCommunityName(Faker f)
        {
            while (shuffledTopics.Count > 0)
            {
                var topic = shuffledTopics.Dequeue();
                if (usedCommunityNames.Add(topic)) return topic;
            }

            string candidate;
            do
            {
                var name = $"{f.Lorem.Word()}{f.Random.Number(1, 999)}".Trim();
                candidate = name.Length > 100 ? name[..100] : name;
            } while (candidate.Length == 0 || !usedCommunityNames.Add(candidate));

            return candidate;
        }

        // 1. Users (with Pravatar)
        // Note: Swap f.Internet.Password() with your AuthEndpoints password hasher if you want to log in as seeded users.
        var userFaker = new Faker<User>()
            .RuleFor(u => u.Id, _ => NewId())
            .RuleFor(u => u.Username, GenerateUniqueUsername)
            .RuleFor(u => u.PasswordHash, f => f.Internet.Password())
            .RuleFor(u => u.ProfileImage, (_, u) => $"https://i.pravatar.cc/300?u={u.Id}")
            .RuleFor(u => u.Biography, f =>
            {
                if (!f.Random.Bool(0.75f)) return null;
                var bio = f.Lorem.Sentence(10);
                return bio.Length > 500 ? bio[..500] : bio;
            })
            .RuleFor(u => u.Karma, f => f.Random.Int(min: 5, max:20)) // Computed from actual votes below
            .RuleFor(u => u.IsAdministrator, f => f.Random.Bool(0.005f))
            .RuleFor(u => u.CommunityMemberships, _ => [])
            .RuleFor(u => u.CreationDate, f => f.Date.Between(now.AddYears(-2), now.AddDays(-90)).ToUniversalTime());

        var users = userFaker.Generate(userCount);
        if (!users.Any(u => u.IsAdministrator))
            users[0].IsAdministrator = true;

        var userIds = users.Select(u => u.Id!).ToList();
        var userById = users.ToDictionary(u => u.Id!);
        var karmaByUser = users.ToDictionary(u => u.Id!, _ => 0);

        // 2. Communities (with BannerImageUrl & ProfileImageUrl)
        var communityFaker = new Faker<Community>()
            .RuleFor(c => c.Id, _ => NewId())
            .RuleFor(c => c.OwnerId, f => f.PickRandom(userIds))
            .RuleFor(c => c.ModeratorIds, (f, c) =>
                f.PickRandom(
                    userIds.Where(id => id != c.OwnerId),
                    Math.Min(f.Random.Int(2, 5), userIds.Count - 1)
                ).ToList())
            .RuleFor(c => c.RulesList, f => f.Random.Bool(0.85f)
                ? Enumerable.Range(1, f.Random.Int(2, 6)).Select(_ => f.Lorem.Sentence(6)).ToList()
                : null)
            .RuleFor(c => c.Name, GenerateUniqueCommunityName)
            .RuleFor(c => c.Description, f => f.Random.Bool(0.9f) ? f.Lorem.Paragraph(1) : null)
            .RuleFor(c => c.BannerImageUrl, (f, c) =>
                f.Random.Bool(0.8f) ? $"https://picsum.photos/seed/{c.Id}-banner/1200/300" : string.Empty)
            .RuleFor(c => c.ProfileImageUrl, (f, c) =>
                f.Random.Bool(0.85f) ? $"https://picsum.photos/seed/{c.Id}-icon/256/256" : string.Empty)
            .RuleFor(c => c.MemberCount, _ => 0) // Computed from wired memberships below
            .RuleFor(c => c.CreationDate, (_, c) =>
                RandomDateBetween(userById[c.OwnerId].CreationDate, now.AddDays(-60)));

        var communities = communityFaker.Generate(communityCount);

        // Wire up CommunityMemberships on Users so both sides match with no duplicates
        var membersByCommunity = communities.ToDictionary(c => c.Id!, _ => new List<string>());

        foreach (var community in communities)
        {
            var modSet = new HashSet<string>(community.ModeratorIds) { community.OwnerId };
            var joinChance = 0.25 + random.NextDouble() * 0.45; // Natural variance (25%–70% join rate)

            foreach (var user in users)
            {
                if (modSet.Contains(user.Id!))
                {
                    user.CommunityMemberships!.Add(new CommunityMembership
                    {
                        CommunityId = community.Id!,
                        Role = UserRole.Moderator
                    });
                    membersByCommunity[community.Id!].Add(user.Id!);
                }
                else if (random.NextDouble() < joinChance)
                {
                    user.CommunityMemberships!.Add(new CommunityMembership
                    {
                        CommunityId = community.Id!,
                        Role = UserRole.Normal
                    });
                    membersByCommunity[community.Id!].Add(user.Id!);
                }
            }
        }

        // Compute MemberCount strictly from wired User.CommunityMemberships
        var memberCounts = users
            .SelectMany(u => u.CommunityMemberships!)
            .GroupBy(m => m.CommunityId)
            .ToDictionary(g => g.Key, g => g.Count());

        foreach (var community in communities)
        {
            community.MemberCount = memberCounts.GetValueOrDefault(community.Id!, 0);
        }

        // 3. Posts (authored only by members of the target community, with Picsum images)
        var posts = new List<Post>(postCount);
        for (var i = 0; i < postCount; i++)
        {
            var community = communities[random.Next(communities.Count)];
            var memberIds = membersByCommunity[community.Id!];
            var postId = NewId();

            var title = faker.Lorem.Sentence(random.Next(4, 10)).TrimEnd('.');
            if (title.Length > 300) title = title[..300];

            var content = faker.Lorem.Paragraphs(random.Next(1, 5));
            if (content.Length > 40000) content = content[..40000];

            posts.Add(new Post
            {
                Id = postId,
                AuthorId = memberIds[random.Next(memberIds.Count)],
                CommunityId = community.Id!,
                Title = title,
                Content = content,
                ImageUrl = random.NextDouble() < 0.65
                    ? $"https://picsum.photos/seed/{postId}/800/600"
                    : string.Empty,
                Upvotes = 0,
                Downvotes = 0,
                CreationDate = RandomDateBetween(community.CreationDate, now.AddMinutes(-10))
            });
        }

        // 4. Comments (authored only by members of the post's community, up to 3 levels deep)
        var comments = new List<Comment>();

        Comment CreateComment(Post post, List<string> memberIds, string? parentId, DateTime earliestDate) => new()
        {
            Id = NewId(),
            AuthorId = memberIds[random.Next(memberIds.Count)],
            PostId = post.Id!,
            ParentId = parentId,
            Content = faker.Lorem.Sentence(random.Next(5, 25)).Trim(),
            Upvotes = 0,
            Downvotes = 0,
            CreationDate = RandomDateBetween(earliestDate, now.AddMinutes(-1))
        };

        foreach (var post in posts)
        {
            var memberIds = membersByCommunity[post.CommunityId!];
            var topLevelCount = random.Next(2, 7);

            for (var t = 0; t < topLevelCount; t++)
            {
                var topLevel = CreateComment(post, memberIds, null, post.CreationDate);
                comments.Add(topLevel);

                // 60% chance of 1-3 level-2 replies
                if (random.NextDouble() < 0.6)
                {
                    var replyCount = random.Next(1, 4);
                    for (var r = 0; r < replyCount; r++)
                    {
                        var reply = CreateComment(post, memberIds, topLevel.Id, topLevel.CreationDate);
                        comments.Add(reply);

                        // 30% chance of 1-2 level-3 nested replies (useful for cascade delete testing)
                        if (random.NextDouble() < 0.3)
                        {
                            var nestedCount = random.Next(1, 3);
                            for (var n = 0; n < nestedCount; n++)
                            {
                                var nested = CreateComment(post, memberIds, reply.Id, reply.CreationDate);
                                comments.Add(nested);
                            }
                        }
                    }
                }
            }
        }

        // 5. Votes (Post & Comment votes, keeping Upvotes/Downvotes and User.Karma in sync)
        var votes = new List<Vote>();

        foreach (var post in posts)
        {
            var voterCount = random.Next(0, Math.Min(36, userIds.Count + 1));
            var voters = userIds.OrderBy(_ => random.Next()).Take(voterCount);

            foreach (var voterId in voters)
            {
                var value = random.NextDouble() < 0.78 ? 1 : -1;
                if (value == 1) post.Upvotes++; else post.Downvotes++;
                karmaByUser[post.AuthorId!] += value;

                votes.Add(new Vote
                {
                    Id = NewId(),
                    UserId = voterId,
                    PostId = post.Id,
                    CommentId = null,
                    Value = value,
                    CreationDate = RandomDateBetween(post.CreationDate, now)
                });
            }
        }

        foreach (var comment in comments)
        {
            var voterCount = random.NextDouble() < 0.7
                ? random.Next(1, Math.Min(9, userIds.Count + 1))
                : 0;
            var voters = userIds.OrderBy(_ => random.Next()).Take(voterCount);

            foreach (var voterId in voters)
            {
                var value = random.NextDouble() < 0.8 ? 1 : -1;
                if (value == 1) comment.Upvotes++; else comment.Downvotes++;
                karmaByUser[comment.AuthorId!] += value;

                votes.Add(new Vote
                {
                    Id = NewId(),
                    UserId = voterId,
                    PostId = null,
                    CommentId = comment.Id,
                    Value = value,
                    CreationDate = RandomDateBetween(comment.CreationDate, now)
                });
            }
        }

        foreach (var user in users)
        {
            user.Karma = karmaByUser[user.Id!];
        }

        // Bulk insert everything in order
        await usersCol.InsertManyAsync(users);
        await communitiesCol.InsertManyAsync(communities);
        await postsCol.InsertManyAsync(posts);
        if (comments.Count > 0)
            await commentsCol.InsertManyAsync(comments);
        if (votes.Count > 0)
            await votesCol.InsertManyAsync(votes);

        var totalMemberships = communities.Sum(c => c.MemberCount);
        var minMembers = communities.Count > 0 ? communities.Min(c => c.MemberCount) : 0;
        var maxMembers = communities.Count > 0 ? communities.Max(c => c.MemberCount) : 0;

        Console.WriteLine(
            $"Seeded: {users.Count} users, {communities.Count} communities " +
            $"({totalMemberships} total memberships; {minMembers}-{maxMembers} per community), " +
            $"{posts.Count} posts, {comments.Count} comments, {votes.Count} votes.");
    }
}
