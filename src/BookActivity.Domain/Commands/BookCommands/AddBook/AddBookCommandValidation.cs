using BookActivity.Domain.Commands.BookCommands.Validations;
using BookActivity.Domain.Models;
using FluentValidation;

namespace BookActivity.Domain.Commands.BookCommands.AddBook
{
    public sealed class AddBookCommandValidation : BookValidation<AddBookCommand>
    {
        public AddBookCommandValidation()
        {
            ValidationIsbn();
            ValidationTitle();
            ValidationDescription();
            ValidationAuthors();
            ValidationCategories();
            ValidationImageData();
            RuleFor(b => b.Title).MaximumLength(Book.MaxTitleLength).Must(value => value?.Contains('\0') != true);
            RuleFor(b => b.Description).MaximumLength(Book.MaxDescriptionLength)
                .Must(value => value?.Contains('\0') != true);
        }
    }
}
