namespace BookActivity.Domain.Commands.Stories;

public sealed class StorySlide(string title, string text, string image)
{
    public string Title { get; } = title ?? string.Empty;

    public string Text { get; } = text ?? string.Empty;

    public string Image { get; } = image;
}
