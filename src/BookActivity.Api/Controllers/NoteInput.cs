using BookActivity.Domain.Commands.ReaderNotes;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

public sealed record NoteInput(string Text, Guid? FileVersion, string Position, Guid? Version = null);
