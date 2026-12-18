using System;

namespace BookActivity.Domain.Commands.Shelves;

public sealed record ShelfSummary(Guid Id, string Name, int Count, bool ContainsBook, bool IsPublic);
