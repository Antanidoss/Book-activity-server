using System;
using System.Globalization;
using BookActivity.Domain.Cache;

namespace BookActivity.Domain.Models;

public sealed record BookCover(byte[] Data, string ContentType, string Version) : ICachedImages
{
    int ICachedImages.ImageBytes => Data.Length;

    private const string BooksPath = "/api/books";
    public const string Route = BooksPath + "/{id:guid}/cover";
    public const string ThumbnailRoute = Route + "-300-{version:long}.webp";

    public static string Url(Guid id, DateTime created, DateTime updated, string googleCoverIsbn = null)
    {
        var local = $"{BooksPath}/{id}/cover?v={VersionOf(created, updated)}";
        return googleCoverIsbn == null ? local : $"{local}&googleBooks={googleCoverIsbn}";
    }

    public static string VersionOf(DateTime created, DateTime updated) =>
        ((updated == default ? created : updated).Ticks / 10).ToString(CultureInfo.InvariantCulture);
}
