using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Models;
using GreenDonut;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql;

internal sealed record GetUserSummaries(IReadOnlyList<Guid> Keys, Guid? ViewerId) : IRequest<IReadOnlyDictionary<Guid,
    UserSummary>>;
