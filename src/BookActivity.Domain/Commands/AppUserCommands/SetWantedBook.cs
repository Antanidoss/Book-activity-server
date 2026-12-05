using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.AppUserCommands;

public sealed record SetWantedBook(Guid UserId, Guid BookId, bool Wanted) : IRequest<bool>;
