using System.Data;
using System.Text.RegularExpressions;
using BookActivity.Infrastructure.Data.EF;
using Hangfire;
using Hangfire.Storage;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api;

public sealed class AuthorNameBackfill(BookActivityContext db, IHttpClientFactory clients,
    IConfiguration configuration, JobStorage storage, IBackgroundJobClient jobs, ILogger<AuthorNameBackfill> logger, TimeProvider clock)
{
    private const string JobKey = "author-names-ru-v1";
    private const string Cursor = "cursor";
    private const string Done = "done";
    private const string JobId = "jobId";

    internal static void ScheduleOnce(JobStorage storage, IBackgroundJobClient client)
    {
        using var connection = storage.GetConnection();
        using var gate = connection.AcquireDistributedLock(JobKey, TimeSpan.FromSeconds(15));
        if (connection.GetAllEntriesFromHash(JobKey) is { Count: > 0 } state)
        {
            if (state.GetValueOrDefault(Cursor) != Done && state.TryGetValue(JobId, out var failed) &&
                connection.GetStateData(failed)?.Name == "Failed")
            {
                client.Requeue(failed, "Failed");
            }

            return;
        }

        var before = DateTime.UtcNow;
        var id = client.Enqueue<AuthorNameBackfill>(job => job.ExecuteAsync(before, CancellationToken.None));
        connection.SetRangeInHash(JobKey, new Dictionary<string, string> { [JobId] = id });
    }

    [DisableConcurrentExecution(60)]
    public async Task ExecuteAsync(DateTime before, CancellationToken ct)
    {
        using var connection = storage.GetConnection();
        var cursor = connection.GetAllEntriesFromHash(JobKey)?.GetValueOrDefault(Cursor);
        if (cursor == Done)
        {
            return;
        }

        try
        {
            await RunAsync(connection, before, cursor, ct);
        }
        catch (OpenLibraryRetryException ex)
        {
            var id = jobs.Schedule<AuthorNameBackfill>(job => job.ExecuteAsync(before, CancellationToken.None),
                new DateTimeOffset(ex.RetryAt));
            connection.SetRangeInHash(JobKey, new Dictionary<string, string> { [JobId] = id });
        }
    }

    private async Task RunAsync(IStorageConnection connection, DateTime before, string cursor, CancellationToken ct)
    {
        using var http = OpenLibrarySearch.CreateClient(clients, configuration);
        var search = new OpenLibrarySearch(http, clock);
        var last = cursor == null ? Guid.Empty : Guid.Parse(cursor);
        while (true)
        {
            var candidates = db.Authors.AsNoTracking()
                .Where(a => a.TimeOfCreation <= before && a.OriginalName == null && a.Id.CompareTo(last) > 0 &&
                    Regex.IsMatch(a.FirstName + a.Surname, "[a-zA-Z]") &&
                    !Regex.IsMatch(a.FirstName + a.Surname, "[А-Яа-яЁё]"))
                .Select(a => new
                {
                    a.Id,
                    a.OpenLibraryAuthorKey,
                    Name = a.FirstName + " " + a.Surname,
                    Titles = a.BookAuthors.Where(b => a.OpenLibraryAuthorKey == null)
                        .Select(b => b.Book.Title).ToArray()
                });
            var batch = await candidates.OrderBy(a => a.Id).Take(50).ToListAsync(ct);
            if (batch.Count == 0)
            {
                connection.SetRangeInHash(JobKey, new Dictionary<string, string> { [Cursor] = Done });
                return;
            }

            var expected = new Dictionary<string, string>();
            var targets = new Dictionary<Guid, string>();
            foreach (var author in batch)
            {
                var key = author.OpenLibraryAuthorKey ?? await search.FindAuthorAsync(author.Name, author.Titles, ct);
                if (key == null || !Regex.IsMatch(key, @"\A/authors/OL[0-9]+A\z"))
                {
                    continue;
                }

                expected[key] = author.Name;
                targets[author.Id] = key;
            }

            var names = new Dictionary<string, OpenLibraryAuthorName>();
            if (expected.Count > 0)
            {
                var labels = await search.RussianAuthorNamesAsync(expected.Keys.ToArray(), ct, expected);
                foreach (var (key, label) in labels)
                {
                    if (OpenLibraryAuthorName.Parse(expected[key], label) is { } name)
                    {
                        names.Add(key, name);
                    }
                }
            }

            db.ChangeTracker.Clear();
            await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
            {
                await db.AcquireLockAsync(OpenLibraryLease.LockName, ct);
                // A book or its author list may have changed during the external lookups.
                var ids = targets.Keys.ToArray();
                var current = await candidates.Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
                foreach (var author in batch)
                {
                    if (!current.TryGetValue(author.Id, out var row) ||
                        author.OpenLibraryAuthorKey != row.OpenLibraryAuthorKey ||
                        !author.Titles.Order().SequenceEqual(row.Titles.Order()))
                    {
                        targets.Remove(author.Id);
                    }
                }

                await OpenLibraryAuthorName.ApplyAsync(db, names, ct, targets);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }

            var updated = db.Authors.Local.Where(a => a.OriginalName != null).Select(a => a.Id).ToHashSet();
            foreach (var author in batch.Where(a => !updated.Contains(a.Id)))
            {
                logger.LogInformation("Author {AuthorId} needs manual name review", author.Id);
            }

            last = batch[^1].Id;
            connection.SetRangeInHash(JobKey, new Dictionary<string, string> { [Cursor] = last.ToString() });
        }
    }
}
