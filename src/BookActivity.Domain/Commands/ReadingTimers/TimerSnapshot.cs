using System;

namespace BookActivity.Domain.Commands.ReadingTimers;

public sealed record TimerSnapshot(
    Guid Id,
    int Version,
    Guid ActiveBookId,
    string Title,
    int ElapsedSeconds,
    bool Paused,
    double StartProgress,
    double Progress,
    int? PaperPageCount,
    DateTime BookUpdatedAt);
