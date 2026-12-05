namespace BookActivity.Api.Middleware;

// Browsers cannot forge Origin. Fail closed for writes and WebSocket handshakes, including login.
public sealed class TrustedOriginMiddleware
{
    private readonly RequestDelegate _next;
    private readonly string _origin;

    public TrustedOriginMiddleware(RequestDelegate next, IConfiguration configuration)
    {
        _next = next;
        _origin = GetOrigin(configuration);
    }

    public static string GetOrigin(IConfiguration configuration)
    {
        var configured = configuration["ClientAddress"];
        if (!Uri.TryCreate(configured, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "http" && uri.Scheme != "https") ||
            uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.UserInfo.Length != 0)
            throw new InvalidOperationException("ClientAddress must be an exact HTTP(S) origin.");
        return uri.GetLeftPart(UriPartial.Authority);
    }

    public async Task Invoke(HttpContext context)
    {
        var method = context.Request.Method;
        var unsafeRequest = !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method);
        var webSocket = string.Equals(context.Request.Headers.Upgrade, "websocket", StringComparison.OrdinalIgnoreCase);
        if ((unsafeRequest || webSocket)
            && !string.Equals(context.Request.Headers.Origin, _origin, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await _next(context);
    }
}
