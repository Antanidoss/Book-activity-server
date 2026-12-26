using System;
using BookActivity.Domain.Models;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public sealed class LibraryBook
{
    public Guid? Id
    {
        get; set;
    }

    public Book Book
    {
        get; set;
    }

    public bool HasFile
    {
        get; set;
    }

    public double ReadingFraction
    {
        get; set;
    }

    public int? PaperPageCount
    {
        get; set;
    }

    public DateTime TimeOfCreation
    {
        get; set;
    }

    public DateTime TimeOfUpdate
    {
        get; set;
    }
}
