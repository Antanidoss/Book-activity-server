using BookActivity.Api.Controllers;
using BookActivity.Common.Test;
using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BookActivity.Domain.Test;

public class ReadingMemoryTests : BaseTest
{
    private static readonly DateTime Today = new(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc);

    protected override void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton(Mock.Of<TimeProvider>(clock => clock.GetUtcNow() == new DateTimeOffset(Today)));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task OnlyOwnerGetsThreeDayOldMemoryWithAnniversaryFirst(bool isQuote)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id);
            db.ActiveBooks.Add(active);
            var anniversary = Today.AddYears(-1);
            db.BookNotes.Add(new BookNote("recent", active.Id)
            {
                IsQuote = isQuote,
                TimeOfCreation = Today.AddDays(-2)
            });
            await db.SaveChangesAsync();
            var controller = new FeedController(services.GetRequiredService<ISender>());
            Assert.That(await controller.Memory(_currentUser, default), Is.InstanceOf<NoContentResult>());

            var note = new BookNote("memory", active.Id)
            {
                IsQuote = isQuote,
                TimeOfCreation = Today.AddDays(-3).AddHours(23)
            };
            db.BookNotes.Add(note);
            await db.SaveChangesAsync();

            async Task<ReadingMemory> Load()
            {
                var result = (OkObjectResult)await controller.Memory(_currentUser, default);

                return (ReadingMemory)result.Value;
            }

            var fallback = await Load();
            Assert.That(fallback.UserId, Is.EqualTo(_currentUser.Id));
            Assert.That(fallback.Day, Is.EqualTo(DateOnly.FromDateTime(Today)));
            Assert.That(fallback.Text, Is.EqualTo(note.Note));
            Assert.That(fallback.IsQuote, Is.EqualTo(isQuote));
            Assert.That(fallback.IsAnniversary, Is.False);
            Assert.That(fallback.Book.Id, Is.EqualTo(book.Id));
            Assert.That(fallback.Book.CoverUrl, Does.StartWith($"/api/books/{book.Id}/cover?v="));
            Assert.That(fallback.Authors, Is.Not.Empty);

            db.ReaderNotes.Add(new ReaderNote
            {
                Id = Guid.NewGuid(),
                ActiveBookId = active.Id,
                Text = "reader",
                UpdatedAt = anniversary.AddHours(23)
            });
            await db.SaveChangesAsync();

            var memory = await Load();
            Assert.That(memory.Text, Is.EqualTo("reader"));
            Assert.That(memory.IsQuote, Is.False);
            Assert.That(memory.IsAnniversary, Is.True);
            Assert.That(memory.NoteDate, Is.EqualTo(DateOnly.FromDateTime(anniversary)));
            Assert.That((await Load()).Text, Is.EqualTo(memory.Text));
            var other = new CurrentUser { Id = Guid.NewGuid() };
            Assert.That(await controller.Memory(other, default), Is.InstanceOf<NoContentResult>());
        });
    }
}
