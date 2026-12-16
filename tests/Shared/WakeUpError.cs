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

    public static SqlException Create()
    {
        var error = NewError();
        var errors = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), nonPublic: true)!;
        typeof(SqlErrorCollection).GetMethod("Add", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(errors, [error]);
        var create = typeof(SqlException)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(m => m.Name == "CreateException"
                && m.GetParameters().Select(p => p.ParameterType).SequenceEqual([typeof(SqlErrorCollection), typeof(string)]));
        return (SqlException)create.Invoke(null, [errors, "17.0.0"])!;
    }

    private static SqlError NewError()
    {
        // The leading parameters every version's constructor has: number, state, class, server, message, procedure,
        // line. The rest (a Win32 code, an inner exception, a batch index) take their neutral values.
        Type[] leading = [typeof(int), typeof(byte), typeof(byte), typeof(string), typeof(string), typeof(string), typeof(int)];
        var constructor = typeof(SqlError)
            .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
            .Where(c => c.GetParameters().Take(leading.Length).Select(p => p.ParameterType).SequenceEqual(leading))
            .OrderBy(c => c.GetParameters().Length)
            .First();
        object?[] leadingValues = [Number, (byte)1, (byte)20, Server, Message, "", 0];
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
