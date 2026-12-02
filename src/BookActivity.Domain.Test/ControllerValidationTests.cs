using BookActivity.Api.Controllers;
using BookActivity.Application.Interfaces.Services;
using BookActivity.Application.Models.Dto.Create;
using BookActivity.Application.Models.Dto.Update;
using BookActivity.Shared.Models;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace BookActivity.Domain.Test;

public class ControllerValidationTests
{
    [Test]
    public async Task InvalidBookIsReported()
    {
        var service = new Mock<IBookService>();
        service.Setup(s => s.AddActiveBookAsync(It.IsAny<CreateBookDto>())).ReturnsAsync(new ValidationResult(new[] { new ValidationFailure("Title", "Required") }));
        var task = new BookController(service.Object).AddBookAsync(new CreateBookDto());
        await task;
        var result = task.GetType().GetProperty("Result")?.GetValue(task);
        Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
    }

    [Test]
    public async Task InvalidOpinionIsReported()
    {
        var service = new Mock<IBookOpinionService>();
        service.Setup(s => s.AddBookOpinionAsync(It.IsAny<AddBookOpinionDto>())).ReturnsAsync(new ValidationResult(new[] { new ValidationFailure("Grade", "Invalid") }));
        var task = new BookOpinionController(service.Object, new CurrentUser()).AddBookOpinionAsync(new AddBookOpinionDto());
        await task;
        var result = task.GetType().GetProperty("Result")?.GetValue(task);
        Assert.That(result, Is.InstanceOf<BadRequestObjectResult>());
    }
}
