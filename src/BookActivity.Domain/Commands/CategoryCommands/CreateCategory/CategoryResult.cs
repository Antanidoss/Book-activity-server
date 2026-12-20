using System;

namespace BookActivity.Domain.Commands.CategoryCommands.CreateCategory;

public sealed record CategoryResult(Guid Id, string Title);
