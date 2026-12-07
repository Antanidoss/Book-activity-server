using BookActivity.Infrastructure.Data.Graphql;
using HotChocolate;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Moq;

namespace BookActivity.Domain.Test;

public class GraphQlErrorLoggingTests
{
    [Test]
    public void UnexpectedExceptionIsLoggedAndErrorIsUnchanged()
    {
        var logger = new Mock<ILogger<GraphQlErrorLoggingFilter>>();
        var exception = new InvalidOperationException("database failed");
        var error = ErrorBuilder.New().SetMessage("Unexpected error").SetException(exception).Build();
        var filter = new GraphQlErrorLoggingFilter(logger.Object,
            new HttpContextAccessor { HttpContext = new DefaultHttpContext { TraceIdentifier = "test-trace" } });

        Assert.That(filter.OnError(error), Is.SameAs(error));
        logger.Verify(x => x.Log(LogLevel.Error, It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((state, _) => state.ToString().Contains("test-trace")), exception,
            It.IsAny<Func<It.IsAnyType, Exception, string>>()), Times.Once);
    }

    [Test]
    public void ExpectedGraphQlErrorIsNotLogged()
    {
        var logger = new Mock<ILogger<GraphQlErrorLoggingFilter>>();
        var error = ErrorBuilder.New().SetMessage("Authentication required").SetCode("UNAUTHENTICATED").Build();
        var filter = new GraphQlErrorLoggingFilter(logger.Object, new HttpContextAccessor());

        Assert.That(filter.OnError(error), Is.SameAs(error));
        logger.Verify(x => x.Log(It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
            It.IsAny<Exception>(), It.IsAny<Func<It.IsAnyType, Exception, string>>()), Times.Never);
    }
}
