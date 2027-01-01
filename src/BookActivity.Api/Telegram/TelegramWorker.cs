using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Initialization;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api.Telegram;

[Queue(QueueName)]
[DisableConcurrentExecution(30)]
public sealed class TelegramWorker(IDbContext db, TelegramBot bot, JobStorage storage, TimeProvider clock)
{
    internal const string QueueName = "telegram";

    internal static void Schedule(IRecurringJobManager jobs, TelegramBot bot)
    {
        const string notifications = "telegram-notifications";
        const string reminders = "telegram-reminders";
        const string weekly = "telegram-weekly";
        const string channel = "telegram-channel";
        if (bot != null)
        {
            jobs.AddOrUpdate<TelegramWorker>(notifications, job => job.NotificationsAsync(CancellationToken.None),
                Cron.Minutely());
            jobs.AddOrUpdate<TelegramWorker>(reminders, job => job.RemindersAsync(CancellationToken.None),
                Cron.Daily(17));
            jobs.AddOrUpdate<TelegramWorker>(weekly, job => job.WeeklyAsync(CancellationToken.None),
                Cron.Weekly(DayOfWeek.Monday, 9));
        }
        else
        {
            jobs.RemoveIfExists(notifications);
            jobs.RemoveIfExists(reminders);
            jobs.RemoveIfExists(weekly);
        }

        if (bot?.PublishToChannel == true)
        {
            jobs.AddOrUpdate<TelegramWorker>(channel, job => job.ChannelAsync(CancellationToken.None),
                Cron.Daily(10));
        }
        else
        {
            jobs.RemoveIfExists(channel);
        }
    }

    private async IAsyncEnumerable<(Guid User, long Chat)> RecipientsAsync(IQueryable<TelegramPreferences> eligible,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var users = await eligible.Select(p => p.UserId).ToListAsync(ct);
        foreach (var user in users)
        {
            // Recheck consent and the current linked identity just before delivery, including during long jobs.
            var keys = await (from p in eligible
                              join login in db.UserLogins on p.UserId equals login.UserId
                              where p.UserId == user && login.LoginProvider == "Telegram"
                              select login.ProviderKey).Take(2).ToListAsync(ct);
            if (keys.Count == 1 && long.TryParse(keys[0], NumberStyles.None, CultureInfo.InvariantCulture,
                out var chat) && chat > 0)
            {
                yield return (user, chat);
            }
        }
    }

    [AutomaticRetry(Attempts = 0)]
    public async Task NotificationsAsync(CancellationToken ct)
    {
        var pending = from p in db.TelegramPreferences
                      join n in db.Notifications on p.UserId equals n.ToUserId
                      where p.Notifications && n.FromUserId != null && n.TimeOfCreation >= p.NotificationsSinceUtc &&
                          (p.LastNotificationUtc == null || n.TimeOfCreation > p.LastNotificationUtc)
                      select n;
        var eligible = db.TelegramPreferences.Where(p => pending.Any(n => n.ToUserId == p.UserId));
        await foreach (var (user, chat) in RecipientsAsync(eligible, ct))
        {
            var notices = pending.Where(n => n.ToUserId == user);
            var last = await notices.OrderByDescending(n => n.TimeOfCreation)
                .Select(n => new { n.Description, n.FromUserId, n.TimeOfCreation, Count = notices.Count() })
                .FirstOrDefaultAsync(ct);
            if (last == null)
            {
                continue;
            }

            // One delivery per reader per poll also covers events with identical timestamps.
            var (text, target) = last.Count == 1
                ? Describe(last.Description ?? string.Empty, last.FromUserId.Value)
                : ($"Новых уведомлений в Book Activity: {last.Count}.", TelegramBot.Feed);
            if (await bot.NotifyAsync(chat, text, target, ct))
            {
                await eligible.Where(p => p.UserId == user && p.NotificationsSinceUtc <= last.TimeOfCreation)
                    .ExecuteUpdateAsync(set => set.SetProperty(p => p.LastNotificationUtc, last.TimeOfCreation), ct);
            }
        }
    }

    private static (string Text, string Target) Describe(string description, Guid actor)
    {
        const string social = "social:";
        const string active = " has made the book id \"";
        if (description.EndsWith(" has subscribed to you", StringComparison.Ordinal))
        {
            return ("На вас подписался новый читатель.", $"profile_{actor}");
        }

        var start = description.LastIndexOf(active, StringComparison.Ordinal);
        if (start >= 0 && Guid.TryParse(description[(start + active.Length)..].Split('"')[0], out var book))
        {
            return ("Читатель из ваших подписок начал новую книгу.", $"book_{book}");
        }

        if (description.StartsWith(social, StringComparison.Ordinal))
        {
            try
            {
                using var data = JsonDocument.Parse(description[social.Length..]);
                var root = data.RootElement;
                var text = root.GetProperty("kind").GetString() switch
                {
                    "postLike" => "Ваш пост понравился читателю.",
                    "commentLike" => "Ваш комментарий понравился читателю.",
                    "quoteLike" => "Ваша цитата понравилась читателю.",
                    "postComment" => "Ваш пост прокомментировали.",
                    "reply" => "Вам ответили на комментарий.",
                    _ => null
                };
                if (text != null)
                {
                    var target = root.TryGetProperty("postId", out var post) &&
                        post.ValueKind == JsonValueKind.String && post.TryGetGuid(out var id)
                        ? $"post_{id}" : $"profile_{actor}";
                    return (text, target);
                }
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                // Never forward raw or legacy notification text.
            }
        }

        return ("У вас новое уведомление в Book Activity.", TelegramBot.Feed);
    }

    [AutomaticRetry(Attempts = 2)]
    public async Task RemindersAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var eligible = db.TelegramPreferences.Where(p => p.Reminders &&
            (p.LastReminderUtc == null || p.LastReminderUtc < now.Date));
        await foreach (var (user, chat) in RecipientsAsync(eligible, ct))
        {
            if (!await bot.NotifyAsync(chat, "Время для чтения! Откройте книгу и отметьте прогресс.", "reading", ct))
            {
                throw new InvalidOperationException("Telegram reminder delivery failed.");
            }

            await eligible.Where(p => p.UserId == user)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.LastReminderUtc, now), ct);
        }
    }

    [AutomaticRetry(Attempts = 2)]
    public async Task WeeklyAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var monday = now.Date.AddDays(-(((int)now.DayOfWeek + 6) % 7));
        var since = monday.AddDays(-7);
        var eligible = db.TelegramPreferences.Where(p => p.Weekly &&
            (p.LastWeeklyUtc == null || p.LastWeeklyUtc < monday));
        await foreach (var (user, chat) in RecipientsAsync(eligible, ct))
        {
            var events = await db.ReadingEvents
                .Where(e => e.UserId == user && e.Timestamp >= since && e.Timestamp < monday && e.ProgressDelta > 0)
                .Select(e => new { e.Timestamp, e.BookId, e.Pages }).ToListAsync(ct);
            var days = events.Select(e => e.Timestamp.Date).Distinct().Count();
            var books = events.Select(e => e.BookId).Distinct().Count();
            var text = $"Итоги за {since:dd.MM} – {monday.AddDays(-1):dd.MM}\nДней чтения: {days}\nКниг: {books}";
            if (events.Any(e => e.Pages.HasValue))
            {
                text += $"\nСтраниц: {events.Sum(e => (long?)e.Pages)}";
            }

            if (!await bot.NotifyAsync(chat, text, $"profile_{user}", ct))
            {
                throw new InvalidOperationException("Telegram weekly delivery failed.");
            }

            await eligible.Where(p => p.UserId == user)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.LastWeeklyUtc, now), ct);
        }
    }

    private readonly record struct Publication(DateOnly Date, Guid BookId, Guid[] Genres);

    [AutomaticRetry(Attempts = 0)]
    public async Task ChannelAsync(CancellationToken ct)
    {
        if (!bot.PublishToChannel)
        {
            return;
        }

        const string key = "telegram-book-of-day";
        const string published = "published";
        const string historyKey = "history";
        using var connection = storage.GetConnection();
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var date = today.ToString("O", CultureInfo.InvariantCulture);
        var state = connection.GetAllEntriesFromHash(key);
        if (state?.GetValueOrDefault(published) == date)
        {
            return;
        }

        var history = JsonSerializer.Deserialize<List<Publication>>(state?.GetValueOrDefault(historyKey) ?? "[]");
        history.RemoveAll(p => p.Date < today.AddDays(-30));
        var recentBooks = history.Select(p => p.BookId).ToArray();
        var recentGenres = history.Where(p => p.Date >= today.AddDays(-3))
            .SelectMany(p => p.Genres).Distinct().ToArray();

        var ratings = db.BookOpinions.GroupBy(o => o.BookId)
            .Select(g => new { BookId = g.Key, Average = g.Average(o => o.Grade) });
        var readers = db.ActiveBooks.GroupBy(a => a.BookId)
            .Select(g => new { BookId = g.Key, Count = g.Select(a => a.UserId).Distinct().Count() });
        var book = await db.Books
            .LeftJoin(ratings, b => b.Id, r => r.BookId, (b, r) => new { Book = b, Rating = (float?)r.Average })
            .LeftJoin(readers, b => b.Book.Id, r => r.BookId,
                (b, r) => new { b.Book, b.Rating, Readers = (int?)r.Count ?? 0 })
            // Unpublished books come first (-1), followed by the least recently published.
            .OrderBy(b => Array.IndexOf(recentBooks, b.Book.Id))
            .ThenByDescending(b => b.Rating ?? -1)
            .ThenByDescending(b => b.Readers)
            .ThenByDescending(b => b.Book.Description.Trim().Length >= 80)
            .ThenByDescending(b => b.Book.BookCategories.Any() &&
                !b.Book.BookCategories.Any(c => recentGenres.Contains(c.CategoryId)))
            .ThenBy(b => b.Book.Title)
            .ThenBy(b => b.Book.Id)
            .Select(b => new
            {
                b.Book.Id,
                b.Book.Title,
                b.Book.Description,
                b.Rating,
                Authors = b.Book.BookAuthors.OrderBy(a => a.AuthorId)
                    .Select(a => (a.Author.FirstName + " " + a.Author.Surname).Trim()).Take(3).ToArray(),
                Genres = b.Book.BookCategories.OrderBy(c => c.Category.Title)
                    .Select(c => new { c.CategoryId, c.Category.Title }).ToArray()
            }).FirstOrDefaultAsync(ct);
        if (book == null)
        {
            return;
        }

        var lines = new List<string> { "📚 Книга дня", "", $"«{book.Title}»" };
        if (book.Authors.Length > 0)
        {
            lines.Add(string.Join(", ", book.Authors));
        }

        if (book.Genres.Length > 0)
        {
            lines.Add(string.Join(" · ", book.Genres.Take(3).Select(g => g.Title)));
        }

        if (book.Rating is float rating)
        {
            lines.Add($"⭐ {rating.ToString("0.0", CultureInfo.GetCultureInfo("ru-RU"))} / 5");
        }

        var description = book.Description.Trim();
        if (description.Length > 0 && !OpenLibraryCatalogImporter.IsMissingDescription(description))
        {
            lines.Add("");
            lines.Add(Excerpt(description));
        }

        var text = string.Join('\n', lines);
        if (!await bot.PublishAsync(text, book.Id, ct))
        {
            throw new InvalidOperationException("Telegram channel delivery failed.");
        }

        history.RemoveAll(p => p.BookId == book.Id);
        history.Add(new Publication(today, book.Id, book.Genres.Select(g => g.CategoryId).ToArray()));
        connection.SetRangeInHash(key, new Dictionary<string, string>
        {
            [published] = date,
            [historyKey] = JsonSerializer.Serialize(history)
        });
    }

    private static string Excerpt(string description)
    {
        const int limit = 360;
        var text = string.Join(' ', description.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length <= limit)
        {
            return text;
        }

        const int cut = limit - 1;
        var end = text.LastIndexOf(' ', cut);
        if (end < 0)
        {
            end = char.IsLowSurrogate(text[cut]) ? cut - 1 : cut;
        }

        return text[..end] + "…";
    }
}
