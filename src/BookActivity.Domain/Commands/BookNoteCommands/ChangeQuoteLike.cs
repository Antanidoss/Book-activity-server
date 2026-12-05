using System;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.BookNoteCommands;

public sealed class ChangeQuoteLike(Guid quoteId, Guid userId, bool add) : Command
{
    public Guid QuoteId { get; } = quoteId;
    public Guid UserId { get; } = userId;
    public bool Add { get; } = add;
}
