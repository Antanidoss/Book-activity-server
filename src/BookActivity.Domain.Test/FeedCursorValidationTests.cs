using BookActivity.Api.Controllers;
using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BookActivity.Domain.Test;

public class FeedCursorValidationTests
{
    [Test]
    public void PostsRequireMatchingUtcCursorFields()
    {
        var validator = new GetPostsValidation();
        var id = Guid.NewGuid();
        var now = DateTime.UtcNow;

        Assert.That(validator.Validate(new GetPosts(id)).IsValid, Is.True);
        Assert.That(validator.Validate(new GetPosts(id, now, id)).IsValid, Is.True);
        Assert.That(validator.Validate(new GetPosts(id, now)).IsValid, Is.False);
        Assert.That(validator.Validate(new GetPosts(id, null, id)).IsValid, Is.False);
        Assert.That(validator.Validate(new GetPosts(id, DateTime.SpecifyKind(now, DateTimeKind.Unspecified), id)).IsValid, Is.False);
    }

    [TestCase(0)]
    [TestCase(21)]
    public async Task PostsRejectInvalidPageSizesBeforeDispatch(int take)
    {
        var controller = new FeedController(null);
        var result = await controller.Posts(Guid.NewGuid(), null, null, default, take);

        Assert.That(result, Is.InstanceOf<BadRequestResult>());
    }

    [Test]
    public void GuestCursorRequiresUtcDateIdAndKnownType()
    {
        var validator = new GetGuestFeedValidation();
        var id = Guid.NewGuid();
        var now = DateTime.UtcNow;

        Assert.That(validator.Validate(new GetGuestFeed(null, null, null)).IsValid, Is.True);
        Assert.That(validator.Validate(new GetGuestFeed(null, null, "unused")).IsValid, Is.True);
        foreach (var type in new[] { "post", "quote", "review" })
            Assert.That(validator.Validate(new GetGuestFeed(now, id, type)).IsValid, Is.True);

        Assert.That(validator.Validate(new GetGuestFeed(now, null, "post")).IsValid, Is.False);
        Assert.That(validator.Validate(new GetGuestFeed(null, id, "post")).IsValid, Is.False);
        Assert.That(validator.Validate(new GetGuestFeed(now, id, "other")).IsValid, Is.False);
        Assert.That(validator.Validate(new GetGuestFeed(DateTime.SpecifyKind(now, DateTimeKind.Unspecified), id, "post")).IsValid, Is.False);
    }

    [Test]
    public async Task ControllerReturnsBadRequestForInvalidCursors()
    {
        var controller = new FeedController(null);
        var now = DateTime.UtcNow;

        Assert.That(await controller.Posts(Guid.NewGuid(), now, null, default), Is.InstanceOf<BadRequestResult>());
        Assert.That(await controller.Guest(now, Guid.NewGuid(), "other", default), Is.InstanceOf<BadRequestResult>());
    }

    [Test]
    public void ListRequiresSessionAndValidOptionalTimestamp()
    {
        var validator = new FeedListInputValidation();
        var session = Guid.NewGuid();
        var now = DateTime.UtcNow;

        Assert.That(validator.Validate(new FeedInput(false, null, session, null)).IsValid, Is.True);
        Assert.That(validator.Validate(new FeedInput(false, new ViewInput[200], session, now)).IsValid, Is.True);
        Assert.That(validator.Validate(new FeedInput(false, null, null, null)).IsValid, Is.False);
        Assert.That(validator.Validate(new FeedInput(false, null, Guid.Empty, null)).IsValid, Is.False);
        Assert.That(validator.Validate(new FeedInput(false, new ViewInput[201], session, null)).IsValid, Is.False);
        Assert.That(validator.Validate(new FeedInput(false, null, session, DateTime.SpecifyKind(now, DateTimeKind.Unspecified))).IsValid, Is.False);
        Assert.That(validator.Validate(new FeedInput(false, null, session, now.AddMinutes(2))).IsValid, Is.False);
    }

    [Test]
    public void HandlersRejectInvalidCursorsBeforeAccessingDatabase()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Mock.Of<IDbContext>());
        new Domain.ModuleConfiguration().ConfigureDI(services, null);
        using var provider = services.BuildServiceProvider();
        var posts = provider.GetRequiredService<IRequestHandler<GetPosts, IReadOnlyList<FeedItem>>>();
        var guest = provider.GetRequiredService<IRequestHandler<GetGuestFeed, IReadOnlyList<FeedItem>>>();

        Assert.ThrowsAsync<ValidationException>(() => posts.Handle(new GetPosts(Guid.NewGuid(), DateTime.UtcNow), default));
        Assert.ThrowsAsync<ValidationException>(() => guest.Handle(new GetGuestFeed(DateTime.UtcNow, null, "post"), default));
    }
}
