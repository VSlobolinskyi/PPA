using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Storage;

namespace PpaSettlement.Api.Infrastructure.Pipeline;

/// <summary>
/// The answer of a data route whose database did not answer within the request's retry budget (rule R4): 503 with
/// <c>Retry-After: 30</c> and a problem-details body that says both of what the service cannot tell apart, in R4's
/// words: a database still waking (about a minute), and one whose free monthly allowance is spent (paused until the
/// next month). The body never holds the exception's message, a stack trace or the server's name.
/// </summary>
public static class DatabaseUnavailable
{
    /// <summary>The seconds the client is asked to wait before it tries again.</summary>
    public const string RetryAfterSeconds = "30";

    /// <summary>The body's title.</summary>
    public const string Title = "The database is unavailable";

    /// <summary>
    /// The body's detail, in SPEC.md rule R4's words, which say both causes since the service cannot tell a waking
    /// database from a spent one: the database is waking, which takes about a minute, and if its monthly allowance is
    /// spent it stays paused until the start of the next calendar month.
    /// </summary>
    public const string Detail =
        "The database is waking up, which takes about a minute; try again in 30 seconds. If its free monthly " +
        "allowance is spent, it stays paused until the start of the next calendar month.";

    /// <summary>
    /// Whether <paramref name="exception"/> is the database not answering: the retrying execution strategy, which
    /// every context of the API runs under, ran out of tries or of time, the wake-up error (40613), a connect the
    /// attempt's cap ended before the connection opened, or an attempt cut at the budget's end inside it.
    /// </summary>
    public static bool Is(Exception exception) => exception is RetryLimitExceededException;

    /// <summary>
    /// The number of the innermost <see cref="SqlException"/> in <paramref name="exception"/>'s chain of inner
    /// exceptions, if any: what a log may record of a database error, which is never its message (it names the server
    /// and the database).
    /// </summary>
    public static int? InnermostSqlErrorNumber(Exception exception)
    {
        int? number = null;
        for (Exception? e = exception; e is not null; e = e.InnerException)
        {
            if (e is SqlException sql)
            {
                number = sql.Number;
            }
        }
        return number;
    }
}
