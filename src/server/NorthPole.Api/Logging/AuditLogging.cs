using System.Security.Claims;

namespace NorthPole.Api.Logging;

/// <summary>
/// Audit trail for the admin API: every change (any non-GET request) is logged with who made it,
/// the route, its ids and the result, so nothing an admin does goes unrecorded even as endpoints are added.
/// </summary>
public static class AuditLogging
{
    public static RouteGroupBuilder WithAuditLog(this RouteGroupBuilder group)
    {
        group.AddEndpointFilter(async (ctx, next) =>
        {
            var result = await next(ctx);
            var http = ctx.HttpContext;
            if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method)) return result;
            var log = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategories.Audit);
            var admin = http.User.Identity?.Name ?? "?";
            var route = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? http.Request.Path.Value;
            var ids = string.Join(", ", http.Request.RouteValues.Select(kv => $"{kv.Key}={kv.Value}"));
            var status = (result as IStatusCodeHttpResult)?.StatusCode ?? http.Response.StatusCode;
            if (status >= 400)
                log.LogWarning("Admin {Admin}: {Method} {Route} {Ids} refused ({Status})", admin, http.Request.Method, route, ids, status);
            else
                log.LogInformation("Admin {Admin}: {Method} {Route} {Ids}", admin, http.Request.Method, route, ids);
            return result;
        });
        return group;
    }

    public static string? AdminName(ClaimsPrincipal user) => user.Identity?.IsAuthenticated == true ? user.Identity.Name : null;
}
