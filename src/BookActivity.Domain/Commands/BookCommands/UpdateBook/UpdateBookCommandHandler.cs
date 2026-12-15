using BookActivity.Domain.Events.BookEvents;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Domain.Specifications.BookSpecs;
using FluentValidation.Results;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.BookCommands.UpdateBook
{
    internal sealed class UpdateBookCommandHandler : CommandHandler,
        IRequestHandler<UpdateBookCommand, ValidationResult>
    {
        private readonly IDbContext _efContext;

        public UpdateBookCommandHandler(IDbContext efContext)
        {
            _efContext = efContext;
        }

        public async Task<ValidationResult> Handle(UpdateBookCommand request, CancellationToken cancellationToken)
        {
            if (!request.IsValid())
                return request.ValidationResult;

            BookByIdSpec bookByIdSpec = new(request.BookId);
            var book = await _efContext.Books.Include(b => b.BookAuthors).Include(b => b.BookCategories)
                .FirstOrDefaultAsync(bookByIdSpec, cancellationToken);

            if (book == null)
            {
                AddError("Book not found.");
                return ValidationResult;
            }

            var authorIds = request.AuthorIds?.Distinct().ToArray();
            var categoryIds = request.CategoryIds?.Distinct().ToArray();
            var relationshipValidation = new UpdateBookRelationshipsValidation();
            var authorsValidation = relationshipValidation.Validate(
                (authorIds, categoryIds), options => options.IncludeRuleSets("Authors"));
            if (!authorsValidation.IsValid)
                return authorsValidation;

            if (authorIds != null && await _efContext.Authors.CountAsync(
                a => authorIds.Contains(a.Id), cancellationToken) != authorIds.Length)
            {
                AddError("Select valid authors.", BookCommand.MissingSelectionErrorCode);
                return ValidationResult;
            }

            var categoriesValidation = relationshipValidation.Validate(
                (authorIds, categoryIds), options => options.IncludeRuleSets("Categories"));
            if (!categoriesValidation.IsValid)
                return categoriesValidation;

            if (categoryIds != null && await _efContext.Categories.CountAsync(
                c => categoryIds.Contains(c.Id), cancellationToken) != categoryIds.Length)
            {
                AddError("Select valid categories.", BookCommand.MissingSelectionErrorCode);
                return ValidationResult;
            }

            var changed = (authorIds != null && !book.BookAuthors.Select(a => a.AuthorId).ToHashSet().SetEquals(authorIds)) ||
                (categoryIds != null && !book.BookCategories.Select(c => c.CategoryId).ToHashSet().SetEquals(categoryIds)) ||
                (request.Title != null && request.Title != book.Title) ||
                (request.Description != null && request.Description != book.Description) ||
                (request.Isbn != null && (string.IsNullOrWhiteSpace(request.Isbn) ? null : request.Isbn.Trim()) != book.Isbn) ||
                (request.ImageData != null && request.ImageData.Any() &&
                    (book.OpenLibraryCoverId != null || book.ImageData == null || !request.ImageData.SequenceEqual(book.ImageData)));

            if (authorIds != null)
            {
                foreach (var author in book.BookAuthors.Where(a => !authorIds.Contains(a.AuthorId)).ToArray())
                    _efContext.Entry(author).State = EntityState.Deleted;
                foreach (var id in authorIds.Where(id => !book.BookAuthors.Any(a => a.AuthorId == id)))
                    _efContext.Entry(new BookAuthor(book.Id, id)).State = EntityState.Added;
            }

            if (categoryIds != null)
            {
                foreach (var category in book.BookCategories.Where(c => !categoryIds.Contains(c.CategoryId)).ToArray())
                    _efContext.Entry(category).State = EntityState.Deleted;
                foreach (var id in categoryIds.Where(id => !book.BookCategories.Any(c => c.CategoryId == id)))
                {
                    var category = new BookCategory(id) { BookId = book.Id };
                    _efContext.Entry(category).State = EntityState.Added;
                }
            }

            if (request.Isbn != null)
                book.Isbn = string.IsNullOrWhiteSpace(request.Isbn) ? null : request.Isbn.Trim();
            if (!string.IsNullOrEmpty(request.Title))
            {
                book.Title = request.Title;
            }

            if (!string.IsNullOrEmpty(request.Description))
            {
                if (request.Description != book.Description)
                {
                    book.IsDescriptionMachineTranslated = false;
                }

                book.Description = request.Description;
            }

            if (request.ImageData != null && request.ImageData.Any())
            {
                book.ImageData = request.ImageData;
                book.OpenLibraryCoverId = null;
            }

            if (changed)
                book.LastEditedByAdminId = request.UserId;

            book.AddDomainEvent(new UpdateBookEvent(book.Id, book.Title, book.Description, request.AuthorIds,
                request.UserId));

            return await Commit(_efContext, cancellationToken);
        }
    }
}

