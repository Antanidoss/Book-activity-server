using BookActivity.Api.Common.Models;
using BookActivity.Application.Models.Dto;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BookActivity.Api.Attributes;

[AttributeUsage(AttributeTargets.Method)]
public sealed class DtoValidatorAttribute : Attribute, IActionFilter
{
    public void OnActionExecuted(ActionExecutedContext context)
    {
    }

    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (!context.ModelState.IsValid)
        {
            context.Result = new BadRequestObjectResult(new ValidationProblemDetails(context.ModelState));
            return;
        }

        var errors = new List<string>();
        foreach (var parameter in context.ActionDescriptor.Parameters
            .Where(p => typeof(BaseDto).IsAssignableFrom(p.ParameterType)))
        {
            if (!context.ActionArguments.TryGetValue(parameter.Name, out var value) || value is not BaseDto dto)
                errors.Add($"{parameter.Name} is required.");
            else
            {
                var error = dto.Validate();
                if (!string.IsNullOrEmpty(error))
                    errors.Add(error);
            }
        }

        if (errors.Count > 0)
            context.Result = new BadRequestObjectResult(new ApiResult<object>(string.Join(" ", errors)));
    }
}
