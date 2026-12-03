using System;

namespace BookActivity.Domain.Models;

public sealed class ReaderNote
{
    public Guid Id
    {
        get; set;
    }
    public Guid ActiveBookId
    {
        get; set;
    }
    public ActiveBook ActiveBook
    {
        get; set;
    }
    public string Text
    {
        get; set;
    }
    public Guid? FileVersion
    {
        get; set;
    }
    public string Position
    {
        get; set;
    }
    public DateTime UpdatedAt
    {
        get; set;
    }
    public Guid Version { get; set; } = Guid.NewGuid();
}
