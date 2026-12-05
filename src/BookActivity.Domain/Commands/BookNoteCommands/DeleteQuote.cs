using System;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.BookNoteCommands;

public sealed class DeleteQuote(Guid quoteId, Guid userId) : Command
{
    public Guid QuoteId { get; } = quoteId;
    public Guid UserId { get; } = userId;
}
