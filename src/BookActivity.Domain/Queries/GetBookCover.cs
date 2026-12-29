using System;
using BookActivity.Domain.Models;
using MediatR;

namespace BookActivity.Domain.Queries;

public sealed record GetBookCover(Guid Id, string ThumbnailVersion = null) : IRequest<BookCover>;
