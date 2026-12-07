using System.Text.Json;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Initialization;

internal sealed record SeedBook(Guid Id, string Title, string Description, string Cover, Guid[] AuthorIds,
    Guid[] CategoryIds, string? Isbn = null);
