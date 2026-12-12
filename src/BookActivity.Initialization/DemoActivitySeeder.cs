using BookActivity.Domain.Achievements;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace BookActivity.Initialization;

public static class DemoActivitySeeder
{
    private static readonly string[] Reviews =
    {
            "История увлекла с первых страниц: герои получились живыми, а финал заставил вернуться к началу.",
            "Не всё в сюжете показалось убедительным, зато язык и атмосфера надолго остались в памяти.",
            "Читал медленно, часто останавливаясь на деталях. Это книга, которую хочется обсудить с друзьями.",
            "Начало далось непросто, но во второй половине персонажи раскрылись совершенно иначе.",
            "Любопытная идея и несколько сильных сцен, хотя мне не хватило глубины второстепенным героям.",
            "Книга оказалась теплее, чем я ожидал. Особенно понравилось, как автор говорит о выборе и ответственности.",
            "Динамичное чтение на несколько вечеров. Финал спорный, но именно поэтому о нём хочется поговорить.",
            "Возвращаюсь к этой истории второй раз и замечаю новые смыслы. Для меня это хороший знак.",
            "Красиво написано, но темп местами слишком неторопливый. Рекомендую тем, кто любит атмосферные истории.",
            "Мне понравились диалоги и неоднозначные решения героев. Не на все вопросы книга даёт готовый ответ."
        };
    private static readonly string[] Quotes =
    {
            "Иногда самый трудный разговор начинается с простого вопроса: как ты?",
            "У каждого пути есть начало, которое мы замечаем только оглянувшись назад.",
            "Тишина между словами тоже может многое рассказать.",
            "Мы запоминаем не дни целиком, а маленькие моменты, которые их изменили.",
            "Смелость не всегда громкая: иногда она просто помогает сделать следующий шаг.",
            "Старые истории меняются, когда мы перечитываем их другими людьми.",
            "Встречи становятся важными не сразу, а когда понимаешь, что они изменили.",
            "Дом — это место, где можно не объяснять каждую свою паузу.",
            "Даже короткий путь бывает долгим, если идти его в первый раз.",
            "Иногда достаточно остановиться, чтобы увидеть то, мимо чего проходил каждый день."
        };
    private static readonly string[] Posts =
    {
            "Начал читать «{0}». Первые главы заинтриговали — кто уже знаком с этой книгой?",
            "Дочитываю «{0}» и пытаюсь понять, кого из героев мне жаль больше всего. У вас тоже так бывает?",
            "Выделил вечер для «{0}». Люблю, когда книга заставляет замедлиться и подумать.",
            "Сегодня обсуждали «{0}» с друзьями и неожиданно разошлись во мнениях о финале.",
            "Вернулся к книге «{0}» спустя несколько лет. Интересно, как меняется восприятие при перечитывании.",
            "Кто читает «{0}» вместе со мной? Делитесь впечатлениями без спойлеров.",
            "После «{0}» ищу следующую книгу с похожей атмосферой. Буду рад рекомендациям.",
            "«{0}» напомнила мне, почему я люблю истории о сложном выборе. Что вы думаете об этой теме?",
            "План на выходные: чай, плед и ещё несколько глав «{0}».",
            "Закрыл «{0}» и пока не готов начинать следующую книгу. Нужно немного времени осмыслить прочитанное."
        };
    private static readonly string[] TechnicalReviews =
    {
            "Полезный материал с понятными примерами. Некоторые главы пришлось перечитать, чтобы связать детали воедино.",
            "Хороший справочник для практики: особенно помогли объяснения внутренних механизмов и типичных ошибок.",
            "Книга требует внимания и базового опыта, зато позволяет глубже понять, как работает платформа."
        };
    private static readonly string[] TechnicalQuotes =
    {
            "Разобраться в устройстве системы проще, когда проверяешь каждое предположение на небольшом примере.",
            "Понятный код помогает не только сегодня, но и тому, кто вернётся к нему через несколько месяцев.",
            "Прежде чем оптимизировать, стоит измерить, где приложение действительно тратит время."
        };
    private static readonly string[] TechnicalPosts =
    {
            "Читаю «{0}» и проверяю примеры на практике. Какие главы вам помогли больше всего?",
            "Вернулся к «{0}» как к справочнику. Интересно сравнить описание с текущей версией платформы.",
            "После нескольких глав «{0}» наконец разобрался в вопросе, который давно откладывал."
        };
    public static async Task AddDemoActivityAsync(BookActivityContext context)
    {
        var emails = new[]
        {
            "nastyaBookActivity@gmail.com", "nikitaBookActivity@gmail.com", "vladBookActivity@gmail.com",
            "evelinaBookActivity@gmail.com", "antonBookActivity@gmail.com", "jeckBookActivity@gmail.com",
            "tonyBookActivity@gmail.com", "andrewBookActivity@gmail.com", "milaBookActivity@gmail.com",
            "dmitryBookActivity@gmail.com", "olgaBookActivity@gmail.com", "maximBookActivity@gmail.com"
        };
        var users = await context.Users.Where(u => u.IsDemo && u.Email != null && emails.Contains(u.Email))
            .OrderBy(u => u.UserName).ToListAsync();
        var books = await context.Books.Include(b => b.BookCategories).ThenInclude(c => c.Category)
            .OrderBy(b => b.Title).Take(20).ToListAsync();
        if (users.Count == 0 || books.Count == 0)
            return;

        for (var i = 0; i < users.Count; i++)
        {
            var user = users[i];
            for (var k = 1; k <= Math.Min(users.Count - 1, 3); k++)
            {
                var nextUser = users[(i + k) % users.Count];
                if (!await context.Subscriptions.AnyAsync(s =>
                    s.UserIdWhoSubscribed == user.Id && s.SubscribedUserId == nextUser.Id))
                    context.Subscriptions.Add(new Subscription(user.Id, nextUser.Id));
            }

            for (var j = 0; j < Math.Min(books.Count, 8 + i % 5); j++)
            {
                var book = books[(i * 3 + j) % books.Count];
                var technical = book.BookCategories.Any(c => c.Category.Title == "IT");
                var reviews = technical ? TechnicalReviews : Reviews;
                var quotes = technical ? TechnicalQuotes : Quotes;
                var posts = technical ? TechnicalPosts : Posts;
                var date = DateTime.UtcNow.AddHours(-(i * books.Count + j) * 3);
                var active = await context.ActiveBooks.SingleOrDefaultAsync(b =>
                    b.BookId == book.Id && b.UserId == user.Id);
                if (active == null)
                {
                    active = new ActiveBook(book.Id, user.Id)
                    {
                        ReadingFraction = (30 + ((i * 31 + j * 19) % 271)) / 300.0,
                        TimeOfCreation = date
                    };
                    context.ActiveBooks.Add(active);
                }

                if (!await context.BookOpinions.AnyAsync(o => o.UserId == user.Id && o.BookId == book.Id))
                    context.BookOpinions.Add(new BookOpinion(
                        1 + ((i + j) % 5), reviews[(i * 7 + j) % reviews.Length], user.Id, book.Id)
                    {
                        TimeOfCreation = date
                    });
                var quote = "[Демо] " + quotes[(i * 7 + j) % quotes.Length];
                if (!await context.BookNotes.AnyAsync(n => n.ActiveBookId == active.Id && n.Note == quote))
                    context.BookNotes.Add(new BookNote(quote, active.Id)
                    {
                        IsQuote = true,
                        TimeOfCreation = date.AddMinutes(1)
                    });
                var text = string.Format(posts[(i * 7 + j) % posts.Length], book.Title);
                var content = JsonSerializer.Serialize(new[] { new { text } });
                if (!await context.Posts.AnyAsync(p =>
                    p.UserId == user.Id && p.Books.Any(b => b.BookId == book.Id) && p.Content == content))
                    context.Posts.Add(new Post
                    {
                        UserId = user.Id,
                        Books = new List<PostBook> { new() { BookId = book.Id } },
                        Title = $"О книге «{book.Title}»",
                        Preview = text,
                        Content = content,
                        TimeOfCreation = date.AddMinutes(2)
                    });
            }
        }

        await using var transaction = context.Database.CurrentTransaction == null
            ? await context.Database.BeginTransactionAsync() : null;
        await context.SaveChangesAsync();
        foreach (var user in users.OrderBy(u => u.Id))
            await AchievementAwards.ReconcileImportedUserAsync(context, user.Id);

        if (transaction != null)
            await transaction.CommitAsync();
    }

}
