using BookActivity.Domain.Commands.ReaderFiles;

namespace BookActivity.Domain.Commands.ReadingTimers;

public sealed record TimerResult(ReaderFileStatus Status, TimerSnapshot Session = null);
