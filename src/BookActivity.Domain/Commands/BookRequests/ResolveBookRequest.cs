using System;
using BookActivity.Domain.Commands.BookCommands.AddBook;
using BookActivity.Shared.Models;
using MediatR;

namespace BookActivity.Domain.Commands.BookRequests;

public sealed record ResolveBookRequest(Guid RequestId, Guid? ExistingBookId, AddBookCommand NewBook)
    : IRequest<ApiErrorCode?>;
