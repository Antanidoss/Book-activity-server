using BookActivity.Api.Controllers;
using BookActivity.Application.Models.Dto.Create;
using BookActivity.Application.Models.Dto.Update;
using BookActivity.Shared.Models;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;
using Moq;
using AutoMapper;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Commands.BookCommands.AddBook;
using BookActivity.Domain.Commands.BookOpinionCommads.AddBookOpinion;

namespace BookActivity.Domain.Test;

public class ControllerValidationTests
{
    [Test]
    public async Task InvalidBookIsReported()
    {
        var mediator = new Mock<IMediatorHandler>();
        mediator.Setup(s => s.SendCommandAsync(It.IsAny<AddBookCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ValidationResult(new[] { new ValidationFailure("Title", "Required") }));
        var mapper = new Mock<IMapper>();
        mapper.Setup(m => m.Map<AddBookCommand>(It.IsAny<CreateBookDto>())).Returns(new AddBookCommand());
        var task = new BookController(mediator.Object, mapper.Object).AddBookAsync(new CreateBookDto());
        await task;
        var result = task.GetType().GetProperty("Result")?.GetValue(task);
        Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
    }

    [Test]
    public async Task InvalidOpinionIsReported()
    {
        var mediator = new Mock<IMediatorHandler>();
        mediator.Setup(s => s.SendCommandAsync(It.IsAny<AddBookOpinionCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ValidationResult(new[] { new ValidationFailure("Grade", "Invalid") }));
        var task = new BookOpinionController(mediator.Object, new CurrentUser()).AddBookOpinionAsync(new AddBookOpinionDto());
        await task;
        var result = task.GetType().GetProperty("Result")?.GetValue(task);
        Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
    }
}
