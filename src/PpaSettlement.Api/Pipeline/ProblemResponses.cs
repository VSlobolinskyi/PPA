using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Diagnostics;

namespace PpaSettlement.Api.Pipeline;

/// <summary>
/// Every failure the host answers is RFC 9457 problem details, <c>application/problem+json</c>: invalid input 400 with
/// each field's errors, a missing record 404, a missing route 404, a wrong method 405, and anything else 500 with no
/// detail of the cause.
/// </summary>
public static class ProblemResponses
{
    /// <summary>Each failing field with its messages, the shape of a 400's <c>errors</c>.</summary>
    public static Dictionary<string, string[]> Errors(IEnumerable<ValidationFailure> failures) =>
        failures
            .GroupBy(f => f.PropertyName, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(f => f.ErrorMessage).ToArray(), StringComparer.Ordinal);

    /// <summary>The 400 body for input that failed to bind before it reached the pipeline.</summary>
    public static HttpValidationProblemDetails Validation(IEnumerable<ValidationFailure> failures, int status) =>
        new(Errors(failures)) { Status = status };

    /// <summary>A body for a status the host answers with none (404 for a missing route, 405 for a wrong method).</summary>
    public static Task WriteStatusAsync(StatusCodeContext context) =>
        TypedResults.Problem(statusCode: context.HttpContext.Response.StatusCode).ExecuteAsync(context.HttpContext);
}

/// <summary>
/// Turns an exception that leaves an endpoint into problem details. An unexpected one is logged here, since an
/// exception a handler has handled is not logged by the exception middleware, and its cause never reaches the client.
/// </summary>
public sealed class ProblemExceptionHandler(ILogger<ProblemExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        IResult result;
        switch (exception)
        {
            case ValidationException invalid:
                result = TypedResults.ValidationProblem(ProblemResponses.Errors(invalid.Errors));
                break;
            case NotFoundException missing:
                result = TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: missing.Message);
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
