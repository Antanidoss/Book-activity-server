using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Infrastructure.Data.EF;
using GreenDonut;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql;

internal sealed record GetBookSummaries(IReadOnlyList<BookSummaryKey> Keys)
    : IRequest<IReadOnlyDictionary<BookSummaryKey, BookSummary>>;
