using System;
using BookActivity.Domain.Models;
using MediatR;

namespace BookActivity.Domain.Commands.Shelves;

public sealed record GetPersonalCover(Guid UserId, Guid BookId, Guid Version) : IRequest<PersonalBookCover>;
