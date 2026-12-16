using Microsoft.EntityFrameworkCore.Storage;

namespace PpaSettlement.Api.Pipeline;

/// <summary>
/// The answer of a data route whose database did not answer within the request's retry budget (rule R4): 503 with
/// <c>Retry-After: 30</c> and a problem-details body that names, as possibilities, what the service cannot tell apart:
/// a database still waking (about a minute) or one whose free monthly allowance is spent (paused until the next month). The body never
/// holds the exception's message, a stack trace or the server's name.
/// </summary>
public static class DatabaseUnavailable
{
    /// <summary>The seconds the client is asked to wait before it tries again.</summary>
    public const string RetryAfterSeconds = "30";

    /// <summary>The body's title.</summary>
    public const string Title = "The database is unavailable";

    /// <summary>
    /// The body's detail: the two likely causes, neither claimed as certain, since the service cannot tell them apart
    /// and the retries can run out for other reasons too (throttling, a dropped connection).
    /// </summary>
    public const string Detail =
        "The database is unavailable; it may be waking up (about a minute) or out of this month's free allowance " +
        "(paused until the start of the next calendar month). Try again in 30 seconds.";

    /// <summary>
    /// Whether <paramref name="exception"/> is the database not answering: the retrying execution strategy, which
    /// every context of the API runs under, ran out of tries or of time, the wake-up error (40613) or an attempt cut
    /// at the budget's end inside it.
    /// </summary>
    public static bool Is(Exception exception) => exception is RetryLimitExceededException;
}
