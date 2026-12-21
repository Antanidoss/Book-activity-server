using System;

namespace BookActivity.Domain.Dna;

public sealed record DnaBook(Guid Id, string Title, string Authors, string ImageDataBase64,
    int? OpenLibraryCoverId, float? Grade, int? Match);
