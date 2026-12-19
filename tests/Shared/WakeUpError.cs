using System.Reflection;
using Microsoft.Data.SqlClient;

namespace PpaSettlement.Testing;

/// <summary>
/// The error a paused Azure SQL database answers while it resumes: a <see cref="SqlException"/> numbered 40613,
/// "Database ... is not currently available", which a SQL Server container never returns. SqlClient makes its
/// exceptions only internally, so this builds one through its internal factory, as SqlClient itself does.
/// </summary>
public static class WakeUpError
{
    public const int Number = 40613;

    /// <summary>The server name the error names; a test checks no answer repeats it.</summary>
    public const string Server = "paused-test-server";

    public const string Message =
        "Database 'settlement' on server '" + Server + "' is not currently available. Please retry the connection later.";

    public static SqlException Create() => SqlErrors.Create(Number, 20, Server, Message);
}

/// <summary>
/// A <see cref="SqlException"/> of a chosen error number, built as <see cref="WakeUpError"/>'s is, for the errors a
/// SQL Server container cannot be made to return on cue.
/// </summary>
public static class SqlErrors
{
    /// <summary>SqlClient's timeout, of a connect or of a command ("Timeout expired").</summary>
    public const int TimeoutNumber = -2;

    /// <summary>"Invalid object name": a query naming a table the database lacks, a fault of the code.</summary>
    public const int InvalidObjectNumber = 208;

    /// <summary>SqlClient's timeout (-2), worded as SqlClient words a command's.</summary>
    public static SqlException Timeout() => Create(TimeoutNumber, 11, WakeUpError.Server,
        "Execution Timeout Expired. The timeout period elapsed prior to completion of the operation or the server is not responding.");

    /// <summary>"Invalid object name" (208).</summary>
    public static SqlException InvalidObject() =>
        Create(InvalidObjectNumber, 16, WakeUpError.Server, "Invalid object name 'Missing'.");

    /// <summary>A <see cref="SqlException"/> holding one error numbered <paramref name="number"/>.</summary>
    public static SqlException Create(int number, byte errorClass, string server, string message)
    {
        var error = NewError(number, errorClass, server, message);
        var errors = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), nonPublic: true)!;
        typeof(SqlErrorCollection).GetMethod("Add", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(errors, [error]);
        var create = typeof(SqlException)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(m => m.Name == "CreateException"
                && m.GetParameters().Select(p => p.ParameterType).SequenceEqual([typeof(SqlErrorCollection), typeof(string)]));
        return (SqlException)create.Invoke(null, [errors, "17.0.0"])!;
    }

    /// <summary>
    /// A <see cref="SqlException"/> holding one error of the given number, state, class and procedure, with
    /// <paramref name="inner"/> inside, through the factory SqlClient uses for an error raised on the client with its
    /// cause attached (the overload taking a connection id and an inner exception).
    /// </summary>
    public static SqlException Create(
        int number, byte state, byte errorClass, string server, string message, string procedure, Exception? inner)
    {
        var error = NewError(number, errorClass, server, message, state, procedure);
        var errors = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), nonPublic: true)!;
        typeof(SqlErrorCollection).GetMethod("Add", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(errors, [error]);
        Type[] leading = [typeof(SqlErrorCollection), typeof(string), typeof(Guid), typeof(Exception)];
        var create = typeof(SqlException)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Where(m => m.Name == "CreateException"
                && m.GetParameters().Take(leading.Length).Select(p => p.ParameterType).SequenceEqual(leading))
            .OrderBy(m => m.GetParameters().Length)
            .First();
        object?[] leadingValues = [errors, "17.0.0", Guid.Empty, inner];
        var arguments = create.GetParameters()
            .Select((p, i) => i < leading.Length ? leadingValues[i] : Neutral(p))
            .ToArray();
        return (SqlException)create.Invoke(null, arguments)!;
    }

    private static SqlError NewError(
        int number, byte errorClass, string server, string message, byte state = 1, string procedure = "")
    {
        // The leading parameters every version's constructor has: number, state, class, server, message, procedure,
        // line. The rest (a Win32 code, an inner exception, a batch index) take their neutral values.
        Type[] leading = [typeof(int), typeof(byte), typeof(byte), typeof(string), typeof(string), typeof(string), typeof(int)];
        var constructor = typeof(SqlError)
            .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
            .Where(c => c.GetParameters().Take(leading.Length).Select(p => p.ParameterType).SequenceEqual(leading))
            .OrderBy(c => c.GetParameters().Length)
            .First();
        object?[] leadingValues = [number, state, errorClass, server, message, procedure, 0];
        var arguments = constructor.GetParameters()
            .Select((p, i) => i < leading.Length ? leadingValues[i] : Neutral(p))
            .ToArray();
        return (SqlError)constructor.Invoke(arguments);
    }

    private static object? Neutral(ParameterInfo parameter) =>
        parameter.HasDefaultValue ? parameter.DefaultValue
        : parameter.ParameterType == typeof(uint) ? 0u
        : parameter.ParameterType == typeof(int) ? -1
        : null;
}

/// <summary>A clock a test moves by hand; its timers are the system's.</summary>
public sealed class ManualClock(DateTimeOffset start) : TimeProvider
{
    private long _ticks = start.UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
}
