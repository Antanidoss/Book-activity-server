using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.Stories;

internal sealed class StoryHandler(IDbContext db, TimeProvider clock) :
    IRequestHandler<GetStories, StorySummary[]>,
    IRequestHandler<GetAdminStories, AdminStorySummary[]>,
    IRequestHandler<GetStory, StoryDetails>,
    IRequestHandler<SaveStory, ValidationResult>,
    IRequestHandler<RecordStoryEvent, ValidationResult>
{
    public Task<StorySummary[]> Handle(GetStories request, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;

        return db.Stories.Where(s => s.StartsAt <= now && (request.Archive || s.EndsAt > now))
            .OrderByDescending(s => s.StartsAt).ThenBy(s => s.Id)
            .Select(s => new StorySummary(s.Id, s.Title, s.Theme, s.StartsAt.Value, s.EndsAt.Value,
                request.UserId.HasValue && db.StoryReads.Any(r => r.StoryId == s.Id && r.UserId == request.UserId &&
                    r.Progress >= StoryProgress.Completed)))
            .ToArrayAsync(ct);
    }

    public Task<AdminStorySummary[]> Handle(GetAdminStories request, CancellationToken ct) =>
        db.Stories.OrderByDescending(s => s.StartsAt).ThenBy(s => s.Id)
            .Select(s => new AdminStorySummary(s.Id, s.Title, s.Theme, s.StartsAt, s.EndsAt, s.SlideCount,
                db.StoryReads.Count(r => r.StoryId == s.Id),
                db.StoryReads.Count(r => r.StoryId == s.Id && r.Progress >= StoryProgress.Completed),
                db.StoryReads.Count(r => r.StoryId == s.Id && r.Progress == StoryProgress.Clicked),
                s.Version))
            .ToArrayAsync(ct);

    public async Task<StoryDetails> Handle(GetStory request, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var story = await db.Stories.AsNoTracking().SingleOrDefaultAsync(s => s.Id == request.Id &&
            (request.Admin || (s.StartsAt <= now && (request.IncludeExpired || s.EndsAt > now))), ct);

        return story == null ? null : new StoryDetails(story.Id, story.Title, story.Theme, story.Target,
            story.StartsAt, story.EndsAt, JsonSerializer.Deserialize<StorySlide[]>(story.SlidesJson),
            request.Admin ? story.Version : null);
    }

    public async Task<ValidationResult> Handle(SaveStory command, CancellationToken ct)
    {
        var input = command.Input;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Serialize the version check even when two editors create the same client-generated ID.
        await db.AcquireLockAsync($"story:{command.Id}", ct);
        var story = await db.Stories.SingleOrDefaultAsync(s => s.Id == command.Id, ct);
        if ((story?.Version ?? 0) != input.Version)
        {
            return Error(ApiErrorCode.StoryConflict);
        }

        if (story == null)
        {
            story = new Story { Id = command.Id };
            db.Stories.Add(story);
        }

        story.Title = input.Title ?? string.Empty;
        story.Theme = input.Theme;
        story.Target = input.Target;
        story.StartsAt = input.StartsAt;
        story.EndsAt = input.EndsAt;
        story.SlidesJson = JsonSerializer.Serialize(input.Slides);
        story.SlideCount = input.Slides.Length;
        story.Version++;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return new ValidationResult();
    }

    public async Task<ValidationResult> Handle(RecordStoryEvent command, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var progress = command.Progress.Value;
        if (await db.RecordStoryReadAsync(command.Id, command.UserId, progress, now, ct) == 1)
        {
            return new ValidationResult();
        }

        if (progress == StoryProgress.Clicked &&
            await db.Stories.AnyAsync(s => s.Id == command.Id && s.StartsAt <= now && s.Target == 0, ct))
        {
            return Error(ApiErrorCode.InvalidStory);
        }

        return Error(ApiErrorCode.StoryNotFound);
    }

    private static ValidationResult Error(ApiErrorCode code) => new([
        new ValidationFailure(nameof(Story), code.ToString()) { ErrorCode = code.ToString() }
    ]);
}
