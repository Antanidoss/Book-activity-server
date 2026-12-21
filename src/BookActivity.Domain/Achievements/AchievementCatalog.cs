#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BookActivity.Domain.Achievements;

public static class AchievementCatalog
{
    public const string Finished = "finished";
    public const string Streak = "streak";
    public const string DailyGoal = "daily-goal";
    public const string Authors = "authors";
    public const string Categories = "categories";
    public const string Wanted = "wanted";
    public const string Following = "following";
    public const string Reviews = "reviews";
    public const string Posts = "posts";
    public const string Quotes = "quotes";
    public const string MentionedBooks = "mentioned-books";
    public const string Comments = "comments";
    public const string Replies = "replies";
    public const string Discussions = "discussions";
    public const string LikedPosts = "liked-posts";
    public const string LikedReviews = "liked-reviews";
    public const string LikedQuotes = "liked-quotes";
    public const string LikedComments = "liked-comments";

    private static readonly (string Metric, string[] CategoryTitles)[] Genres =
    [
        ("detective",
            ["Детективы", "Детектив", "Detective", "Detective fiction", "Mystery", "Mysteries", "Mystery fiction",
             "Detective and mystery fiction"]),
        ("fantasy", ["Фэнтези", "Фентези", "Fantasy", "Fantasy fiction"]),
        ("science-fiction", ["Научная фантастика", "Science fiction", "Sci-fi"]),
        ("adventure", ["Приключения", "Adventure", "Adventure fiction"]),
        ("dystopia", ["Антиутопии", "Антиутопия", "Dystopias", "Dystopia", "Dystopian fiction"]),
        ("horror", ["Ужасы", "Horror", "Horror fiction"]),
        ("thriller", ["Триллеры", "Триллер", "Thrillers", "Thriller", "Suspense fiction"]),
        ("romance", ["Любовные романы", "Любовный роман", "Romance", "Romance fiction"]),
        ("historical", ["Исторические романы", "Исторический роман", "Historical fiction", "Historical novels"]),
        ("classics", ["Классика", "Classics", "Classic literature"]),
        ("fairy-tales", ["Сказки", "Сказка", "Fairy tales", "Folktales"]),
        ("poetry", ["Поэзия", "Poetry", "Poems"]),
        ("plays", ["Пьесы", "Пьеса", "Plays", "Stage plays"]),
        ("memoirs", ["Биографии и мемуары", "Biography and memoir", "Biographies and memoirs", "Biography", "Memoirs"]),
        ("philosophy", ["Философия", "Philosophy"]),
        ("psychology", ["Психология", "Psychology"]),
        ("business", ["Бизнес", "Business"]),
        ("technology", ["Информационные технологии", "IT", "Information technology", "Computer science"]),
    ];

    private static readonly IReadOnlyDictionary<string, string> GenreByCategory = Genres
        .SelectMany(genre => genre.CategoryTitles.Select(title => (Title: title, genre.Metric)))
        .ToDictionary(category => category.Title, category => category.Metric, StringComparer.OrdinalIgnoreCase);

    internal static IReadOnlyList<AchievementRule> Streaks { get; } = Milestones(Streak, 3, 7, 30, 100, 365).ToArray();

    public static IReadOnlyList<AchievementRule> All
    {
        get;
    } = Array.AsReadOnly<AchievementRule>(
    [
        .. Milestones(Finished, 1, 3, 5, 10, 20, 50, 100, 200),
        .. Streaks,
        .. Milestones(DailyGoal, 7, 30, 100, 365),
        .. Milestones(Authors, 3, 5, 10, 20),
        .. Milestones(Categories, 3, 5, 10, 15),
        .. Milestones(Wanted, 1, 5, 10, 20, 50),
        .. Milestones(Following, 1, 5, 10),
        .. Milestones(Reviews, 1, 3, 5, 10, 20, 50, 100, 200),
        .. Milestones(Posts, 1, 3, 5, 10, 20, 50, 100, 200),
        .. Milestones(Quotes, 1, 3, 5, 10, 20, 50, 100, 200),
        .. Milestones(MentionedBooks, 1, 5),
        .. Milestones(Comments, 1, 3, 5, 10, 20, 50, 100, 200),
        .. Milestones(Replies, 1, 5, 10, 25),
        .. Milestones(Discussions, 3, 10, 25, 50),
        .. Milestones(LikedPosts, 1, 5, 10, 25, 50, 100),
        .. Milestones(LikedReviews, 1, 5, 10, 25),
        .. Milestones(LikedQuotes, 1, 5, 10),
        .. Milestones(LikedComments, 1, 5, 10),
        .. Genres.SelectMany(genre => Milestones(genre.Metric, 5))
    ]);

    public static string? GenreMetric(string? categoryTitle)
    {
        if (categoryTitle is null)
            return null;

        return GenreByCategory.TryGetValue(categoryTitle.Trim(), out var metric) ? metric : null;
    }

    private static IEnumerable<AchievementRule> Milestones(string metric, params int[] thresholds)
    {
        return thresholds.Select(threshold => new AchievementRule(
            metric + "-" + threshold.ToString(CultureInfo.InvariantCulture),
            metric,
            threshold));
    }
}
