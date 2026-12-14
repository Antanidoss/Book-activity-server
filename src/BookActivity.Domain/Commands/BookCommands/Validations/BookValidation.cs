using BookActivity.Domain.Models;
using FluentValidation;
using System;

namespace BookActivity.Domain.Commands.BookCommands.Validations
{
    public abstract class BookValidation<T> : AbstractValidator<T> where T : BookCommand
    {
        protected void ValidationIsbn()
        {
            RuleFor(a => a.Isbn).Must(IsbnValidation.IsValid).WithMessage("Invalid ISBN.");
        }

        protected void ValidationTitle()
        {
            RuleFor(a => a.Title)
                .NotEmpty()
                .WithMessage(ValidationMessageConstants.TitleСannotBeEmpty)
                .WithErrorCode(BookCommand.InvalidTitleErrorCode.ToString())
                .MaximumLength(Book.MaxTitleLength)
                .WithErrorCode(BookCommand.InvalidTitleErrorCode.ToString());
        }

        protected void ValidationDescription()
        {
            RuleFor(a => a.Description)
                .NotEmpty()
                .WithMessage(ValidationMessageConstants.DescriptionСannotBeEmpty)
                .WithErrorCode(BookCommand.InvalidDescriptionErrorCode.ToString())
                .MaximumLength(Book.MaxDescriptionLength)
                .WithErrorCode(BookCommand.InvalidDescriptionErrorCode.ToString());
        }

        protected void ValidationAuthors()
        {
            RuleFor(a => a.AuthorIds)
                .NotEmpty()
                .NotNull()
                .WithMessage(ValidationMessageConstants.AuthorsСannotBeEmpty);
        }

        protected void ValidationCategories()
        {
            RuleFor(a => a.CategoryIds)
                .NotEmpty()
                .NotNull()
                .WithMessage(ValidationMessageConstants.CategoriesСannotBeEmpty);
        }

        protected void ValidationImageData()
        {
            RuleFor(a => a.ImageData)
                .NotEmpty()
                .NotNull()
                .WithMessage(ValidationMessageConstants.ImageСannotBeEmpty);
        }

        protected void ValidationBookId()
        {
            RuleFor(a => a.BookId)
                .NotEqual(Guid.Empty)
                .WithMessage(ValidationMessageConstants.BookIdСannotBeEmpty);
        }
    }
}
