using BookActivity.Api.Attributes;
using BookActivity.Application.Models.Dto.Update;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;

namespace BookActivity.Domain.Test;

public class RequestValidationTests
{
    [TestCase("missing")]
    [TestCase("null")]
    [TestCase("invalid")]
    [TestCase("malformed")]
    public void InvalidBodyReturns400(string scenario)
    {
        var action = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor
        {
            Parameters = new List<ParameterDescriptor> { new() { Name = "dto", ParameterType = typeof(AddBookOpinionDto) } }
        });
        var arguments = new Dictionary<string, object>();
        if (scenario != "missing")
        {
            arguments["dto"] = scenario == "null" ? null : new AddBookOpinionDto
            {
                BookId = Guid.NewGuid(),
                Grade = scenario == "invalid" ? 100 : 4,
                Description = "review"
            };
        }

        if (scenario == "malformed")
            action.ModelState.AddModelError("dto", "Invalid JSON.");

        var context = new ActionExecutingContext(action, new List<IFilterMetadata>(), arguments, new object());
        new DtoValidatorAttribute().OnActionExecuting(context);
        Assert.That(context.Result, Is.TypeOf<BadRequestObjectResult>());
        if (scenario == "malformed")
        {
            var problem = (ValidationProblemDetails)((BadRequestObjectResult)context.Result).Value;
            Assert.That(problem.Errors["dto"], Is.EqualTo(new[] { "Invalid JSON." }));
        }
    }
}
