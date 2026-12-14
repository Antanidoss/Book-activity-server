using BookActivity.Api.Controllers;
using BookActivity.Common.Test;
using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public class PaperBookTests : BaseTest
{
    [Test]
    public async Task TracksPaperPagesWithoutAFileAndCountsOnlyNewProgress()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var sender = services.GetRequiredService<ISender>();
            var controller = new PaperBooksController(sender, _currentUser);
            var input = new CreatePaperBookInput(book.Id, 200, 30);
            Assert.That(await controller.Create(input, default), Is.TypeOf<OkObjectResult>());
            var active = await db.ActiveBooks.AsNoTracking().SingleAsync();
            Assert.That(active.PaperPageCount, Is.EqualTo(200));
            Assert.That(active.ReadingFraction, Is.EqualTo(.15));
            Assert.That(await db.ReadingEvents.AnyAsync(), Is.False);

            Assert.That(await controller.Update(active.Id, 80, default), Is.TypeOf<NoContentResult>());
            Assert.That(await controller.Update(active.Id, 80, default), Is.TypeOf<NoContentResult>());
            Assert.That(await controller.Create(input, default), Is.TypeOf<OkObjectResult>());
            Assert.That(await controller.Update(active.Id, 79, default), Is.TypeOf<ConflictObjectResult>());
            Assert.That(await controller.Update(active.Id, 201, default), Is.TypeOf<BadRequestObjectResult>());
            var foreign = new PaperBooksController(sender, new CurrentUser { Id = Guid.NewGuid() });
            Assert.That(await foreign.Update(active.Id, 100, default), Is.TypeOf<NotFoundObjectResult>());

            Assert.That(await controller.Update(active.Id, 200, default), Is.TypeOf<NoContentResult>());
            Assert.That(await db.ActiveBooks.AsNoTracking().Select(row => row.ReadingFraction).SingleAsync(),
                Is.EqualTo(1));
            Assert.That(await db.ReadingEvents.CountAsync(), Is.EqualTo(2));
            Assert.That(await db.ReadingEvents.SumAsync(row => row.ProgressDelta), Is.EqualTo(.85).Within(.00001));
            Assert.That(await db.ReaderFiles.AnyAsync(), Is.False);
            Assert.That((await sender.Send(new UploadReaderFile(active.Id, _currentUser.Id, null, true))).Status,
                Is.EqualTo(ReaderFileStatus.Conflict));
        });
    }

    [Test]
    public async Task ValidatesPaperCreationAndKeepsExistingBooksIntact()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var sender = services.GetRequiredService<ISender>();
            var controller = new PaperBooksController(sender, _currentUser);
            foreach (var (total, page) in new[] { (0, 0), (-1, 0), (20, 21), (20, -1) })
            {
                Assert.That(await controller.Create(new(book.Id, total, page), default),
                    Is.TypeOf<BadRequestObjectResult>());
            }

            Assert.That(await db.ActiveBooks.AnyAsync(), Is.False);
            var completed = await sender.Send(new CreateCompletedBook(book.Id, _currentUser.Id));
            Assert.That(await controller.Update(completed.ActiveBookId, 1, default), Is.TypeOf<NotFoundObjectResult>());
            Assert.That(await controller.Create(new(book.Id, 25, 0), default), Is.TypeOf<ConflictObjectResult>());
            Assert.That(await db.ActiveBooks.AsNoTracking().Select(row => row.PaperPageCount).SingleAsync(), Is.Null);
        });
    }
}
