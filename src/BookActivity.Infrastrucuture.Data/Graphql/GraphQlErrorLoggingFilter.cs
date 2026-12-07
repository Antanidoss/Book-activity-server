using HotChocolate;
using HotChocolate.Execution;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace BookActivity.Infrastructure.Data.Graphql;

public sealed class GraphQlErrorLoggingFilter(ILogger<GraphQlErrorLoggingFilter> logger, IHttpContextAccessor context)
    : IErrorFilter
{
    public IError OnError(IError error)
    {
        if (error.Exception != null)
            logger.LogError(error.Exception, "GraphQL execution failed; request {TraceId}",
                context.HttpContext?.TraceIdentifier);

        return error;
    }
}
