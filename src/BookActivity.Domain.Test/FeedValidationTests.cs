using BookActivity.Domain.Commands.Feed;

namespace BookActivity.Domain.Test;

public class FeedValidationTests
{
    [TestCase(null, false)]
    [TestCase("", false)]
    [TestCase("[]", false)]
    [TestCase("[{\"text\":\" \"}]", false)]
    [TestCase("[{\"text\":\"hello\",\"bold\":true}]", true)]
    [TestCase("[{\"text\":\"hello\",\"bold\":\"yes\"}]", false)]
    [TestCase("[{\"text\":\"hello\",\"url\":\"https://example.com\"}]", false)]
    [TestCase("[{\"text\":\"Title\",\"heading\":true}]", true)]
    [TestCase("[{\"text\":\"Title\",\"heading\":\"yes\"}]", false)]
    [TestCase("invalid json", false)]
    public void PostContentPreservesValidation(string content, bool valid)
    {
        var result = new CreatePostValidation().Validate(new CreatePost(Guid.NewGuid(), content, null));

        Assert.That(result.IsValid, Is.EqualTo(valid));
    }

    [Test]
    public void PostContentRejectsOversizedDocumentsAndTooManyParts()
    {
        var validator = new CreatePostValidation();
        var oversized = "[{\"text\":\"" + new string('a', 30000) + "\"}]";
        var tooManyParts = "[" + string.Join(',', Enumerable.Repeat("{\"text\":\"x\"}", 201)) + "]";

        Assert.That(validator.Validate(new CreatePost(Guid.NewGuid(), oversized, null)).IsValid, Is.False);
        Assert.That(validator.Validate(new CreatePost(Guid.NewGuid(), tooManyParts, null)).IsValid, Is.False);
    }

    [Test]
    public void ViewsValidateCountAndItemTypes()
    {
        var validator = new MarkFeedViewsValidation();
        var id = Guid.NewGuid();

        Assert.That(validator.Validate(new MarkFeedViews(id, null)).IsValid, Is.False);
        Assert.That(validator.Validate(new MarkFeedViews(id, Array.Empty<ViewInput>())).IsValid, Is.True);
        Assert.That(validator.Validate(new MarkFeedViews(id, [new ViewInput("post", id), new ViewInput("quote", id), new ViewInput("review", id)])).IsValid, Is.True);
        Assert.That(validator.Validate(new MarkFeedViews(id, [null])).IsValid, Is.False);
        Assert.That(validator.Validate(new MarkFeedViews(id, [new ViewInput("post", Guid.Empty)])).IsValid, Is.False);
        Assert.That(validator.Validate(new MarkFeedViews(id, [new ViewInput("other", id)])).IsValid, Is.False);
        Assert.That(validator.Validate(new MarkFeedViews(id, Enumerable.Repeat(new ViewInput("post", id), 101).ToArray())).IsValid, Is.False);
    }
}
