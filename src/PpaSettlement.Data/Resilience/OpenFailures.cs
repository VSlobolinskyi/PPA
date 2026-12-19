using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace PpaSettlement.Data.Resilience;

/// <summary>
/// Which failures a connection's open raised, before the connection opened: EF Core reports each one to its
/// interceptors as the open fails (<see cref="IDbConnectionInterceptor.ConnectionFailed"/>), and <see cref="Marker"/>,
/// which every context built by <see cref="DatabaseResilienceExtensions"/> carries, remembers that exception. A failure
/// on an open connection, a command's, is never reported there, so it is never marked.
/// </summary>
public static class OpenFailures
{
    /// <summary>SqlClient's number for a timeout, a connect's or a command's.</summary>
    public const int TimeoutNumber = -2;

    /// <summary>
    /// The class SqlClient gives the error of a sign-in token fetch that failed other than through MSAL
    /// (<c>TdsEnums.FATAL_ERROR_CLASS</c>, <c>TdsEnums.cs:109</c> at SqlClient 6.1.7).
    /// </summary>
    public const byte TokenFetchErrorClass = 20;

    /// <summary>
    /// The procedure SqlClient names on that error (<c>ActiveDirectoryAuthentication.MSALGetAccessTokenFunctionName</c>,
    /// <c>TdsEnums.cs:1190</c> at SqlClient 6.1.7).
    /// </summary>
    public const string TokenFetchProcedure = "AcquireToken";

    private static readonly ConditionalWeakTable<Exception, object> Marked = new();
    private static readonly object Seen = new();

    /// <summary>The interceptor that marks each exception a connection's open raised.</summary>
    public static IInterceptor Marker { get; } = new OpenFailureMarker();

    /// <summary>
    /// Whether <paramref name="exception"/>, or an exception in its chain of inner exceptions, is a
    /// <see cref="SqlException"/> a connection's open raised (marked) when the connect timeout ended the open before
    /// the connection opened. Nothing ran on that connection. Two shapes:
    /// <list type="bullet">
    /// <item>SqlClient's timeout (<see cref="TimeoutNumber"/>): a connect the timeout ended, or the stored failure of
    /// one that the pool's blocking period handed on.</item>
    /// <item>A sign-in token fetch the timeout cancelled (<see cref="IsCancelledTokenFetch"/>).</item>
    /// </list>
    /// </summary>
    public static bool IsConnectTimeout(Exception exception)
    {
        for (Exception? e = exception; e is not null; e = e.InnerException)
        {
            if (e is SqlException sql && Marked.TryGetValue(e, out _)
                && (sql.Number == TimeoutNumber || IsCancelledTokenFetch(sql)))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Whether <paramref name="sql"/> is SqlClient's answer to a sign-in token fetch (<c>Active Directory Managed
    /// Identity</c>, <c>Active Directory Default</c>) that was cancelled, a cancellation which SqlClient's own provider
    /// raises only at the connect timeout (Azure.Core and Azure.Identity may raise their own inside the fetch, which
    /// this takes the same way). At SqlClient 6.1.7 the provider cancels the fetch at the connect timeout, counted from
    /// the fetch's start (<c>ActiveDirectoryAuthenticationProvider.cs:185-188</c>,
    /// <c>cts.CancelAfter(parameters.ConnectionTimeout * 1000)</c>). Azure.Identity passes the cancellation on as itself, or, from a <c>DefaultAzureCredential</c> whose
    /// source is already chosen, inside an <c>AuthenticationFailedException</c>. SqlClient's
    /// <c>GetFedAuthToken</c> then wraps it (<c>SqlInternalConnectionTds.cs:2729-2745</c>): one error, numbered 0, of
    /// class <see cref="TokenFetchErrorClass"/>, naming <see cref="TokenFetchProcedure"/>, with the cancellation
    /// inside. MSAL's own failures are told apart: they are of class 11 and carry no inner exception
    /// (<c>AdapterUtil.cs:456-479</c>). A token fetch that failed otherwise has no cancellation inside.
    /// </summary>
    public static bool IsCancelledTokenFetch(SqlException sql)
    {
        if (sql.Errors.Count != 1 || sql.Errors[0] is not { Number: 0, Class: TokenFetchErrorClass } error
            || error.Procedure != TokenFetchProcedure)
        {
            return false;
        }
        for (Exception? e = sql.InnerException; e is not null; e = e.InnerException)
        {
            if (e is OperationCanceledException)
            {
                return true;
            }
        }
        return false;
    }

    private sealed class OpenFailureMarker : DbConnectionInterceptor
    {
        public override void ConnectionFailed(DbConnection connection, ConnectionErrorEventData eventData) =>
            Marked.AddOrUpdate(eventData.Exception, Seen);

        public override Task ConnectionFailedAsync(
            DbConnection connection, ConnectionErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            Marked.AddOrUpdate(eventData.Exception, Seen);
            return Task.CompletedTask;
        }
    }
}
