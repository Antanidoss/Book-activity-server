using BookActivity.Common.Test;
using BookActivity.Domain.Commands.BookCommands.UpdateBook;
using FluentValidation.Results;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public class UpdateBookRelationshipsHandlerTests : BaseTest
{
    [Test]
    public async Task MissingBookAndInvalidAuthorsTakePrecedenceOverCategorySelection()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);

            async Task<string> Error(Guid bookId, Guid[] authors, Guid[] categories)
            {
                using var scope = services.CreateScope();
                var handler = scope.ServiceProvider.GetRequiredService<IRequestHandler<UpdateBookCommand, ValidationResult>>();
                var result = await handler.Handle(new UpdateBookCommand
                {
                    BookId = bookId,
                    UserId = _currentUser.Id,
                    AuthorIds = authors,
                    CategoryIds = categories
                }, default);
                return result.Errors.Single().ErrorMessage;
            }

            Assert.That(await Error(Guid.NewGuid(), Array.Empty<Guid>(), Array.Empty<Guid>()), Is.EqualTo("Book not found."));
            Assert.That(await Error(book.Id, new[] { Guid.NewGuid() }, Array.Empty<Guid>()), Is.EqualTo("Select valid authors."));
            Assert.That(await Error(book.Id, null, Array.Empty<Guid>()), Is.EqualTo("Select valid categories."));
        });
    }
}
