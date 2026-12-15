using System;
using System.Linq;
using BookActivity.Domain.Events.BookEvents;
using BookActivity.Domain.Models;

namespace BookActivity.Domain.Commands.BookCommands.AddBook
{
    public sealed class AddBookCommand : BookCommand
    {
        public AddBookCommand()
        {
        }
        public AddBookCommand(string title, string description, Guid[] authorIds, Guid[] categoryIds, byte[] imageData)
        {
            Title = title;
            Description = description;
            AuthorIds = authorIds;
            CategoryIds = categoryIds;
            ImageData = imageData;
        }

        internal Book CreateBook()
        {
            var authorIds = AuthorIds.Distinct().ToArray();
            var authors = authorIds.Select(id => new BookAuthor(id));
            var categories = CategoryIds.Distinct().Select(id => new BookCategory(id)).ToArray();
            var book = new Book(Title, Description, ImageData, authors, categories)
            {
                Isbn = string.IsNullOrWhiteSpace(Isbn) ? null : Isbn.Trim()
            };
            book.AddDomainEvent(new AddBookEvent(book.Id, book.Title, book.Description, authorIds));
            return book;
        }

        public override bool IsValid()
        {
            ValidationResult = new AddBookCommandValidation().Validate(this);

            return ValidationResult.IsValid;
        }
    }
}