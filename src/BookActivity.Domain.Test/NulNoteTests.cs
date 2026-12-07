using BookActivity.Api.Controllers;
using BookActivity.Application.Models.Dto.Create;
using BookActivity.Common.Test;
using BookActivity.Domain.Commands.BookNoteCommands.AddBookNote;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using AutoMapper;

namespace BookActivity.Domain.Test;

public class NulNoteTests : BaseTest
{
    [TestCase(true)]
    [TestCase(false)]
    public async Task RejectsNullCharacterInPublicNoteWithoutWriting(bool isQuote)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();

            var result = await services.GetRequiredService<IMediatorHandler>().SendCommandAsync(
                new AddBookNoteCommand(active.Id, "a\0b") { IsQuote = isQuote });

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Errors.Single().ErrorCode, Is.EqualTo("4002"));
            Assert.That(await db.BookNotes.CountAsync(), Is.Zero);
        });
    }

    [TestCase(false, 4002)]
    [TestCase(true, 4005)]
    public async Task PublicNoteControllerReturnsStableErrorCode(bool invalidLocation, int code)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            var file = new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "book.pdf", Content = new byte[] { 1 } };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            var controller = new BookNoteController(services.GetRequiredService<IMediatorHandler>(), services.GetRequiredService<IMapper>());
            var dto = new CreateBookNoteDto { ActiveBookId = active.Id, IsQuote = true, Note = invalidLocation ? "quote" : "a\0b", QuoteLocation = invalidLocation ? "pdf:\0x" : null, QuoteFileVersion = invalidLocation ? file.Version : null };

            var response = await controller.AddBookNote(dto);

            Assert.That(response, Is.InstanceOf<BadRequestObjectResult>());
            Assert.That(((BadRequestObjectResult)response).Value, Has.Property("errorCode").EqualTo(code));
            Assert.That(await db.BookNotes.CountAsync(), Is.Zero);
        });
    }

    [Test]
    public async Task RejectsNullCharacterInPublicQuoteLocation()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            var file = new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "book.pdf", Content = new byte[] { 1 } };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();

            var result = await services.GetRequiredService<IMediatorHandler>().SendCommandAsync(
                new AddBookNoteCommand(active.Id, "quote") { IsQuote = true, QuoteFileVersion = file.Version, QuoteLocation = "pdf:\0x" });

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Errors.Single().ErrorCode, Is.EqualTo("4005"));
            Assert.That(await db.BookNotes.CountAsync(), Is.Zero);
        });
    }

    [Test]
    public async Task RejectsNullCharacterInPrivateNoteAndPreservesExistingNote()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            var note = new ReaderNote { Id = Guid.NewGuid(), ActiveBook = active, ActiveBookId = active.Id, Text = "original", Version = Guid.NewGuid(), UpdatedAt = DateTime.UtcNow };
            var file = new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "book.pdf", Content = new byte[] { 1 } };
            db.ReaderNotes.Add(note);
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            var controller = new ReaderNotesController(services.GetRequiredService<ISender>(), _currentUser);

            var create = await controller.Create(active.Id, new("a\0b", null, null), default);
            var position = await controller.Create(active.Id, new("valid", file.Version, "page:\01"), default);
            var update = await controller.Update(active.Id, note.Id, new("a\0b", null, null, note.Version), default);

            foreach (var response in new[] { create, position, update })
            {
                Assert.That(response, Is.InstanceOf<BadRequestObjectResult>());
                Assert.That(((BadRequestObjectResult)response).Value, Has.Property("errorCode").EqualTo(4005));
            }

            db.ClearChangeTracker();
            Assert.That(await db.ReaderNotes.CountAsync(), Is.EqualTo(1));
            Assert.That((await db.ReaderNotes.SingleAsync()).Text, Is.EqualTo("original"));
        });
    }
}
