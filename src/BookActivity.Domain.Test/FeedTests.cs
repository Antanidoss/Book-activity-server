using BookActivity.Common.Test;
using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BookActivity.Initialization;
using BookActivity.Infrastructure.Data.EF;

namespace BookActivity.Domain.Test;

public class FeedTests : BaseTest
{
    [Test]
    public async Task GuestAndPersonalFeedsOnlyShowReviewsWithText()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            foreach (var text in new[] { "", " \t\n", "Review" })
            {
                var author = new AppUser($"Writer{text.Length}", $"writer{text.Length}@example.org");
                db.Users.Add(author);
                db.BookOpinions.Add(new BookOpinion(5, text, author.Id, book.Id));
            }

            await db.SaveChangesAsync();
            var sender = services.GetRequiredService<ISender>();
            var guest = await sender.Send(new GetGuestFeed(null, null, null));
            var personal = await sender.Send(new GetFeed(_currentUser.Id, false, []));
            Assert.That(guest.Select(i => i.Content), Is.EqualTo(new[] { "Review" }));
            Assert.That(personal.Select(i => i.Content), Is.EqualTo(new[] { "Review" }));
        });
    }

    [Test, Category("FeedTranslationAudit")]
    public async Task ReviewKeepsItsOwnBookWhenAPostHasTheSameId()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var reviewed = await DbDataCreator.CreateBookAsync(db, title: "Reviewed", authorIds: [], categoryIds: []);
            var mentioned = await DbDataCreator.CreateBookAsync(db, title: "Mentioned", authorIds: [], categoryIds: []);
            var review = new BookOpinion(4, "Review", _currentUser.Id, reviewed.Id);
            var post = new Post
            {
                Id = review.Id,
                UserId = _currentUser.Id,
                Content = "[{\"text\":\"Another book\"}]",
                Books = [new PostBook { BookId = mentioned.Id }]
            };
            db.BookOpinions.Add(review);
            db.Posts.Add(post);
            await db.SaveChangesAsync();

            var feed = await services.GetRequiredService<ISender>().Send(new GetGuestFeed(null, null, null));
            Assert.That(feed.Single(i => i.Type == "post").Books.Select(b => b.Id), Is.EqualTo(new[] { mentioned.Id }));
            Assert.That(feed.Single(i => i.Type == "review").Books.Select(b => b.Id), Is.EqualTo(new[] { reviewed.Id }));
        });
    }

    [Test]
    public async Task OnlyAuthorCanEditAndReplaceBookMentionsWithoutReplacingPost()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var mediator = services.GetRequiredService<ISender>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var post = new Post { UserId = _currentUser.Id, Title = "Original", Content = "Old text" };
            post.Images.Add(new PostImage { Position = 0, ContentType = "image/png", Data = [10, 20] });
            db.Posts.Add(post);
            await db.SaveChangesAsync();
            var content = """[{"text":"Revised"},{"imageIndex":0}]""";
            var draft = new CreatePost(_currentUser.Id, "Edited", "Excerpt", content, [book.Id]);
            var edit = new EditPost(post.Id, draft, [0], false, (await mediator.Send(new GetPost(post.Id))).Version);
            Assert.That(await mediator.Send(edit with
            {
                Draft = draft with
                {
                    UserId = Guid.NewGuid()
                }
            }), Is.Null);
            Assert.That(await mediator.Send(edit with
            {
                ImageOrder = [1]
            }), Is.EqualTo(PostError.InvalidContent));
            Assert.That((await mediator.Send(new GetPost(post.Id))).Title, Is.EqualTo("Original"));
            Assert.That(await mediator.Send(edit), Is.EqualTo(PostError.None));
            var saved = await mediator.Send(new GetPost(post.Id));
            Assert.That(saved.Title, Is.EqualTo("Edited"));
            Assert.That(saved.Content, Is.EqualTo(content));
            Assert.That(saved.Books.Select(b => b.Id), Is.EqualTo(new[] { book.Id }));
            Assert.That((await db.PostImages.SingleAsync()).Data, Is.EqualTo(new byte[] { 10, 20 }));
            Assert.That(await mediator.Send(edit), Is.EqualTo(PostError.StaleVersion));
            Assert.That(await mediator.Send(edit with
            {
                Version = saved.Version,
                Draft = draft with
                {
                    BookIds = []
                }
            }), Is.EqualTo(PostError.None));
            Assert.That((await mediator.Send(new GetPost(post.Id))).Books, Is.Empty);
        });
    }

    [Test]
    public async Task PostsPreserveMultipleBooksAndShowCoversAndAuthorAvatar()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var author = new AppUser("Writer", new byte[] { 1, 2 }, "writer@example.com");
            Assert.That((await services.GetRequiredService<UserManager<AppUser>>().CreateAsync(author)).Succeeded, Is.True);
            var first = await DbDataCreator.CreateBookAsync(db, title: "First", imageData: new byte[] { 3 }, categoryIds: Array.Empty<Guid>(), authorIds: Array.Empty<Guid>());
            var second = await DbDataCreator.CreateBookAsync(db, title: "Second", imageData: new byte[] { 4 }, categoryIds: Array.Empty<Guid>(), authorIds: Array.Empty<Guid>());
            var mediator = services.GetRequiredService<ISender>();
            Assert.That(await mediator.Send(new CreatePost(author.Id, "Title", "Preview", "[{\"text\":\"Books\"}]", new[] { first.Id, second.Id })), Is.EqualTo(PostError.None));
            Assert.That(await mediator.Send(new CreatePost(author.Id, "Title", "Preview", "[{\"text\":\"Invalid\"}]", new[] { Guid.NewGuid() })), Is.EqualTo(PostError.Books));
            var id = await db.Posts.Select(p => p.Id).SingleAsync();
            Assert.That(await db.PostBooks.Where(p => p.PostId == id).Select(p => p.BookId).ToListAsync(), Is.EquivalentTo(new[] { first.Id, second.Id }));
            var post = await mediator.Send(new GetPost(id));
            Assert.That(post.AvatarDataBase64, Is.EqualTo(Convert.ToBase64String(new byte[] { 1, 2 })));
            Assert.That(post.Books.Select(b => b.Id), Is.EquivalentTo(new[] { first.Id, second.Id }));
            Assert.That(post.Books.Single(b => b.Id == first.Id).CoverUrl,
                Does.StartWith($"/api/books/{first.Id}/cover?v="));
            Assert.That((await mediator.Send(new GetGuestFeed(null, null, null))).Single(p => p.Id == id).Books, Has.Count.EqualTo(2));
            Assert.That((await mediator.Send(new GetPosts(author.Id))).Single().Books, Has.Count.EqualTo(2));
        });
    }
    [Test]
    public async Task GuestFeedPagesPublicActivityWithoutSavingViews()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            db.ActiveBooks.Add(active);
            db.BookNotes.Add(new BookNote("public quote", active.Id) { IsQuote = true });
            db.BookNotes.Add(new BookNote("private note", active.Id));
            db.BookOpinions.Add(new BookOpinion(4, "review", _currentUser.Id, book.Id));
            for (var i = 0; i < 25; i++)
                db.Posts.Add(new Post { UserId = _currentUser.Id, Content = "[{\"text\":\"post\"}]" });
            await db.SaveChangesAsync();
            var mediator = services.GetRequiredService<ISender>();
            var first = await mediator.Send(new GetGuestFeed(null, null, null));
            var last = first[^1];
            var second = await mediator.Send(new GetGuestFeed(last.CreatedAt, last.Id, last.Type));
            var all = first.Concat(second).ToList();
            Assert.That(first, Has.Count.EqualTo(20));
            Assert.That(all, Has.Count.EqualTo(27));
            Assert.That(all.Select(x => (x.Type, x.Id)).Distinct().Count(), Is.EqualTo(27));
            Assert.That(all.Select(x => x.Content), Does.Contain("public quote").And.Contain("review").And.Not.Contain("private note"));
            Assert.That(all.Single(x => x.Type == "review").Grade, Is.EqualTo(4));
            Assert.That(await db.FeedViews.CountAsync(), Is.Zero);
            Assert.That(await db.FeedSessions.CountAsync(), Is.Zero);
        });
    }
    [Test]
    public async Task FeedMixesSubscriptionsAndRecommendationsAndPersistsViews()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var manager = services.GetRequiredService<UserManager<AppUser>>();
            var followed = new AppUser("Followed", "followed@example.com");
            var other = new AppUser("Other", "other@example.com");
            Assert.That((await manager.CreateAsync(followed)).Succeeded, Is.True);
            Assert.That((await manager.CreateAsync(other)).Succeeded, Is.True);
            db.Subscriptions.Add(new Subscription(_currentUser.Id, followed.Id));
            for (var i = 0; i < 4; i++)
                db.Posts.Add(new Post { UserId = followed.Id, Content = "[{\"text\":\"followed\"}]" });
            db.Posts.Add(new Post { UserId = other.Id, Content = "[{\"text\":\"suggested\"}]" });
            await db.SaveChangesAsync();
            var mediator = services.GetRequiredService<ISender>();
            var feed = await mediator.Send(new GetFeed(_currentUser.Id, false, Array.Empty<ViewInput>()));
            Assert.That(feed, Has.Count.EqualTo(5));
            Assert.That(feed.Take(3).All(x => x.Following), Is.True);
            Assert.That(feed[3].Following, Is.False);
            var viewed = new ViewInput(feed[0].Type, feed[0].Id);
            Assert.That(await mediator.Send(new MarkFeedViews(_currentUser.Id, new[] { viewed, viewed })), Is.True);
            Assert.That(await mediator.Send(new MarkFeedViews(_currentUser.Id, new[] { viewed })), Is.True);
            Assert.That(await db.FeedViews.CountAsync(), Is.EqualTo(1));
            Assert.That(await mediator.Send(new MarkFeedViews(other.Id, new[] { viewed })), Is.True);
            var guestPage = await mediator.Send(new GetGuestFeed(null, null, null));
            Assert.That(guestPage.Single(x => x.Id == viewed.Id).ViewCount, Is.EqualTo(2));
            Assert.That(guestPage.Where(x => x.Id != viewed.Id).Select(x => x.ViewCount), Is.All.Zero);
            var next = await mediator.Send(new GetFeed(_currentUser.Id, false, Array.Empty<ViewInput>()));
            Assert.That(next.Any(x => x.Id == viewed.Id), Is.False);
            var seen = await mediator.Send(new GetFeed(_currentUser.Id, true, Array.Empty<ViewInput>()));
            Assert.That(seen.Single(x => x.Id == viewed.Id).ViewCount, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task PostsValidateContentAndOnlyOwnerMayDelete()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var mediator = services.GetRequiredService<ISender>();
            Assert.That(await mediator.Send(new CreatePost(_currentUser.Id, "Title", "Preview", "<script>bad</script>", null)), Is.EqualTo(PostError.InvalidContent));
            Assert.That(await mediator.Send(new CreatePost(_currentUser.Id, "Title", "Preview", "[{\"text\":\"Hello\",\"bold\":true}]", null)), Is.EqualTo(PostError.None));
            var post = await db.Posts.SingleAsync();
            Assert.That((await mediator.Send(new GetPost(post.Id))).Content, Does.Contain("Hello"));
            Assert.That(await mediator.Send(new GetPost(Guid.NewGuid())), Is.Null);
            Assert.That(await mediator.Send(new DeletePost(Guid.NewGuid(), post.Id)), Is.False);
            Assert.That(await mediator.Send(new DeletePost(_currentUser.Id, post.Id)), Is.True);
        });
    }

    [Test]
    public async Task FeedShowsOnlyPublishedQuotesAndFallsBackToOtherBooks()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var author = new AppUser("Writer", "writer@example.com");
            Assert.That((await services.GetRequiredService<UserManager<AppUser>>().CreateAsync(author)).Succeeded, Is.True);
            var book = await DbDataCreator.CreateBookAsync(db);
            book.ImageData = new byte[] { 3 };
            var active = new ActiveBook(book.Id, author.Id);
            db.ActiveBooks.Add(active);
            db.BookNotes.Add(new BookNote("public quote", active.Id) { IsQuote = true });
            db.BookNotes.Add(new BookNote("private note", active.Id));
            db.BookOpinions.Add(new BookOpinion(4, "review", author.Id, book.Id));
            await db.SaveChangesAsync();
            var feed = await services.GetRequiredService<ISender>().Send(new GetFeed(_currentUser.Id, false, Array.Empty<ViewInput>()));
            Assert.That(feed.Select(x => x.Content), Does.Contain("public quote").And.Contain("review").And.Not.Contain("private note"));
            foreach (var item in feed.Where(x => x.Type is "quote" or "review"))
            {
                Assert.That(item.Books.Single().Id, Is.EqualTo(book.Id));
                Assert.That(item.Books.Single().CoverUrl, Does.StartWith($"/api/books/{book.Id}/cover?v="));
            }

            var guest = await services.GetRequiredService<ISender>().Send(new GetGuestFeed(null, null, null));
            Assert.That(guest.Where(x => x.Type is "quote" or "review").Select(x => x.Books.Single().CoverUrl),
                Is.All.EqualTo(feed.Single(x => x.Type == "review").Books.Single().CoverUrl));
            var review = feed.Single(x => x.Type == "review");
            Assert.That(review.Grade, Is.EqualTo(4));
            var mediator = services.GetRequiredService<ISender>();
            Assert.That(await mediator.Send(new MarkFeedViews(_currentUser.Id, new[] { new ViewInput("review", review.Id) })), Is.True);
            Assert.That((await mediator.Send(new GetFeed(_currentUser.Id, false, Array.Empty<ViewInput>()))).Any(x => x.Id == review.Id), Is.False);
            Assert.That((await mediator.Send(new GetFeed(_currentUser.Id, true, Array.Empty<ViewInput>()))).Any(x => x.Id == review.Id), Is.True);
        });
    }

    [Test]
    public async Task RecommendationsPreferBooksInFavoriteCategories()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var author = new AppUser("Writer", "writer@example.com");
            Assert.That((await services.GetRequiredService<UserManager<AppUser>>().CreateAsync(author)).Succeeded, Is.True);
            var otherAuthor = new AppUser("OtherWriter", "otherwriter@example.com");
            Assert.That((await services.GetRequiredService<UserManager<AppUser>>().CreateAsync(otherAuthor)).Succeeded, Is.True);
            var favorite = await DbDataCreator.CreateCategoryAsync(db, "Favorite");
            var match = await DbDataCreator.CreateBookAsync(db, "Match", categoryIds: new[] { favorite.Id });
            var other = await DbDataCreator.CreateBookAsync(db, "Other");
            var reader = await db.Users.Include(u => u.FavoriteCategories).SingleAsync(u => u.Id == _currentUser.Id);
            reader.FavoriteCategories.Add(favorite);
            db.Posts.Add(new Post { UserId = otherAuthor.Id, Books = new List<PostBook> { new() { BookId = other.Id } }, Content = "[{\"text\":\"other\"}]" });
            db.Posts.Add(new Post { UserId = author.Id, Books = new List<PostBook> { new() { BookId = match.Id } }, Content = "[{\"text\":\"match\"}]" });
            db.Posts.Add(new Post { UserId = author.Id, Books = new List<PostBook> { new() { BookId = match.Id } }, Content = "[{\"text\":\"match2\"}]" });
            await db.SaveChangesAsync();
            var feed = await services.GetRequiredService<ISender>().Send(new GetFeed(_currentUser.Id, false, Array.Empty<ViewInput>()));
            Assert.That(feed.Select(x => x.Books.Single().Id), Is.EqualTo(new[] { match.Id, match.Id, other.Id }));
        });
    }

    [Test]
    public async Task DemoActivityCanBeSeededTwiceWithoutDuplicates()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var manager = services.GetRequiredService<UserManager<AppUser>>();
            Assert.That((await manager.CreateAsync(new AppUser("Nastya", "nastyaBookActivity@gmail.com") { IsDemo = true })).Succeeded, Is.True);
            Assert.That((await manager.CreateAsync(new AppUser("Nikita", "nikitaBookActivity@gmail.com") { IsDemo = true })).Succeeded, Is.True);
            await DbDataCreator.CreateBookAsync(db);
            var context = (BookActivityContext)db;
            await DemoActivitySeeder.AddDemoActivityAsync(context);
            await DemoActivitySeeder.AddDemoActivityAsync(context);
            Assert.Multiple(() =>
            {
                Assert.That(db.Posts.Count(p => p.Title != null && p.Preview != null), Is.EqualTo(2));
                Assert.That(db.BookOpinions.Count(), Is.EqualTo(2));
                Assert.That(db.BookNotes.Count(), Is.EqualTo(2));
                Assert.That(db.Subscriptions.Count(), Is.EqualTo(2));
            });
        });
    }

    [Test]
    public async Task FirstPageWithoutSubscriptionsRanksActiveBooksInSqlAndSkipsEmptyAcknowledgements()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var author = new AppUser("Writer", "writer@example.com");
            var book = await DbDataCreator.CreateBookAsync(db);
            db.Users.Add(author);
            var active = new ActiveBook(book.Id, author.Id);
            db.ActiveBooks.AddRange(active, new ActiveBook(book.Id, _currentUser.Id));
            db.BookNotes.Add(new BookNote("quote", active.Id) { IsQuote = true });
            db.BookOpinions.Add(new BookOpinion(4, "review", author.Id, book.Id));
            db.Posts.Add(new Post { UserId = author.Id, Content = "Other" });
            await db.SaveChangesAsync();

            Guid? sessionTransaction = null;
            var candidateTransactions = new List<Guid?>();
            using var sql = new SqlCapture(db.Database.GetDbConnection().Database)
            {
                OnCommand = data =>
                {
                    var command = data.Command.CommandText;
                    if (command.Contains("INSERT INTO feed_sessions"))
                    {
                        sessionTransaction = data.Context.Database.CurrentTransaction?.TransactionId;
                    }

                    if (command.Contains("FROM feed_views ") && command.Contains("ORDER BY"))
                    {
                        candidateTransactions.Add(data.Context.Database.CurrentTransaction?.TransactionId);
                        Assert.That(data.Command.Transaction?.IsolationLevel,
                            Is.EqualTo(System.Data.IsolationLevel.RepeatableRead));
                    }
                }
            };
            using var scope = services.CreateScope();
            var request = new GetFeed(_currentUser.Id, false, [], Guid.NewGuid());
            var page = await scope.ServiceProvider.GetRequiredService<ISender>().Send(request);
            Assert.That(page.Take(2).Select(item => item.Type), Is.EquivalentTo(new[] { "review", "quote" }));
            Assert.That(page.Last().Relevant, Is.False);
            Assert.Multiple(() =>
            {
                Assert.That(sessionTransaction, Is.Not.Null);
                Assert.That(candidateTransactions, Has.Count.EqualTo(3).And.None.EqualTo(sessionTransaction));
                Assert.That(candidateTransactions.Distinct().Count(), Is.EqualTo(1));
                Assert.That(sql.Commands.Count(c => c.Contains("FROM books ") && !c.Contains("Title")), Is.Zero);
                Assert.That(sql.Commands.Count(c => c.StartsWith("SELECT") && c.Contains("FROM book_notes ")), Is.EqualTo(1));
            });
        });
    }

    [Test]
    public async Task ParallelFeedRetriesShareAcknowledgementsOnlyWithinTheirSession()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var author = new AppUser("Writer", "writer@example.com");
            var book = await DbDataCreator.CreateBookAsync(db);
            db.Users.Add(author);
            var review = new BookOpinion(4, "review", author.Id, book.Id);
            db.BookOpinions.Add(review);
            db.Posts.Add(new Post { Id = review.Id, UserId = author.Id, Content = "post" });
            await db.SaveChangesAsync();

            var post = new ViewInput("post", review.Id);
            var request = new GetFeed(_currentUser.Id, false, [post, post], Guid.NewGuid());

            async Task<string[]> Read(GetFeed query)
            {
                using var scope = services.CreateScope();
                var page = await scope.ServiceProvider.GetRequiredService<ISender>().Send(query);
                return page.Select(item => item.Type).ToArray();
            }

            var pages = await Task.WhenAll(Read(request), Read(request),
                Read(request with
                {
                    SessionId = Guid.NewGuid(),
                    Exclude = []
                }));
            Assert.That(pages[0], Is.EqualTo(new[] { "review" }));
            Assert.That(pages[1], Is.EqualTo(pages[0]));
            Assert.That(pages[2], Is.EquivalentTo(new[] { "post", "review" }));
            Assert.That(await Read(request with
            {
                Exclude = []
            }), Is.EqualTo(pages[0]));
            Assert.That(await db.FeedDeliveries.CountAsync(), Is.EqualTo(1));

            var active = new ActiveBook(book.Id, author.Id);
            var quote = new BookNote("quote", active.Id) { IsQuote = true };
            var note = new BookNote("private", active.Id);
            db.ActiveBooks.Add(active);
            db.BookNotes.AddRange(quote, note);
            await db.SaveChangesAsync();
            Assert.That(await Read(request with
            {
                Exclude = [new("review", review.Id), new("quote", quote.Id), new("quote", note.Id)]
            }), Is.Empty);
            Assert.That(await Read(request with
            {
                Exclude = []
            }), Is.Empty);
            Assert.That(await db.FeedDeliveries.CountAsync(), Is.EqualTo(3));
        });
    }

    [Test]
    public async Task FeedSessionExcludesDeliveredItemsAndNewPostsUntilRefresh()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var author = new AppUser("Writer", "writer@example.com");
            Assert.That((await services.GetRequiredService<UserManager<AppUser>>().CreateAsync(author)).Succeeded, Is.True);
            for (var i = 0; i < 25; i++)
                db.Posts.Add(new Post { UserId = author.Id, Content = "[{\"text\":\"post\"}]" });
            await db.SaveChangesAsync();
            var before = DateTime.UtcNow;
            var mediator = services.GetRequiredService<ISender>();
            var session = Guid.NewGuid();
            var first = await mediator.Send(new GetFeed(_currentUser.Id, false, Array.Empty<ViewInput>(), session, before));
            db.Posts.Add(new Post { UserId = author.Id, Content = "[{\"text\":\"new\"}]", TimeOfCreation = before.AddSeconds(1) });
            await db.SaveChangesAsync();
            var invalid = Guid.NewGuid();
            var previous = first.Select(x => new ViewInput(x.Type, x.Id)).Append(new ViewInput("post", invalid)).ToArray();
            IReadOnlyList<FeedItem> second;
            using (var sql = new SqlCapture(db.Database.GetDbConnection().Database))
            using (var scope = services.CreateScope())
            {
                second = await scope.ServiceProvider.GetRequiredService<ISender>()
                    .Send(new GetFeed(_currentUser.Id, false, previous, session, before));
                Assert.That(sql.Commands.Count(c => c.Contains("FROM book_notes ")), Is.EqualTo(1));
                Assert.That(sql.Commands.Count(c => c.Contains("FROM book_opinions ")), Is.EqualTo(1));
            }

            var retry = await mediator.Send(new GetFeed(_currentUser.Id, false, previous, session, before));
            Assert.That(first, Has.Count.EqualTo(20));
            Assert.That(second, Has.Count.EqualTo(5));
            Assert.That(first.Select(x => x.Id).Intersect(second.Select(x => x.Id)), Is.Empty);
            Assert.That(retry.Select(x => x.Id), Is.EqualTo(second.Select(x => x.Id)));
            Assert.That(await db.FeedDeliveries.AnyAsync(d => d.ItemId == invalid), Is.False);
            Assert.That(second.Any(x => x.Content.Contains("new")), Is.False);
            Assert.That(await mediator.Send(new MarkFeedViews(_currentUser.Id, new[] { new ViewInput("post", Guid.NewGuid()) })), Is.True);
            Assert.That(await db.FeedViews.CountAsync(), Is.Zero);
        });
    }

    [Test]
    public async Task ProfilePaginationDoesNotShiftWhenPostsAreAddedOrDeleted()
    {
        await WithServicesAsync(async (services, db) =>
        {
            for (var i = 0; i < 25; i++)
                db.Posts.Add(new Post { UserId = _currentUser.Id, Content = "[{\"text\":\"post\"}]" });
            await db.SaveChangesAsync();
            var mediator = services.GetRequiredService<ISender>();
            var first = await mediator.Send(new GetPosts(_currentUser.Id));
            Assert.That(first, Has.Count.EqualTo(20));

            var preview = await mediator.Send(new GetPosts(_currentUser.Id, Take: 5));
            Assert.That(preview.Select(p => p.Id), Is.EqualTo(first.Take(5).Select(p => p.Id)));
            var cursor = preview[3];
            var next = await mediator.Send(new GetPosts(_currentUser.Id, cursor.CreatedAt, cursor.Id, Take: 1));
            Assert.That(next.Single().Id, Is.EqualTo(preview[4].Id));

            db.Posts.Add(new Post { UserId = _currentUser.Id, Content = "[{\"text\":\"new\"}]" });
            var deleted = await db.Posts.SingleAsync(p => p.Id == first[0].Id);
            db.Posts.Remove(deleted);
            await db.SaveChangesAsync();
            var last = first[^1];
            var second = await mediator.Send(new GetPosts(_currentUser.Id, last.CreatedAt, last.Id));
            Assert.That(second, Has.Count.EqualTo(5));
            Assert.That(first.Select(p => p.Id).Intersect(second.Select(p => p.Id)), Is.Empty);
            Assert.That(second.Any(p => p.Content.Contains("new")), Is.False);
        });
    }
}
