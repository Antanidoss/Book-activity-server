using System;
using System.Globalization;

namespace BookActivity.Domain.Models;

public sealed record BookCover(byte[] Data, string ContentType, string Version)
{
    private const string BooksPath = "/api/books";
    public const string Route = BooksPath + "/{id:guid}/cover";

    public static string Url(Guid id, DateTime created, DateTime updated) =>
        $"{BooksPath}/{id}/cover?v={VersionOf(created, updated)}";

    public static string VersionOf(DateTime created, DateTime updated) =>
        ((updated == default ? created : updated).Ticks / 10).ToString(CultureInfo.InvariantCulture);
}
