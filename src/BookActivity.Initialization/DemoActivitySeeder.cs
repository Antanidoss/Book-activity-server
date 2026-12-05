using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace BookActivity.Initialization;

public static class DemoActivitySeeder
{
        public static async Task AddDemoActivityAsync(BookActivityContext context)
        {
            var emails = new[] { "nastyaBookActivity@gmail.com", "nikitaBookActivity@gmail.com", "vladBookActivity@gmail.com", "evelinaBookActivity@gmail.com", "antonBookActivity@gmail.com", "jeckBookActivity@gmail.com", "tonyBookActivity@gmail.com", "andrewBookActivity@gmail.com" };
            var users = await context.Users.Where(u => u.IsDemo && u.Email != null && emails.Contains(u.Email)).OrderBy(u => u.UserName).ToListAsync();
            var books = await context.Books.OrderBy(b => b.Title).Take(20).ToListAsync();
            if (users.Count == 0 || books.Count == 0) return;

            for (var i = 0; i < users.Count; i++)
            {
                var user = users[i];
                var nextUser = users[(i + 1) % users.Count];
                if (nextUser.Id != user.Id && !await context.Subscriptions.AnyAsync(s => s.UserIdWhoSubscribed == user.Id && s.SubscribedUserId == nextUser.Id))
                    context.Subscriptions.Add(new Subscription(user.Id, nextUser.Id));
                for (var j = 0; j < Math.Min(books.Count, 5); j++)
                {
                    var book = books[(i * 3 + j) % books.Count];
                    var date = DateTime.UtcNow.AddHours(-(i * 5 + j));
                    var active = await context.ActiveBooks.SingleOrDefaultAsync(b => b.BookId == book.Id && b.UserId == user.Id);
                    if (active == null)
                    {
                        active = new ActiveBook(300, 100, book.Id, user.Id) { TimeOfCreation = date };
                        context.ActiveBooks.Add(active);
                    }
                    if (!await context.BookOpinions.AnyAsync(o => o.UserId == user.Id && o.BookId == book.Id))
                        context.BookOpinions.Add(new BookOpinion(3 + (j % 3), $"Интересная книга «{book.Title}». Рекомендую обсудить её после прочтения.", user.Id, book.Id) { TimeOfCreation = date });
                    var quote = $"Мысли о книге «{book.Title}»: некоторые истории остаются с нами надолго.";
                    if (!await context.BookNotes.AnyAsync(n => n.ActiveBookId == active.Id && n.Note == quote))
                        context.BookNotes.Add(new BookNote(quote, active.Id) { IsQuote = true, TimeOfCreation = date.AddMinutes(1) });
                    var content = JsonSerializer.Serialize(new[] { new { text = $"Читаю «{book.Title}» и делюсь впечатлениями. А что вы сейчас читаете?" } });
                    if (!await context.Posts.AnyAsync(p => p.UserId == user.Id && p.BookId == book.Id && p.Content == content))
                        context.Posts.Add(new Post { UserId = user.Id, BookId = book.Id, Content = content, TimeOfCreation = date.AddMinutes(2) });
                }
            }
            await context.SaveChangesAsync();
        }


}
