using System;

namespace BookActivity.Domain.Models;

public sealed class ReaderFile
{
    public Guid? PublicEditionId
    {
        get; set;
    }

    public int? PageCount
    {
        get; set;
    }

    public int FarthestPageRead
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
    public Guid Version
    {
        get; set;
    }
    public string FileName
    {
        get; set;
    }
    public byte[] Content
    {
        get; set;
    }
    public string Position
    {
        get; set;
    }
    public Guid PositionVersion
    {
        get; set;
    }
}
