using System.Text.Json;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Initialization;

internal sealed record SeedCategory(Guid Id, string Title);
