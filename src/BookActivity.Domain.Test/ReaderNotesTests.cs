using BookActivity.Api.Controllers;
using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MediatR;

namespace BookActivity.Domain.Test;

public class ReaderNotesTests : BaseTest
{
    [Test]
    public async Task NotesArePrivateAndSurviveFileDeletion()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            var file = new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "book.pdf", Content = new byte[] { 1 } };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            var owner = new ReaderNotesController(services.GetRequiredService<ISender>(), _currentUser);
            var other = new ReaderNotesController(services.GetRequiredService<ISender>(), new CurrentUser { Id = Guid.NewGuid() });
            var input = new NoteInput("private", file.Version, "page:1");
            Assert.That(await other.Create(active.Id, input, default), Is.InstanceOf<NotFoundResult>());
            Assert.That(await owner.Create(active.Id, input, default), Is.InstanceOf<OkObjectResult>());
            var note = await db.ReaderNotes.SingleAsync();
            Assert.That(await other.List(active.Id, default), Is.InstanceOf<NotFoundResult>());
            Assert.That(await other.Update(active.Id, note.Id, input, default), Is.InstanceOf<NotFoundResult>());
            var oldVersion = note.Version;
            Assert.That(await other.Delete(active.Id, note.Id, oldVersion, default), Is.InstanceOf<NotFoundResult>());
            db.ReaderFiles.Remove(file);
            await db.SaveChangesAsync();
            Assert.That(await db.ReaderNotes.CountAsync(), Is.EqualTo(1));
            Assert.That(await owner.Update(active.Id, note.Id, input with
            {
                Text = "edited",
                Version = note.Version
            }, default), Is.InstanceOf<NoContentResult>());
            Assert.That(await owner.Delete(active.Id, note.Id, null, default), Is.InstanceOf<BadRequestResult>());
            Assert.That(await owner.Delete(active.Id, note.Id, Guid.Empty, default), Is.InstanceOf<BadRequestResult>());
            Assert.That(await owner.Delete(active.Id, note.Id, oldVersion, default), Is.InstanceOf<ConflictResult>());
            Assert.That((await db.ReaderNotes.AsNoTracking().SingleAsync()).Text, Is.EqualTo("edited"));
            Assert.That(await owner.Delete(active.Id, note.Id, note.Version, default), Is.InstanceOf<NoContentResult>());
            Assert.That(await owner.Delete(active.Id, note.Id, note.Version, default), Is.InstanceOf<NotFoundResult>());
        });
    }

    [Test]
    public async Task StaleNoteEditReturnsConflictAndKeepsTheFirstEdit()
    {
        await WithServicesAsync(async (_, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            var note = new ReaderNote { Id = Guid.NewGuid(), ActiveBook = active, ActiveBookId = active.Id, Text = "original", Version = Guid.NewGuid(), UpdatedAt = DateTime.UtcNow };
            db.ReaderNotes.Add(note);
            await db.SaveChangesAsync();
            var old = note.Version;
            await WithServicesAsync(async (firstServices, firstContext) => await WithServicesAsync(async (secondServices, secondContext) =>
            {
                var first = new ReaderNotesController(firstServices.GetRequiredService<ISender>(), _currentUser);
                var second = new ReaderNotesController(secondServices.GetRequiredService<ISender>(), _currentUser);
                await ((BookActivityContext)firstContext).ReaderNotes.SingleAsync();
                await ((BookActivityContext)secondContext).ReaderNotes.SingleAsync();
                var input = new NoteInput("first", null, null, old);
                Assert.That(await first.Update(active.Id, note.Id, input, default), Is.InstanceOf<NoContentResult>());
                Assert.That(await second.Update(active.Id, note.Id, input with
                {
                    Text = "second"
                }, default), Is.InstanceOf<ConflictResult>());
                Assert.That(await second.Update(active.Id, note.Id, input with
                {
                    Version = null
                }, default), Is.InstanceOf<BadRequestResult>());
            }));
            db.ChangeTracker.Clear();
            var result = await db.ReaderNotes.SingleAsync();
            Assert.That(result.Text, Is.EqualTo("first"));
            Assert.That(result.Version, Is.Not.EqualTo(old));
        });
    }
}
