using BookActivity.Domain.Commands.AuthorCommands.AddAuthor;
using BookActivity.Domain.Commands.ActiveBookCommands.AddActiveBook;
using BookActivity.Domain.Commands.BookOpinionCommads.AddBookOpinion;
using BookActivity.Domain.Commands.AppUserCommands.SubscribeAppUser;
using BookActivity.Domain.Commands;
using BookActivity.Domain.Commands.ActiveBookCommands;
using BookActivity.Domain.Commands.ActiveBookCommands.RemoveActiveBook;
using BookActivity.Domain.Commands.ActiveBookCommands.UpdateActiveBook;
using BookActivity.Domain.Commands.AppUserCommands.UnsubscribeAppUser;
using BookActivity.Domain.Commands.BookCommands.AddBook;
using BookActivity.Domain.Commands.BookCommands.RemoveBook;
using BookActivity.Domain.Commands.BookCommands.UpdateBook;
using BookActivity.Domain.Commands.BookNoteCommands;
using FluentValidation;
using FluentValidation.Results;
using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BookActivity.Domain.Test;

public class AuthorValidationPipelineTests
{
    [Test]
    public async Task InvalidAuthorReturnsExistingErrorWithoutInvokingHandler()
    {
        var handler = new Mock<IRequestHandler<AddAuthorCommand, ValidationResult>>();
        handler.Setup(h => h.Handle(It.IsAny<AddAuthorCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ValidationResult());
        using var provider = CreateProvider(handler.Object);

        var command = new AddAuthorCommand { FirstName = "", Surname = "Author" };
        var result = await provider.GetRequiredService<ISender>().Send(command);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Errors.Single().ErrorCode, Is.EqualTo("4004"));
        Assert.That(command.ValidationResult, Is.SameAs(result));
        handler.Verify(h => h.Handle(It.IsAny<AddAuthorCommand>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ValidAuthorReachesHandler()
    {
        var handler = new Mock<IRequestHandler<AddAuthorCommand, ValidationResult>>();
        handler.Setup(h => h.Handle(It.IsAny<AddAuthorCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ValidationResult());
        using var provider = CreateProvider(handler.Object);

        var result = await provider.GetRequiredService<ISender>().Send(new AddAuthorCommand { FirstName = "First", Surname = "Author" });

        Assert.That(result.IsValid, Is.True);
        handler.Verify(h => h.Handle(It.IsAny<AddAuthorCommand>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task InvalidActiveBookReturnsValidationErrorsWithoutInvokingHandler()
    {
        var handler = new Mock<IRequestHandler<AddActiveBookCommand, ValidationResult>>();
        handler.Setup(h => h.Handle(It.IsAny<AddActiveBookCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ValidationResult());
        using var provider = CreateProvider(handler.Object);
        var command = new AddActiveBookCommand();

        var result = await provider.GetRequiredService<ISender>().Send(command);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Errors.Select(error => error.PropertyName),
            Is.EqualTo(new AddActiveBookCommandValidation().Validate(command).Errors.Select(error => error.PropertyName)));
        handler.Verify(h => h.Handle(It.IsAny<AddActiveBookCommand>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task InvalidOpinionReturnsValidationErrorsWithoutInvokingHandler()
    {
        var handler = new Mock<IRequestHandler<AddBookOpinionCommand, ValidationResult>>();
        handler.Setup(h => h.Handle(It.IsAny<AddBookOpinionCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ValidationResult());
        using var provider = CreateProvider(handler.Object);
        var command = new AddBookOpinionCommand { Grade = float.NaN };

        var result = await provider.GetRequiredService<ISender>().Send(command);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Errors.Select(error => error.ErrorMessage),
            Is.EqualTo(new AddBookOpinionCommandValidation().Validate(command).Errors.Select(error => error.ErrorMessage)));
        handler.Verify(h => h.Handle(It.IsAny<AddBookOpinionCommand>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task InvalidSubscriptionDoesNotMutateCommandValidationResult()
    {
        var handler = new Mock<IRequestHandler<SubscribeAppUserCommand, ValidationResult>>();
        handler.Setup(h => h.Handle(It.IsAny<SubscribeAppUserCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ValidationResult());
        using var provider = CreateProvider(handler.Object);
        var command = new SubscribeAppUserCommand(Guid.Empty, Guid.NewGuid());
        var originalValidation = command.ValidationResult;

        var result = await provider.GetRequiredService<ISender>().Send(command);

        Assert.That(result.Errors.Single().ErrorMessage, Is.EqualTo("Choose another user to follow."));
        Assert.That(command.ValidationResult, Is.SameAs(originalValidation));
        handler.Verify(h => h.Handle(It.IsAny<SubscribeAppUserCommand>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public Task InvalidActiveBookUpdateUsesPipeline() =>
        AssertRejected<UpdateActiveBookCommand, UpdateActiveBookCommandValidate>(new());

    [Test]
    public Task InvalidActiveBookRemovalUsesPipeline() =>
        AssertRejected<RemoveActiveBookCommand, RemoveActiveBookCommandValidation>(new(Guid.Empty, Guid.NewGuid()));

    [Test]
    public Task InvalidBookCreationUsesPipeline() =>
        AssertRejected<AddBookCommand, AddBookCommandValidation>(new());

    [Test]
    public Task InvalidBookUpdateUsesPipeline() =>
        AssertRejected<UpdateBookCommand, UpdateBookCommandValidation>(new());

    [Test]
    public Task InvalidBookRemovalUsesPipeline() =>
        AssertRejected<RemoveBookCommand, RemoveBookCommandValidation>(new(Guid.Empty, Guid.Empty));

    [Test]
    public Task InvalidUnsubscriptionPreservesCommandResult() =>
        AssertRejected<UnsubscribeAppUserCommand, UnsubscribeAppUserCommandValidation>(
            new(Guid.Empty, Guid.NewGuid()), preserveCommandResult: true);

    [Test]
    public Task InvalidQuoteReactionPreservesCommandResult() =>
        AssertRejected<ChangeQuoteLike, ChangeQuoteLikeValidation>(
            new(Guid.Empty, Guid.NewGuid(), true), preserveCommandResult: true);

    private static async Task AssertRejected<TCommand, TValidator>(TCommand command, bool preserveCommandResult = false)
        where TCommand : Command
        where TValidator : IValidator<TCommand>, new()
    {
        var handler = new Mock<IRequestHandler<TCommand, ValidationResult>>();
        handler.Setup(h => h.Handle(It.IsAny<TCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ValidationResult());
        using var provider = CreateProvider(handler.Object);
        var originalValidation = command.ValidationResult;
        var expected = new TValidator().Validate(command);

        var result = await provider.GetRequiredService<ISender>().Send(command);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.Errors.Select(error => (error.PropertyName, error.ErrorMessage, error.ErrorCode)),
            Is.EqualTo(expected.Errors.Select(error => (error.PropertyName, error.ErrorMessage, error.ErrorCode))));
        Assert.That(command.ValidationResult, Is.SameAs(preserveCommandResult ? originalValidation : result));
        handler.Verify(h => h.Handle(It.IsAny<TCommand>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static ServiceProvider CreateProvider<TCommand>(IRequestHandler<TCommand, ValidationResult> handler)
        where TCommand : IRequest<ValidationResult>
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMediatR(config => config.RegisterServicesFromAssemblyContaining<AuthorValidationPipelineTests>());
        new ModuleConfiguration().ConfigureDI(services, new ConfigurationBuilder().Build());
        services.AddTransient(_ => handler);

        return services.BuildServiceProvider();
    }
}
