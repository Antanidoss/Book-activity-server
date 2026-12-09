using BookActivity.Common.Test;
using BookActivity.Domain.Commands.BookCommands.UpdateBook;
using BookActivity.Domain.Commands.BookCommands.Validations;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test.Commands.BookCommands.UpdateBook
{
    public class UpdateBookCommandHandlerTest : BaseTest
    {
        const string _newTitle = "New title";
        const string _newDescription = "New description";

        [Test]
        public async Task ReplacingCoverDisablesOpenLibraryCover()
        {
            await WithServicesAsync(async (services, db) =>
            {
                var book = await DbDataCreator.CreateBookAsync(db);
                book.OpenLibraryCoverId = 123;
                book.IsDescriptionMachineTranslated = true;
                await db.SaveChangesAsync();
                var handler = services.GetRequiredService<IRequestHandler<UpdateBookCommand, ValidationResult>>();
                var result = await handler.Handle(new UpdateBookCommand
                {
                    BookId = book.Id,
                    UserId = _currentUser.Id,
                    Title = book.Title,
                    Description = book.Description,
                    ImageData = new byte[] { 1, 2, 3 }
                }, default);
                Assert.That(result.IsValid, Is.True);
                db.ClearChangeTracker();
                var saved = await db.Books.SingleAsync(b => b.Id == book.Id);
                Assert.That(saved.OpenLibraryCoverId, Is.Null);
                Assert.That(saved.LastEditedByAdminId, Is.EqualTo(_currentUser.Id));
                Assert.That(saved.IsDescriptionMachineTranslated, Is.True);
                Assert.That(saved.ImageData, Is.EqualTo(new byte[] { 1, 2, 3 }));
                await handler.Handle(new UpdateBookCommand
                {
                    BookId = book.Id,
                    UserId = Guid.NewGuid(),
                    Title = saved.Title,
                    Description = saved.Description
                }, default);
                db.ClearChangeTracker();
                saved = await db.Books.SingleAsync(b => b.Id == book.Id);
                Assert.That(saved.LastEditedByAdminId, Is.EqualTo(_currentUser.Id));
            });
        }

        [Test]
        public async Task UpdateBook_ReplacesAuthorsAndCategories_AndRejectsInvalidIds()
        {
            await WithServicesAsync(async (services, db) =>
            {
                var book = await DbDataCreator.CreateBookAsync(db);
                var author = await DbDataCreator.CreateAuthorAsync(db, "Another", "Author");
                var category = await DbDataCreator.CreateCategoryAsync(db, "Another category");
                var handler = services.GetRequiredService<IRequestHandler<UpdateBookCommand, ValidationResult>>();
                var result = await handler.Handle(new UpdateBookCommand
                {
                    BookId = book.Id,
                    UserId = _currentUser.Id,
                    AuthorIds = new[] { author.Id },
                    CategoryIds = new[] { category.Id }
                }, default);
                Assert.That(result.IsValid, Is.True, string.Join(", ", result.Errors));
                db.ClearChangeTracker();
                var saved = await db.Books.Include(b => b.BookAuthors).Include(b => b.BookCategories).SingleAsync(b => b.Id == book.Id);
                Assert.That(saved.BookAuthors.Select(a => a.AuthorId), Is.EquivalentTo(new[] { author.Id }));
                Assert.That(saved.BookCategories.Select(c => c.CategoryId), Is.EquivalentTo(new[] { category.Id }));
                result = await handler.Handle(new UpdateBookCommand
                {
                    BookId = book.Id,
                    UserId = _currentUser.Id,
                    CategoryIds = new[] { Guid.NewGuid() }
                }, default);
                Assert.That(result.IsValid, Is.False);
                db.ClearChangeTracker();
                saved = await db.Books.Include(b => b.BookCategories).SingleAsync(b => b.Id == book.Id);
                Assert.That(saved.BookCategories.Select(c => c.CategoryId), Is.EquivalentTo(new[] { category.Id }));
            });
        }

        [Test]
        public async Task UpdateBook_Ok_Async()
        {
            await WithServicesAsync(async (serviceProvider, dbContext) =>
            {
                var book = await DbDataCreator.CreateBookAsync(dbContext);

                book.IsDescriptionMachineTranslated = true;
                await dbContext.SaveChangesAsync();
                var updateBookCommandHandler = serviceProvider.GetRequiredService<IRequestHandler<UpdateBookCommand, ValidationResult>>();

                UpdateBookCommand updateBookCommand = new()
                {
                    BookId = book.Id,
                    UserId = _currentUser.Id,
                    Title = _newTitle,
                    Description = _newDescription
                };

                await updateBookCommandHandler.Handle(updateBookCommand, cancellationToken: default);

                dbContext.ClearChangeTracker();
                book = await dbContext.Books.FirstOrDefaultAsync(b => b.Id == book.Id);

                Assert.NotNull(book);
                Assert.That(book.Title, Is.EqualTo(_newTitle));
                Assert.That(book.Description, Is.EqualTo(_newDescription));
                Assert.That(book.IsDescriptionMachineTranslated, Is.False);
            });
        }

        [Test]
        public async Task UpdateBook_CheckValidation_Failure_Async()
        {
            await WithServicesAsync(async (serviceProvider, dbContext) =>
            {
                var book = await DbDataCreator.CreateBookAsync(dbContext);

                UpdateBookCommand updateBookCommand = new()
                {
                    Title = _newTitle,
                    Description = _newDescription
                };

                var updateBookCommandHandler = serviceProvider.GetRequiredService<IRequestHandler<UpdateBookCommand, ValidationResult>>();

                var validationResult = await updateBookCommandHandler.Handle(updateBookCommand, cancellationToken: default);

                dbContext.ClearChangeTracker();
                book = await dbContext.Books.FirstOrDefaultAsync(b => b.Id == book.Id);

                Assert.NotNull(book);
                Assert.That(book.Title, Is.EqualTo(DbConstants.BookTitle));
                Assert.That(book.Description, Is.EqualTo(DbConstants.BookDescription));

                var userIdEmptyError = validationResult.Errors.Find(v => v.ErrorMessage == ValidationMessageConstants.UserIdСannotBeEmpty);
                Assert.IsNotNull(userIdEmptyError);

                var bookIdEmptyError = validationResult.Errors.Find(v => v.ErrorMessage == ValidationMessageConstants.BookIdСannotBeEmpty);
                Assert.IsNotNull(bookIdEmptyError);
            });
        }
    }
}
