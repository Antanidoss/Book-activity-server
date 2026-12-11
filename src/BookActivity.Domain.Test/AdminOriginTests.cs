using BookActivity.Api.Middleware;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Http;

namespace BookActivity.Domain.Test;

public class AdminOriginTests
{
    [Test]
    public async Task AdminOriginIsTrustedForWritesButUnknownOriginIsRejected()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        {
            ["ClientAddress"] = "https://reader.example",
            ["AdminAddress"] = "https://admin.example"
        }).Build();
        var middleware = new TrustedOriginMiddleware(context =>
        {
            context.Response.StatusCode = 204;
            return Task.CompletedTask;
        }, configuration);
        foreach (var (origin, status) in new[] { ("https://admin.example", 204), ("https://reader.example", 204), ("https://evil.example", 403) })
        {
            var context = new DefaultHttpContext();
            context.Request.Method = "POST";
            context.Request.Headers.Origin = origin;
            await middleware.Invoke(context);
            Assert.That(context.Response.StatusCode, Is.EqualTo(status));
        }
    }
}
