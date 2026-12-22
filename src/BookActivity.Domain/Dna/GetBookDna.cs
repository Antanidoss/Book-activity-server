using MediatR;
using System;

namespace BookActivity.Domain.Dna;

public sealed record GetBookDna(Guid UserId, Guid BookId, bool IncludeRatings) : IRequest<BookDna>;
