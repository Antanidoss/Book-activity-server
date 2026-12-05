using System;
using System.Collections.Generic;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record ViewInput(string Type, Guid Id);
