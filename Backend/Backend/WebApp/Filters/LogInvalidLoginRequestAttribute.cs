using App.Application.Interfaces;
using Microsoft.AspNetCore.Mvc.Filters;
using WebApp.Middleware;

namespace WebApp.Filters;

// Logs login requests rejected by model validation (A09: Logging Failures).
// [ApiController] returns 400 from ModelStateInvalidFilter (Order -2000) and the 415 for a wrong
// content type from UnsupportedContentTypeFilter (Order -3000) before the action runs, so
// AuthService never sees these requests. This filter runs before both, logs, and lets them
// short-circuit as usual.
public class LogInvalidLoginRequestAttribute : ActionFilterAttribute
{
    public LogInvalidLoginRequestAttribute()
    {
        Order = -4000;
    }

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if (context.ModelState.IsValid)
            return;

        var httpContext = context.HttpContext;
        var securityLogger = httpContext.RequestServices.GetRequiredService<ISecurityEventLogger>();

        securityLogger.LogAuthEvent(
            "LoginFailure",
            userId: null,
            correlationId: httpContext.GetCorrelationId(),
            sourceIp: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            outcome: "Failure",
            detail: $"InvalidRequest: {DescribeErrors(context)}");
    }

    // Field names only — never the submitted username or password.
    private static string DescribeErrors(ActionExecutingContext context)
    {
        var errorEntries = context.ModelState
            .Where(entry => entry.Value?.Errors.Count > 0)
            .ToList();

        // Only the JSON input formatter is registered, so any other body type is the 415 case.
        if (!context.HttpContext.Request.HasJsonContentType())
            return "UnsupportedContentType";

        // "$" / "$.field" keys come from the JSON parser failing on the body.
        if (errorEntries.Any(entry => entry.Key.StartsWith('$')))
            return "MalformedBody";

        // Skip the action parameter itself ("dto"), which only says the body did not bind.
        var parameterNames = context.ActionDescriptor.Parameters.Select(p => p.Name).ToHashSet();
        return string.Join(",", errorEntries
            .Select(entry => entry.Key)
            .Where(key => !parameterNames.Contains(key)));
    }
}
