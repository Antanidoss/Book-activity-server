using System;

namespace BookActivity.Domain.Commands.Feed;

public sealed record ViewInput(string Type, Guid Id);
