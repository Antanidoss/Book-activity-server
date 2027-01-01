using BookActivity.Common.Test;
using BookActivity.Domain.Commands.ActiveBookCommands.RemoveActiveBook;
using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Domain.Commands.AppUserCommands;
using BookActivity.Domain.Commands.AppUserCommands.SubscribeAppUser;
using BookActivity.Domain.Commands.BookNoteCommands;
using BookActivity.Domain.Commands.BookNoteCommands.AddBookNote;
using BookActivity.Domain.Commands.BookOpinionCommads.AddBookOpinion;
using BookActivity.Domain.Commands.BookOpinionCommads.AddLike;
using BookActivity.Domain.Commands.ReaderPosition;
using BookActivity.Domain.Achievements;
using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public class AchievementTests : BaseTest
{
    [Test]
    public async Task StreaksUnlockEveryReachedThresholdOnceAndSurviveAShorterRecord()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var user = _currentUser.Id;
            var sender = services.GetRequiredService<ISender>();
            string[] awards = ["streak-3", "streak-7", "streak-30", "streak-100", "streak-365"];
            (int Record, int Count)[] milestones =
                [(2, 0), (3, 1), (6, 1), (99, 3), (100, 4), (364, 4), (365, 5), (365, 5), (3, 5)];

            foreach (var (record, count) in milestones)
            {
                await using var transaction = await db.Database.BeginTransactionAsync();
                await AchievementAwards.AwardStreakAsync(db, user, record, CancellationToken.None);
                await transaction.CommitAsync();

                var profile = await sender.Send(new GetAchievements(user));
                Assert.That(profile.EarnedIds, Is.EqualTo(awards.Take(count)));
            }
        });
    }

    [Test]
    public async Task PaperProgressOnTheThirdDayAwardsTheStreakBeforeTheProfileIsOpened()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var user = _currentUser.Id;
            var sender = services.GetRequiredService<ISender>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, user) { PaperPageCount = 100, ReadingFraction = .02 };
            db.ActiveBooks.Add(active);
            var today = DateTime.UtcNow.Date;
            db.ReadingEvents.AddRange(Enumerable.Range(1, 2).Select(day => new ReadingEvent
            {
                UserId = user,
                ActiveBookId = active.Id,
                BookId = book.Id,
                Timestamp = today.AddDays(-day).AddHours(12),
                ProgressDelta = .01
            }));
            await db.SaveChangesAsync();

            var update = await sender.Send(new UpdatePaperPage(active.Id, user, 3, null));
            Assert.That(update.Status, Is.EqualTo(ReaderFileStatus.Ok));
            await db.ReadingEvents.Where(e => e.UserId == user).ExecuteDeleteAsync();

            var profile = await sender.Send(new GetAchievements(user));
            Assert.That(profile.EarnedIds, Is.EqualTo(new[] { "streak-3" }));
        });
    }

    [Test]
    public async Task OpeningAnExistingProfileAwardsPastStreaksAndPreservesFeaturedBadges()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var user = _currentUser.Id;
            var sender = services.GetRequiredService<ISender>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, user);
            db.ActiveBooks.Add(active);
            db.AchievementProfiles.Add(new AchievementProfile
            {
                UserId = user,
                EarnedIds = ["posts-1"],
                FeaturedIds = ["posts-1"]
            });
            var first = DateTime.UtcNow.Date.AddDays(-30).AddHours(12);
            db.ReadingEvents.AddRange(Enumerable.Range(0, 7).Select(day => new ReadingEvent
            {
                UserId = user,
                ActiveBookId = active.Id,
                BookId = book.Id,
                Timestamp = first.AddDays(day),
                ProgressDelta = .01
            }));
            await db.SaveChangesAsync();

            var backfilled = await sender.Send(new GetAchievements(user));
            Assert.That(backfilled.EarnedIds, Is.EqualTo(new[] { "posts-1", "streak-3", "streak-7" }));
            Assert.That(backfilled.FeaturedIds, Is.EqualTo(new[] { "posts-1" }));
            await db.ReadingEvents.Where(e => e.UserId == user).ExecuteDeleteAsync();
            Assert.That(await sender.Send(new SetFeaturedAchievements(user, ["streak-30"])), Is.Null);
            var selected = await sender.Send(new SetFeaturedAchievements(user, ["streak-7"]));
            Assert.That(selected.FeaturedIds, Is.EqualTo(new[] { "streak-7" }));
            Assert.That(selected.EarnedIds, Is.EqualTo(backfilled.EarnedIds));
        });
    }

    [Test]
    [Category("FreshDatabase")]
    public async Task BackfillCountsDistinctCompletedBooksAndGenreAliasesForTheirOwner()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var other = new AppUser("Other", "other@example.test");
            db.Users.Add(other);
            await db.SaveChangesAsync();

            var author = await DbDataCreator.CreateAuthorAsync(db);
            var fantasy = await DbDataCreator.CreateCategoryAsync(db, "Фэнтези");
            var alias = await DbDataCreator.CreateCategoryAsync(db, "Fantasy");
            var bookIds = new List<Guid>();
            for (var i = 0; i < 6; i++)
            {
                var book = await DbDataCreator.CreateBookAsync(db, title: $"Book {i}", authorIds: [author.Id],
                    categoryIds: i == 0 ? [fantasy.Id] : [fantasy.Id, alias.Id]);
                bookIds.Add(book.Id);
            }

            var migrator = db.Database.GetService<IMigrator>();
            await migrator.MigrateAsync("20261210092643_AddExternalLogins");
            for (var i = 0; i < bookIds.Count; i++)
            {
                // Seed the historical schema exercised by this migration.
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO active_books ("Id", "BookId", "UserId", "ReadingFraction", "ProgressRestorePending",
                        "TimeOfCreation", "TimeOfUpdate")
                    VALUES ({Guid.NewGuid()}, {bookIds[i]}, {_currentUser.Id}, {(i < 5 ? 1 : 0.99)}, false, now(), now()),
                           ({Guid.NewGuid()}, {bookIds[i]}, {other.Id}, {(i < 4 ? 1 : 0)}, false, now(), now())
                    """);
            }

            var sender = services.GetRequiredService<ISender>();
            await migrator.MigrateAsync();
            Assert.That(await db.ActiveBooks.CountAsync(book => book.PaperPageCount == null), Is.EqualTo(12));
            Assert.That(await db.AchievementProfiles.CountAsync(), Is.EqualTo(2));
            await db.ActiveBooks.ExecuteDeleteAsync();
            var mine = await sender.Send(new GetAchievements(_currentUser.Id));
            var theirs = await sender.Send(new GetAchievements(other.Id));
            Assert.That(mine.EarnedIds, Is.EqualTo(new[] { "finished-1", "finished-3", "finished-5", "fantasy-5" }));
            Assert.That(mine.FeaturedIds, Is.EqualTo(mine.EarnedIds));
            Assert.That(theirs.EarnedIds, Is.EqualTo(new[] { "finished-1", "finished-3" }));
            Assert.That(await sender.Send(new GetAchievements(Guid.NewGuid())), Is.Null);
            var next = await db.Books.Where(b => b.Title == "Book 5").Select(b => b.Id).SingleAsync();
            await sender.Send(new CreateCompletedBook(next, other.Id));
            Assert.That((await sender.Send(new GetAchievements(other.Id))).EarnedIds, Does.Contain("fantasy-5"));
        });
    }

    [Test]
    public async Task ReadingAndCommunityCommandsUnlockTheirOwnMetrics()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var me = _currentUser.Id;
            var sender = services.GetRequiredService<ISender>();
            Assert.That((await sender.Send(new GetAchievements(me))).EarnedIds, Is.Empty);
            var book = await DbDataCreator.CreateBookAsync(db);
            var other = new AppUser("Author", "author@example.test");
            var parent = new PostComment
            {
                User = other,
                Text = "Question",
                Post = new Post { User = other, Content = "Post" }
            };
            var active = new ActiveBook(book.Id, me);
            var file = new ReaderFile
            {
                ActiveBook = active,
                ActiveBookId = active.Id,
                Version = Guid.NewGuid(),
                PositionVersion = Guid.NewGuid(),
                FileName = "book.pdf",
                Content = [1],
                PageCount = 10
            };
            db.PostComments.Add(parent);
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();

            var pos = new ReaderPositionInput(file.Version, file.PositionVersion, "page:10", 1, 10);
            Assert.That((await sender.Send(new UpdateReaderPosition(active.Id, me, pos))).Status, Is.EqualTo(ReaderPositionStatus.Ok));
            Assert.That(await sender.Send(new SetWantedBook(me, book.Id, true)), Is.True);
            Assert.That((await sender.Send(new SubscribeAppUserCommand(other.Id, me))).IsValid, Is.True);
            Assert.That((await sender.Send(new AddBookOpinionCommand
            {
                BookId = book.Id,
                UserId = me,
                Grade = 5,
                Descriptions = "A good read."
            })).IsValid, Is.True);
            Assert.That((await sender.Send(new AddBookNoteCommand(active.Id, "Private note"))).IsValid, Is.True);
            Assert.That((await sender.Send(new GetAchievements(me))).EarnedIds, Does.Not.Contain("quotes-1"));
            Assert.That((await sender.Send(new AddBookNoteCommand(active.Id, "Excerpt") { IsQuote = true })).IsValid, Is.True);
            var quoteId = await db.BookNotes.Where(n => n.IsQuote).Select(n => n.Id).SingleAsync();

            Assert.That(await sender.Send(new AddPostComment(parent.PostId, me, parent.Id, "Reply")), Is.True);
            for (var i = 0; i < 5; i++)
            {
                Assert.That(await sender.Send(new ChangePostLike(parent.PostId, me, true)), Is.True);
                Assert.That(await sender.Send(new ChangePostLike(parent.PostId, me, false)), Is.True);
            }

            Assert.That(await sender.Send(new ChangePostCommentLike(parent.PostId, parent.Id, me, true)), Is.True);
            Assert.That((await sender.Send(new ChangeQuoteLike(quoteId, me, true))).IsValid, Is.True);
            Assert.That((await sender.Send(new AddLikeCommand(me, book.Id, me))).IsValid, Is.True);
            var result = await sender.Send(new GetAchievements(me));
            Assert.That(result.EarnedIds, Is.EquivalentTo(new[] { "finished-1", "wanted-1", "following-1", "reviews-1",
                "quotes-1", "comments-1", "replies-1", "liked-posts-1", "liked-comments-1", "liked-quotes-1", "liked-reviews-1" }));
            Assert.That(result.FeaturedIds, Is.EqualTo(new[] { "finished-1", "wanted-1", "following-1", "reviews-1" }));
        });
    }

    [Test]
    public async Task DeletedCompletionsCountTowardsLaterGenreMilestonesAndRereadsCountOnce()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var sender = services.GetRequiredService<ISender>();
            var category = await DbDataCreator.CreateCategoryAsync(db, "Детективы");
            var author = await DbDataCreator.CreateAuthorAsync(db);
            var books = new List<Guid>();
            for (var i = 0; i < 5; i++)
            {
                var book = await DbDataCreator.CreateBookAsync(db, $"Detective {i}", authorIds: [author.Id],
                    categoryIds: [category.Id]);
                books.Add(book.Id);
            }

            foreach (var id in books.Take(4).Append(books[0]))
            {
                var completed = await sender.Send(new CreateCompletedBook(id, _currentUser.Id));
                Assert.That(completed.Status, Is.EqualTo(ReaderFileStatus.Ok));
                var removed = await sender.Send(new RemoveActiveBookCommand(completed.ActiveBookId, _currentUser.Id));
                Assert.That(removed.IsValid, Is.True);
            }

            var before = await sender.Send(new GetAchievements(_currentUser.Id));
            Assert.That(before.EarnedIds, Is.EquivalentTo(new[] { "finished-1", "finished-3" }));
            await sender.Send(new CreateCompletedBook(books[4], _currentUser.Id));
            var after = await sender.Send(new GetAchievements(_currentUser.Id));
            Assert.That(after.EarnedIds, Is.EquivalentTo(new[] { "finished-1", "finished-3", "finished-5", "detective-5" }));
        });
    }

    [Test]
    public async Task ConcurrentPublicationsAwardEachMilestoneOnceAndSurviveDeletionBeforeViewing()
    {
        var create = new CreatePost(_currentUser.Id, "Shelf", null, """[{"text":"Notes"}]""");
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => WithServicesAsync(async (services, db) =>
        {
            Assert.That(await services.GetRequiredService<ISender>().Send(create), Is.EqualTo(PostError.None));
        })));

        await WithServicesAsync(async (services, db) =>
        {
            var sender = services.GetRequiredService<ISender>();
            foreach (var id in await db.Posts.Select(p => p.Id).ToListAsync())
                Assert.That(await sender.Send(new DeletePost(_currentUser.Id, id)), Is.True);

            var profile = await sender.Send(new GetAchievements(_currentUser.Id));
            string[] expected = ["posts-1", "posts-3", "posts-5", "posts-10"];
            Assert.That(profile.EarnedIds, Is.EqualTo(expected));
            Assert.That(profile.FeaturedIds, Is.EqualTo(expected));
            var chosen = await sender.Send(new SetFeaturedAchievements(_currentUser.Id, ["posts-10", "posts-1"]));
            Assert.That(chosen.FeaturedIds, Is.EqualTo(new[] { "posts-10", "posts-1" }));

            string[][] invalid = [null, ["posts-3", "posts-3"], ["posts-100"], ["unknown"], [" "],
                ["posts-1", "posts-3", "posts-5", "posts-10", "posts-100"]];
            foreach (var ids in invalid)
                Assert.That(await sender.Send(new SetFeaturedAchievements(_currentUser.Id, ids)), Is.Null);

            Assert.That((await sender.Send(new GetAchievements(_currentUser.Id))).FeaturedIds, Is.EqualTo(chosen.FeaturedIds));
            Assert.That((await sender.Send(new SetFeaturedAchievements(_currentUser.Id, []))).FeaturedIds, Is.Empty);

            var book = await DbDataCreator.CreateBookAsync(db);
            Assert.That(await sender.Send(create with
            {
                BookIds = [book.Id]
            }), Is.EqualTo(PostError.None));
            var after = await sender.Send(new GetAchievements(_currentUser.Id));
            Assert.That(after.EarnedIds, Does.Contain("mentioned-books-1"));
            Assert.That(after.FeaturedIds, Is.Empty);
            for (var i = 0; i < 9; i++)
                Assert.That(await sender.Send(create), Is.EqualTo(PostError.None));

            Assert.That((await sender.Send(new GetAchievements(_currentUser.Id))).EarnedIds, Does.Contain("posts-20"));
        });
    }
}
