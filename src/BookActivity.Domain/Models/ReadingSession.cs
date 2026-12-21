using System;

namespace BookActivity.Domain.Models;

public sealed class ReadingSession
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId
    {
        get; set;
    }

    public Guid ActiveBookId
    {
        get; set;
    }

    public int ReadingNumber
    {
        get; set;
    }

    public DateTime StartedAt
    {
        get; set;
    }

    public DateTime? RunningSince
    {
        get; set;
    }

    public DateTime? FinishedAt
    {
        get; set;
    }

    public int DurationSeconds
    {
        get; set;
    }

    public DateOnly? GoalDay
    {
        get; set;
    }

    public int? GoalSeconds
    {
        get; set;
    }

    public int? PageCount
    {
        get; set;
    }

    public double StartProgress
    {
        get; set;
    }

    public double? EndProgress
    {
        get; set;
    }

    public int Version { get; set; } = 1;

    public int ElapsedSeconds(DateTime now) =>
        DurationSeconds + (RunningSince is DateTime start ? Math.Max(0, (int)(now - start).TotalSeconds) : 0);

    internal void Stop(DateTime now)
    {
        DurationSeconds = ElapsedSeconds(now);
        RunningSince = null;
        Version++;
    }
}
