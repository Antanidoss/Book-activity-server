using BookActivity.Common.Test;
using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public class FeedRankingTests : BaseTest
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task EmptyInterestsSkipRankingInAllSources(bool subscribed)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var author = new AppUser("Writer", "writer@example.com");
            db.Users.Add(author);
            if (subscribed)
            {
                db.Subscriptions.Add(new Subscription(_currentUser.Id, author.Id));
            }

            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, author.Id);
            db.ActiveBooks.Add(active);
            var date = DateTime.UnixEpoch;
            var review = new BookOpinion(4, "review", author.Id, book.Id) { TimeOfCreation = date };
            var quote = new BookNote("quote", active.Id) { IsQuote = true, TimeOfCreation = date };
            var post = new Post { UserId = author.Id, Content = "post", TimeOfCreation = date.AddDays(1) };
            db.BookOpinions.Add(review);
            db.BookNotes.Add(quote);
            db.Posts.Add(post);
            await db.SaveChangesAsync();

            using var sql = new SqlCapture(db.Database.GetDbConnection().Database);
            using var scope = services.CreateScope();
            var sender = scope.ServiceProvider.GetRequiredService<ISender>();
            var request = new GetFeed(_currentUser.Id, false, [], Guid.NewGuid());
            var page = await sender.Send(request);
            var expected = new[] { quote.Id, review.Id }.Order().Prepend(post.Id);
            Assert.That(page.Select(i => i.Id), Is.EqualTo(expected));
            Assert.That(page.Select(i => i.Following), Is.All.EqualTo(subscribed));
            Assert.That(page.Select(i => i.Relevant), Is.All.False);

            var sources = sql.Commands.Where(c => c.Contains("FROM feed_views ") && c.Contains("ORDER BY")).ToArray();
            Assert.That(sources, Has.Length.EqualTo(subscribed ? 6 : 3), string.Join('\n', sql.Commands));
            Assert.That(sql.Commands.Count(c => c.Contains("user_favorite_categories")), Is.EqualTo(1));
            foreach (var source in sources)
            {
                Assert.That(source, Does.Not.Contain("user_favorite_categories").And.Not.Contain("UNION ALL"));
                Assert.That(source, Does.Match("ORDER BY \\w+\\.\"TimeOfCreation\" DESC, \\w+\\.\"Id\""));
            }

            db.ActiveBooks.Add(new ActiveBook(book.Id, _currentUser.Id));
            await db.SaveChangesAsync();
            var ranked = await sender.Send(request);
            Assert.That(ranked.Where(i => i.Relevant).Select(i => i.Id), Is.EquivalentTo(new[] { quote.Id, review.Id }));
            Assert.That(ranked[0].Id == post.Id, Is.EqualTo(subscribed));
        });
    }
}
