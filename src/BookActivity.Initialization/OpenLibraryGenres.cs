namespace BookActivity.Initialization;

internal static class OpenLibraryGenres
{
    // Only explicit genre headings are safe to promote. Subjects also contain names, places and reading lists.
    private const string Fiction = "Художественная литература";
    private const string Plays = "Пьесы";
    private const string Classics = "Классика";
    private const string Memoirs = "Биографии и мемуары";
    private static readonly string[] MemoirHeadings = ["Memoir", "Memoirs", "Autobiography", "Autobiographies", "Personal memoirs", "Literary memoir"];

    private static readonly (string Title, string? Seed, string[] Subjects)[] Genres =
    [
        ("Фэнтези", "Fantasy", ["Fantasy fiction", "Fantasy stories", "Fiction, fantasy, general", "Paranormal fiction"]),
        ("Научная фантастика", null, ["Science fiction", "Science fiction stories", "Fiction, science fiction, general"]),
        ("Детективы", null, ["Detective and mystery fiction", "Detective and mystery stories", "Mystery fiction",
            "Crime & mystery fiction", "Fiction, mystery & detective, general"]),
        ("Приключения", null, ["Adventure fiction", "Adventure stories", "Action & Adventure", "Adventure and adventurers, fiction"]),
        ("Антиутопии", null, ["Dystopias", "Dystopian fiction", "Dystopian literature", "Fiction, dystopian"]),
        ("Ужасы", null, ["Horror fiction", "Horror tales", "Fiction, horror"]),
        ("Триллеры", null, ["Thrillers", "Thrillers (Fiction)", "Suspense fiction", "Suspense stories"]),
        ("Любовные романы", null, ["Romance", "Romance fiction", "Love & Romance", "Love stories", "Fiction, romance, general"]),
        ("Исторические романы", null, ["Historical fiction", "Historical novels", "Fiction, historical, general"]),
        (Classics, null, ["Classics", "Classic literature", "Fiction classics", "Fiction, classics"]),
        ("Сказки", null, ["Fairy tales", "Folk tales", "Folktales"]),
        ("Поэзия", null, ["Poems", "Poetry collections", "Collected poems"]),
        (Plays, null, ["Stage plays", "Drama texts, plays", "English drama (Tragedy)", "Playscripts"]),
        (Memoirs, null, ["Biography & autobiography", "Biographical works"]),
        ("Философия", "Philosophy", ["Philosophical fiction", "Buddhist philosophy"]),
        ("Психология", "Psychology", ["Applied psychology"]),
        ("Бизнес", "Business", ["Entrepreneurship", "Business management"]),
        ("Информационные технологии", "IT", ["Computer science", "Computer programming"]),
        (Fiction, "Artistic literature", ["Fiction", "Literary fiction", "Fiction, general"])
    ];

    internal static string? SeedTitle(string title) => Genres.FirstOrDefault(g => g.Title == title).Seed;

    internal static string[] Match(IEnumerable<string>? subjects)
    {
        if (subjects == null)
            return [];

        var tags = subjects.OfType<string>().Select(s => s.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (MemoirHeadings.Any(tags.Contains))
            return [Memoirs];

        var matches = Genres.Where(g => tags.Contains(g.Title) || (g.Seed != null && tags.Contains(g.Seed))
            || g.Subjects.Any(tags.Contains)).Select(g => g.Title).ToArray();
        if (matches.Contains(Plays))
            return matches.Contains(Classics) ? [Plays, Classics] : [Plays];

        return matches.Length > 1 ? matches.Where(title => title != Fiction).ToArray() : matches;
    }
}
