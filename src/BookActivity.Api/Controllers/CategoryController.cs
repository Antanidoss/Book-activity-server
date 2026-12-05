using BookActivity.Domain.Commands.CategoryCommands.CreateCategory;
using BookActivity.Shared.Constants;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

[Route("category")]
[Authorize(Roles = RoleNamesConstants.Admin)]
public sealed class CategoryController(ISender mediator) : ControllerBase
{
    [HttpPost("add")]
    public async Task<IActionResult> Add([FromBody] CreateCategory request, CancellationToken cancellationToken)
    {
        var category = await mediator.Send(new CreateCategoryCommand(request?.Title), cancellationToken);
        if (category == null)
            return BadRequest(new
            {
                errorCode = CreateCategoryCommand.InvalidTitleErrorCode
            });

        return Ok(new
        {
            id = category.Id,
            title = category.Title
        });
    }

    public sealed class CreateCategory
    {
        public string Title
        {
            get; set;
        }
    }
}
