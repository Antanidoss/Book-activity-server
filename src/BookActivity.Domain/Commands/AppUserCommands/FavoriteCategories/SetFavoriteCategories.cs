using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.AppUserCommands.FavoriteCategories;

public sealed record SetFavoriteCategories(Guid UserId, Guid[] CategoryIds) : IRequest<bool>;
