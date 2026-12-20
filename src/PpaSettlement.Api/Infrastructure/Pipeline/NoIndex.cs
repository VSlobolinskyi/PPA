namespace PpaSettlement.Api.Infrastructure.Pipeline;

/// <summary>
/// Every response carries <c>X-Robots-Tag: noindex</c> (rule R4), so a page a crawler fetches is kept out of a search
/// index. The header is written as the response starts, not as the request comes in: the exception handler clears the
/// headers of a response it rewrites, and the status-code pages write the framework's own 404 and 405 after every
/// endpoint has run, so only a header added at the start of the response reaches every answer.
/// </summary>
public static class NoIndex
{
    /// <summary>The header's name.</summary>
    public const string HeaderName = "X-Robots-Tag";

    /// <summary>The header's value: no search index may list the response.</summary>
    public const string HeaderValue = "noindex";

    /// <summary>The middleware, first in the pipeline, so nothing can answer before it is in place.</summary>
    public static IApplicationBuilder UseNoIndex(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            context.Response.OnStarting(static state =>
            {
                ((HttpResponse)state).Headers[HeaderName] = HeaderValue;
                return Task.CompletedTask;
            }, context.Response);
            return next(context);
        });
}
