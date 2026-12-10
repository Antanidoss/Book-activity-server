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
    [TestCase("[{\"text\":\"Passage\",\"quote\":true,\"bold\":true}]", true)]
    [TestCase("[{\"text\":\"Passage\",\"quote\":\"yes\"}]", false)]
    [TestCase("""[{"list":"ordered","items":[[{"text":"First","bold":true}],[{"list":"bullet","items":[[{"text":"Second"}]]}]]}]""", true)]
    [TestCase("""[{"list":"number","items":[[{"text":"x"}]]}]""", false)]
    [TestCase("""[{"list":"bullet","items":[[]]}]""", false)]
    [TestCase("""[{"list":"bullet","items":[[{"text":" "}]]}]""", false)]
    [TestCase("""[{"list":"ordered","items":[[{"text":"x","url":"invalid"}]]}]""", false)]
    [TestCase("invalid json", false)]
    public void PostContentPreservesValidation(string content, bool valid)
    {
        var result = new CreatePostValidation().Validate(new CreatePost(Guid.NewGuid(), "Title", "Preview", content, null));

        Assert.That(result.IsValid, Is.EqualTo(valid));
    }

    [Test]
    public void PostContentRejectsOversizedDocumentsAndTooManyParts()
    {
        var validator = new CreatePostValidation();
        var oversized = "[{\"text\":\"" + new string('a', 30000) + "\"}]";
        var tooManyParts = "[" + string.Join(',', Enumerable.Repeat("{\"text\":\"x\"}", 201)) + "]";

        Assert.That(validator.Validate(new CreatePost(Guid.NewGuid(), "Title", "Preview", oversized, null)).IsValid, Is.False);
        var longList = """[{"list":"bullet","items":[""" + tooManyParts + "]}]";
        Assert.That(validator.Validate(new CreatePost(Guid.NewGuid(), "Title", null, longList)).IsValid, Is.False);
        Assert.That(validator.Validate(new CreatePost(Guid.NewGuid(), "Title", "Preview", tooManyParts, null)).IsValid, Is.False);
    }

    [Test]
    public void PostsRequireTitleAndValidCoverSelection()
    {
        var request = new CreatePost(Guid.NewGuid(), "Title", "Preview", """[{"text":"Body"}]""");
        var validator = new CreatePostValidation();
        var file = new Microsoft.AspNetCore.Http.FormFile(Stream.Null, 0, CreatePost.MaxImageBytes, "images", "book.jpg");
        Assert.That(validator.Validate(request).IsValid, Is.True);
        Assert.That(validator.Validate(request with
        {
            Title = " "
        }).IsValid, Is.False);
        Assert.That(validator.Validate(request with
        {
            Title = new string('a', 201)
        }).IsValid, Is.False);
        Assert.That(validator.Validate(request with
        {
            Preview = " "
        }).IsValid, Is.True);
        Assert.That(validator.Validate(request with
        {
            Preview = null
        }).IsValid, Is.True);
        Assert.That(validator.Validate(request with
        {
            Preview = new string('a', 501)
        }).IsValid, Is.False);
        var withImage = request with
        {
            Images = [file],
            Content = """[{"text":"Body"},{"imageIndex":0}]"""
        };
        Assert.That(validator.Validate(withImage).IsValid, Is.True);
        Assert.That(validator.Validate(withImage with
        {
            Images = Enumerable.Repeat<Microsoft.AspNetCore.Http.IFormFile>(file, CreatePost.MaxImages + 1).ToArray()
        }).IsValid, Is.False);
        var oversized = new Microsoft.AspNetCore.Http.FormFile(Stream.Null, 0, CreatePost.MaxImageBytes + 1, "images", "book.jpg");
        Assert.That(validator.Validate(withImage with
        {
            Images = [oversized]
        }).IsValid, Is.False);
    }

    [TestCase("", false)]
    [TestCase(",{\"imageIndex\":0}", true)]
    [TestCase(",{\"imageIndex\":0},{\"imageIndex\":0}", false)]
    [TestCase(",{\"imageIndex\":1}", false)]
    [TestCase(",{\"imageIndex\":-1}", false)]
    [TestCase(""",{"list":"bullet","items":[[{"imageIndex":0}]]}""", true)]
    [TestCase(""",{"imageIndex":0},{"list":"ordered","items":[[{"imageIndex":0}]]}""", false)]
    public void InlineImageReferencesMustMatchTheUploadedIllustrations(string blocks, bool valid)
    {
        var file = new Microsoft.AspNetCore.Http.FormFile(Stream.Null, 0, 1, "images", "photo.jpg");
        var content = "[{\"text\":\"Body\"}" + blocks + "]";
        var post = new CreatePost(Guid.NewGuid(), "Title", null, content, Images: [file], Cover: file);
        Assert.That(new CreatePostValidation().Validate(post).IsValid, Is.EqualTo(valid));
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
