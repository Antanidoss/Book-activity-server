using System;

namespace BookActivity.Domain.Dna;

public sealed record DnaBook(Guid Id, string Title, string Authors, string CoverUrl,
    int? OpenLibraryCoverId, float? Grade);
