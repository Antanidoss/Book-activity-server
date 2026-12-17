using System;

namespace BookActivity.Domain.Commands.Shelves;

public sealed record ShelfLayout(ShelfSummary[] Shelves, string[] Order);
