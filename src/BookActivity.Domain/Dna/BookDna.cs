using System;

namespace BookActivity.Domain.Dna;

public sealed record BookDna(int? Match, DnaTrait[] Traits, DnaFeedback Feedback, bool Completed,
    string[] SharedTraits, Guid ViewerId, string[] Groups, ReadingAxis[] Axes, string[] Formats, int? StyleMatch);
