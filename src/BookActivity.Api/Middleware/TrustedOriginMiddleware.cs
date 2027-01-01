using BookActivity.Api.Controllers;
using BookActivity.Domain.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace BookActivity.Api.Middleware;

// Browsers cannot forge Origin. Fail closed for writes and WebSocket handshakes, including login.
public sealed class TrustedOriginMiddleware
{
    private readonly RequestDelegate _next;
    private readonly string[] _origins;

    public TrustedOriginMiddleware(RequestDelegate next, IConfiguration configuration)
    {
        _next = next;
        _origins = GetOrigins(configuration);
    }

    public static string GetOrigin(IConfiguration configuration)
    {
        return ParseOrigin(configuration["ClientAddress"], "ClientAddress");
    }

    public static string[] GetOrigins(IConfiguration configuration)
    {
        var client = GetOrigin(configuration);
        var admin = configuration["AdminAddress"];
        if (string.IsNullOrWhiteSpace(admin))
            return [client];

        var adminOrigin = ParseOrigin(admin, "AdminAddress");
        if (string.Equals(client, adminOrigin, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("AdminAddress and ClientAddress must be different origins.");
        return [client, adminOrigin];
    }

    private static string ParseOrigin(string configured, string name)
    {
        if (!Uri.TryCreate(configured, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "http" && uri.Scheme != "https") ||
            uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.UserInfo.Length != 0)
            throw new InvalidOperationException($"{name} must be an exact HTTP(S) origin.");
        return uri.GetLeftPart(UriPartial.Authority);
    }

    public async Task Invoke(HttpContext context)
    {
        var method = context.Request.Method;
        var unsafeRequest = !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method);
        var webSocket = string.Equals(context.Request.Headers.Upgrade, "websocket", StringComparison.OrdinalIgnoreCase);
        if ((unsafeRequest || webSocket)
            && !_origins.Contains(context.Request.Headers.Origin.ToString(), StringComparer.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (IsReaderActivity(context))
        {
            context.Items[LoginSession.ReaderActivity] = true;
        }

        await _next(context);
    }

    private bool IsReaderActivity(HttpContext context)
    {
        // SignalR, GraphQL notifications, public stories and scheduled feed requests run without reader input.
        var metadata = context.GetEndpoint()?.Metadata;
        var action = metadata?.GetMetadata<ControllerActionDescriptor>();
        if (action == null || metadata.GetMetadata<IAuthorizeData>() == null ||
            metadata.GetMetadata<IAllowAnonymous>() != null ||
            (action.ControllerTypeInfo.AsType() == typeof(FeedController) &&
             action.ActionName is nameof(FeedController.Memory) or nameof(FeedController.Views)))
        {
            return false;
        }

        var headers = context.Request.Headers;
        return headers.Origin.Count == 0
            ? headers["Sec-Fetch-Site"] == "same-origin"
            : string.Equals(headers.Origin, _origins[0], StringComparison.OrdinalIgnoreCase);
    }
}
