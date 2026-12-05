using System.Text.Json;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Initialization;

internal sealed record SeedAuthor(Guid Id, string FirstName, string Surname);
