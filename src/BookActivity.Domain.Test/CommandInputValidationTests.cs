using BookActivity.Domain.Commands.AppUserCommands;
using BookActivity.Domain.Commands.AppUserCommands.SubscribeAppUser;
using BookActivity.Domain.Commands.AppUserCommands.UnsubscribeAppUser;
using BookActivity.Domain.Commands.BookNoteCommands;

namespace BookActivity.Domain.Test;

public class CommandInputValidationTests
{
    [Test]
    public void FollowRequiresDistinctNonemptyUsers()
    {
        var user = Guid.NewGuid();
        var validator = new SubscribeAppUserCommandValidation();

        Assert.That(validator.Validate(new SubscribeAppUserCommand(user, user)).Errors.Single().ErrorMessage, Is.EqualTo("Choose another user to follow."));
        Assert.That(validator.Validate(new SubscribeAppUserCommand(Guid.Empty, user)).IsValid, Is.False);
        Assert.That(validator.Validate(new SubscribeAppUserCommand(Guid.NewGuid(), user)).IsValid, Is.True);
    }

    [Test]
    public void UnfollowRequiresBothUsers()
    {
        var validator = new UnsubscribeAppUserCommandValidation();

        Assert.That(validator.Validate(new UnsubscribeAppUserCommand(Guid.Empty, Guid.NewGuid())).Errors.Single().ErrorMessage, Is.EqualTo("User IDs are required."));
        Assert.That(validator.Validate(new UnsubscribeAppUserCommand(Guid.NewGuid(), Guid.NewGuid())).IsValid, Is.True);
    }

    [Test]
    public void WantedBookRequiresBothIds()
    {
        var validator = new SetWantedBookValidation();

        Assert.That(validator.Validate(new SetWantedBook(Guid.Empty, Guid.NewGuid(), true)).IsValid, Is.False);
        Assert.That(validator.Validate(new SetWantedBook(Guid.NewGuid(), Guid.Empty, true)).IsValid, Is.False);
        Assert.That(validator.Validate(new SetWantedBook(Guid.NewGuid(), Guid.NewGuid(), true)).IsValid, Is.True);
    }

    [Test]
    public void QuoteReactionRequiresBothIds()
    {
        var validator = new ChangeQuoteLikeValidation();

        Assert.That(validator.Validate(new ChangeQuoteLike(Guid.Empty, Guid.NewGuid(), true)).Errors.Single().ErrorMessage, Is.EqualTo("Quote and user are required."));
        Assert.That(validator.Validate(new ChangeQuoteLike(Guid.NewGuid(), Guid.Empty, true)).IsValid, Is.False);
        Assert.That(validator.Validate(new ChangeQuoteLike(Guid.NewGuid(), Guid.NewGuid(), true)).IsValid, Is.True);
    }
}
