using BookActivity.Common.Test;
using BookActivity.Domain.Commands.ActiveBookCommands.AddActiveBook;
using BookActivity.Domain.Interfaces.Hubs;
using BookActivity.Domain.Constants;
using BookActivity.Domain.Events.ActiveBookEvent;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using MongoDB.Driver;

namespace BookActivity.Domain.Test.Commands.ActiveBookCommands.AddActiveBook
{
    public class AddActiveBookCommandHandlerTest : BaseTest
    {
        protected override void ConfigureServices(IServiceCollection services)
        {
            Mock<INotificationsHub> notificationsHubMock = new();
            services.Replace(new ServiceDescriptor(typeof(INotificationsHub), notificationsHubMock.Object));
        }

        [Test]
        public async Task AddActiveBook_Ok_Async()
        {
            await WithServicesAsync(async (serviceProvider, dbContext) =>
            {
                var book = await DbDataCreator.CreateBookAsync(dbContext);

                var addActiveBookCommandHandler = serviceProvider.GetRequiredService<IRequestHandler<AddActiveBookCommand, ValidationResult>>();

                AddActiveBookCommand addActiveBookCommand = new()
                {
                    BookId = book.Id,
                    NumberPagesRead = 0,
                    TotalNumberPages = 580,
                    UserId = _currentUser.Id
                };
                var result = await addActiveBookCommandHandler.Handle(addActiveBookCommand, cancellationToken: default);

                Assert.That(result.IsValid, Is.True);
                dbContext.ClearChangeTracker();
                var activeBook = await dbContext.ActiveBooks.SingleAsync(x => x.Id == addActiveBookCommand.Id);
                Assert.That(activeBook.BookId, Is.EqualTo(book.Id));
                Assert.That(activeBook.UserId, Is.EqualTo(_currentUser.Id));
                Assert.That(activeBook.TotalNumberPages, Is.EqualTo(580));
                await serviceProvider.GetRequiredService<BookActivity.Infrastructure.Data.Outbox.OutboxDispatcher>().DispatchAsync();
                var events = await serviceProvider.GetRequiredService<IMongoDatabase>()
                    .GetCollection<AddActiveBookEvent>(EventMessageTypeConstants.AddActiveBook)
                    .Find(x => x.BookId == book.Id).ToListAsync();
                Assert.That(events, Has.Count.EqualTo(1));
            });
        }
    }
}
