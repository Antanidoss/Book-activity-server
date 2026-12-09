namespace BookActivity.Initialization;

internal static class OpenLibraryGenres
{
    // Only explicit genre headings are safe to promote. Subjects also contain names, places and reading lists.
    private static readonly Dictionary<string, string[]> Headings = new()
    {
        ["Фэнтези"] = ["Fantasy", "Fantasy fiction", "Fantasy stories", "Fiction, fantasy, general"],
        ["Научная фантастика"] = ["Science fiction", "Science fiction stories", "Fiction, science fiction, general"],
        ["Детективы"] = ["Detective and mystery fiction", "Detective and mystery stories", "Mystery fiction",
            "Crime & mystery fiction", "Fiction, mystery & detective, general"],
        ["Приключения"] = ["Adventure fiction", "Adventure stories", "Action & Adventure", "Adventure and adventurers, fiction"],
        ["Антиутопии"] = ["Dystopias", "Dystopian fiction", "Dystopian literature", "Fiction, dystopian"],
        ["Ужасы"] = ["Horror", "Horror fiction", "Horror tales", "Fiction, horror"],
        ["Триллеры"] = ["Thrillers", "Thrillers (Fiction)", "Suspense fiction", "Suspense stories"],
        ["Любовные романы"] = ["Romance fiction", "Love stories", "Fiction, romance, general"],
        ["Исторические романы"] = ["Historical fiction", "Historical novels", "Fiction, historical, general"],
        ["Классика"] = ["Classics", "Classic literature", "Fiction classics", "Fiction, classics"],
        ["Сказки"] = ["Fairy tales", "Folk tales", "Folktales"],
        ["Поэзия"] = ["Poetry", "Poems", "Poetry collections"],
        ["Пьесы"] = ["Drama", "Plays", "Theater plays"],
        ["Биографии и мемуары"] = ["Autobiography", "Biography", "Biographies", "Memoirs", "Autobiographies"],
        ["Философия"] = ["Philosophy", "Philosophical fiction", "Buddhist philosophy"],
        ["Психология"] = ["Psychology", "Applied psychology"],
        ["Бизнес"] = ["Business", "Entrepreneurship", "Business management"],
        ["Информационные технологии"] = ["IT", "Computer science", "Computer programming"]
    };

    private const string Fiction = "Художественная литература";
    private static readonly string[] FictionHeadings = [Fiction, "Fiction", "Literary fiction", "Fiction, general", "Artistic literature"];

    internal static string[] Match(IEnumerable<string>? subjects)
    {
        if (subjects == null)
            return [];

        var tags = subjects.OfType<string>().Select(s => s.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var genres = Headings.Where(h => tags.Contains(h.Key) || h.Value.Any(tags.Contains)).Select(h => h.Key).ToArray();
        return genres.Length == 0 && FictionHeadings.Any(tags.Contains) ? [Fiction] : genres;
    }

    internal static string? SeedTitle(string title) => title switch
    {
        Fiction => "Artistic literature",
        "Фэнтези" => "Fantasy",
        "Философия" => "Philosophy",
        "Психология" => "Psychology",
        "Бизнес" => "Business",
        "Информационные технологии" => "IT",
        _ => null
    };
}
