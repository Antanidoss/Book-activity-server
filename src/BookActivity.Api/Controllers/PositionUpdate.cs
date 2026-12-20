using BookActivity.Domain.Commands.ReaderPosition;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

public sealed record PositionUpdate(Guid FileVersion, Guid PositionVersion, string Position, double Fraction,
    int? Page = null, Guid? SessionId = null);
