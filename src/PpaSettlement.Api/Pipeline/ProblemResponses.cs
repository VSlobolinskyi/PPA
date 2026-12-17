using System.Diagnostics;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Diagnostics;

namespace PpaSettlement.Api.Pipeline;

/// <summary>
/// Every failure the host answers is RFC 9457 problem details, <c>application/problem+json</c>: invalid input 400 with
/// each field's errors, a missing record 404, a missing route 404, a wrong method 405, a malformed request its own
/// status, a database that did not answer within the retry budget 503 with <c>Retry-After</c>
/// (<see cref="DatabaseUnavailable"/>), and anything else 500 with no detail of the cause.
/// </summary>
public static class ProblemResponses
{
    /// <summary>The <c>type</c> of a 400: RFC 9110's section on 400 Bad Request.</summary>
    public const string BadRequestType = "https://tools.ietf.org/html/rfc9110#section-15.5.1";

    /// <summary>
    /// Each failing field with its messages, the shape of a 400's <c>errors</c>. A failure that names no field is
    /// listed under the empty key.
    /// </summary>
    public static Dictionary<string, string[]> Errors(IEnumerable<ValidationFailure> failures) =>
        failures
            .GroupBy(f => f.PropertyName ?? "", StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(f => f.ErrorMessage).ToArray(), StringComparer.Ordinal);

    /// <summary>
    /// The one 400 body, for input that fails validation in the pipeline and for input that fails to bind before it:
    /// the same <c>type</c>, <c>title</c>, <c>status</c> and <c>traceId</c> either way.
    /// </summary>
    public static HttpValidationProblemDetails Validation(
        IEnumerable<ValidationFailure> failures, int status, HttpContext httpContext)
    {
        var problem = new HttpValidationProblemDetails(Errors(failures)) { Status = status, Type = BadRequestType };
        problem.Extensions["traceId"] = Activity.Current?.Id ?? httpContext.TraceIdentifier;
        return problem;
    }

    /// <summary>A body for a status the host answers with none (404 for a missing route, 405 for a wrong method).</summary>
    public static Task WriteStatusAsync(StatusCodeContext context) =>
        TypedResults.Problem(statusCode: context.HttpContext.Response.StatusCode).ExecuteAsync(context.HttpContext);
}

/// <summary>
/// Turns an exception that leaves an endpoint into problem details. A request the client aborted gets nothing: no
/// body, and no error in the log. An unexpected exception is logged here, since an exception a handler has handled is
/// not logged by the exception middleware, and its cause never reaches the client.
/// </summary>
public sealed class ProblemExceptionHandler(ILogger<ProblemExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            logger.LogDebug("Request aborted by the client on {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
            return true;
        }

        IResult result;
        switch (exception)
        {
            case ValidationException invalid:
                result = TypedResults.Problem(ProblemResponses.Validation(invalid.Errors, StatusCodes.Status400BadRequest, httpContext));
                break;
            case NotFoundException missing:
                result = TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: missing.Message);
                break;
            case var unavailable when DatabaseUnavailable.Is(unavailable):
                // The cause's type and its innermost SQL error number only: the message names the server and the
                // database. The number tells a wake-up (40613) and a connect that timed out (-2) from an error met at
                // the budget's cut.
                logger.LogWarning(
                    "The database did not answer within the retry budget on {Method} {Path} ({Cause}, SQL error {SqlErrorNumber})",
                    httpContext.Request.Method, httpContext.Request.Path,
                    (unavailable.InnerException ?? unavailable).GetType().Name,
                    DatabaseUnavailable.InnermostSqlErrorNumber(unavailable));
                httpContext.Response.Headers.RetryAfter = DatabaseUnavailable.RetryAfterSeconds;
                result = TypedResults.Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: DatabaseUnavailable.Title,
                    detail: DatabaseUnavailable.Detail);
                break;
            case BadHttpRequestException malformed:
                // The server's own refusal of a malformed request (a body too large, say), with the status it chose.
                result = TypedResults.Problem(statusCode: malformed.StatusCode);
                break;
            default:
                logger.LogError(exception, "Unhandled exception on {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
                result = TypedResults.Problem(statusCode: StatusCodes.Status500InternalServerError);
                break;
        }
        await result.ExecuteAsync(httpContext);
        return true;
    }
}
