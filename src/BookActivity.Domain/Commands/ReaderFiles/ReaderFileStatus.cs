using System;
using System.IO;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderFiles;

public enum ReaderFileStatus
{
    Ok, Invalid, NotFound, Conflict, MissingShelf
}
