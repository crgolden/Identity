namespace Identity.Extensions;

using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;

public static class HttpContextExtensions
{
    internal const string HtmlMediaType = "text/html";

    public static async Task HandleException(this HttpContext context)
    {
        var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;

        var activity = Activity.Current;
        if (exception is not null && activity is not null)
        {
            activity.SetStatus(ActivityStatusCode.Error, exception.Message);
            activity.AddEvent(new ActivityEvent(Telemetry.Metrics.ExceptionEventName, tags: new ActivityTagsCollection
            {
                { Telemetry.Metrics.ExceptionTypeTagName, exception.GetType().FullName },
                { Telemetry.Metrics.ExceptionMessageTagName, exception.Message },
            }));
        }

        context.RequestServices
            .GetRequiredService<Telemetry>()
            .ExceptionOccurred(exception?.GetType().Name ?? Telemetry.Metrics.UnknownExceptionType);

        if (context.Request.Headers.Accept.ToString().Contains(HtmlMediaType, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.Redirect(PageRoutes.Error);
        }
        else
        {
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            var problemDetailsService = context.RequestServices
                .GetRequiredService<IProblemDetailsService>();
            await problemDetailsService.WriteAsync(new ProblemDetailsContext
            {
                HttpContext = context,
                ProblemDetails = { Status = StatusCodes.Status500InternalServerError },
            });
        }
    }
}
