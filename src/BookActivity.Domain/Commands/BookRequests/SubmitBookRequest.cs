using System;
using MediatR;

namespace BookActivity.Domain.Commands.BookRequests;

public sealed record SubmitBookRequest(Guid UserId, string Title, string Author, string Isbn) : IRequest<bool>;
