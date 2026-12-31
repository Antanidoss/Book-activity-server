using BookActivity.Api.Controllers;
using BookActivity.Common.Test;
using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatistic;
using BookActivity.Shared.Models;
using HotChocolate;
using HotChocolate.Execution;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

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
            Assert.That(await controller.Update(active.Id, 201, default), Is.TypeOf<BadRequestObjectResult>());
            var foreign = new PaperBooksController(sender, new CurrentUser { Id = Guid.NewGuid() });
            Assert.That(await foreign.Update(active.Id, 100, default), Is.TypeOf<NotFoundObjectResult>());
            var unauthorized = await sender.Send(
                new CompleteReading(active.Id, Guid.NewGuid(), DateTimeOffset.MinValue));
            Assert.That(unauthorized.Status, Is.EqualTo(ReaderFileStatus.NotFound));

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
    public async Task CorrectsCompletedPaperBookWithoutAddingReadingActivity()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var sender = services.GetRequiredService<ISender>();
            var controller = new PaperBooksController(sender, _currentUser);
            Assert.That(await controller.Create(new(book.Id, 200, 30), default), Is.TypeOf<OkObjectResult>());
            var active = await db.ActiveBooks.AsNoTracking().SingleAsync();
            Assert.That(await controller.Update(active.Id, 200, default), Is.TypeOf<NoContentResult>());
            var statistic = new GetActiveBookStatisticQuery(_currentUser.Id);
            Assert.That((await sender.Send(statistic)).Books.Single().ReadingPercentage, Is.EqualTo(100));

            var completed = await db.ActiveBooks.AsNoTracking().SingleAsync();
            Assert.That(await controller.Update(active.Id, 79, default, expectedUpdate: completed.TimeOfUpdate),
                Is.TypeOf<NoContentResult>());
            Assert.That((await sender.Send(statistic)).Books.Single().ReadingPercentage,
                Is.EqualTo(39.5).Within(.00001));
            var corrected = await db.ActiveBooks.AsNoTracking().SingleAsync();
            Assert.That(await controller.Update(active.Id, 0, default, expectedUpdate: corrected.TimeOfUpdate),
                Is.TypeOf<NoContentResult>());
            Assert.That(await controller.Update(active.Id, 0, default, expectedUpdate: corrected.TimeOfUpdate),
                Is.TypeOf<NoContentResult>());
            Assert.That(await controller.Update(active.Id, -1, default), Is.TypeOf<BadRequestObjectResult>());
            Assert.That(await db.ActiveBooks.AsNoTracking().Select(row => row.ReadingFraction).SingleAsync(), Is.Zero);
            Assert.That((await db.ReadingEvents.SingleAsync()).ProgressDelta, Is.EqualTo(.85).Within(.00001));
        });
    }

    [Test]
    public async Task RejectsAStalePaperPageUpdate()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var controller = new PaperBooksController(services.GetRequiredService<ISender>(), _currentUser);
            Assert.That(await controller.Create(new(book.Id, 100, 30), default), Is.TypeOf<OkObjectResult>());
            var active = await db.ActiveBooks.AsNoTracking().SingleAsync();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();

            async Task<DateTimeOffset> ReadVersionAsync()
            {
                var response = await executor.ExecuteAsync(
                    "{ activeBooks(skip: 0, take: 1) { items { timeOfUpdate } } }");
                using var json = JsonDocument.Parse(response.ToJson());
                Assert.That(json.RootElement.TryGetProperty("errors", out _), Is.False, response.ToJson());
                return json.RootElement.GetProperty("data").GetProperty("activeBooks")
                    .GetProperty("items")[0].GetProperty("timeOfUpdate").GetDateTimeOffset();
            }

            var originalVersion = await ReadVersionAsync();
            Assert.That(await controller.Update(active.Id, 90, default, expectedUpdate: originalVersion),
                Is.TypeOf<NoContentResult>());

            Assert.That(await controller.Update(active.Id, 80, default, expectedUpdate: originalVersion),
                Is.TypeOf<ConflictObjectResult>());
            Assert.That(await controller.Update(active.Id, 80, default), Is.TypeOf<ConflictObjectResult>());
            var advancedVersion = await ReadVersionAsync();
            Assert.That(await controller.Update(active.Id, 30, default, expectedUpdate: advancedVersion),
                Is.TypeOf<NoContentResult>());
            Assert.That(await controller.Update(active.Id, 90, default, expectedUpdate: originalVersion),
                Is.TypeOf<ConflictObjectResult>());
            Assert.That(await db.ActiveBooks.AsNoTracking().Select(row => row.ReadingFraction).SingleAsync(),
                Is.EqualTo(.3));
            Assert.That(await db.ReadingEvents.CountAsync(), Is.EqualTo(1));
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
