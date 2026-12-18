namespace PpaSettlement.Data.Commands;

/// <summary>
/// Why a command failed (SPEC.md section 2, "Commands, the seed job and the routes"). A failed command writes nothing.
/// </summary>
public enum CommandErrorCode
{
    /// <summary>The input breaks a validator's rule; nothing was looked up.</summary>
    InvalidInput,

    /// <summary>
    /// A record the input names is not the tenant's: no record has the id, or another tenant's does (rule T2). Also a
    /// tenant id that no tenant has.
    /// </summary>
    NotFound,

    /// <summary>The command's rules are not built yet: its input was found, and nothing was written.</summary>
    NotYetBuilt,

    /// <summary>A run lacks a reading of the month (rule H3).</summary>
    MissingReadings,

    /// <summary>A month's fixed ratios are not all the sites', or do not sum to 1 (rule E3).</summary>
    InvalidRatios,

    /// <summary>
    /// The run to invoice, or the run of the draft to approve, is not the customer's latest for the month (rule I5).
    /// </summary>
    StaleRun,

    /// <summary>The invoice already has an approval (rule I3).</summary>
    AlreadyApproved,

    /// <summary>
    /// The command lost to another command's write, and wrote nothing. SPEC.md section 2: "A command whose write loses
    /// a unique key to another command's write committed meanwhile (two reading commands taking one <c>Version</c>)
    /// fails with <c>ConcurrentWrite</c>, naming the record, and writes nothing; sent again, it runs on what the other
    /// wrote (a reading command writes its values at the next <c>Version</c> above the other's). A command chosen as
    /// the victim of a deadlock with another command's write is run again from the start, in a new transaction, where
    /// the program running it retries the database's transient errors (the seed job does, for about two minutes in
    /// all); where it is not run again (a program that does not retry, or its retries spent) it fails with
    /// <c>ConcurrentWrite</c> and writes nothing, never with the database's own error."
    /// </summary>
    ConcurrentWrite,
}

/// <summary>A command's typed error: its code and a message naming the cause.</summary>
/// <param name="Code">Why the command failed.</param>
/// <param name="Message">
/// The cause, as plain text: it can carry the command's own input (an id, a field's value), so whoever shows it in a
/// page or a markup format escapes it first.
/// </param>
public sealed record CommandError(CommandErrorCode Code, string Message)
{
    /// <summary>No <paramref name="record"/> of the command's tenant has the id <paramref name="id"/>.</summary>
    public static CommandError NotFound(string record, Guid id) =>
        new(CommandErrorCode.NotFound, $"No {record} has the id {id}.");

    public override string ToString() => $"{Code}: {Message}";
}

/// <summary>What every command's result has, whatever it returns on success: the error, when it failed.</summary>
public interface ICommandResult
{
    /// <summary>The typed error when the command failed; none when it succeeded.</summary>
    CommandError? Error { get; }
}

/// <summary>A result type a pipeline behaviour can make a failure of, without knowing what it returns on success.</summary>
public interface ICommandResult<out TSelf> : ICommandResult
    where TSelf : ICommandResult<TSelf>
{
    static abstract TSelf Failure(CommandError error);
}

/// <summary>A command's result: the value it names on success, or its typed error.</summary>
public sealed class CommandResult<T> : ICommandResult<CommandResult<T>>
{
    private readonly T _value;

    private CommandResult(T value, CommandError? error)
    {
        _value = value;
        Error = error;
    }

    public CommandError? Error { get; }

    public bool Succeeded => Error is null;

    /// <summary>The value on success; reading it from a failure throws, naming the error.</summary>
    public T Value => Error is null ? _value : throw new InvalidOperationException($"The command failed: {Error}");

    public static CommandResult<T> Success(T value) => new(value, null);

    public static CommandResult<T> Failure(CommandError error) => new(default!, error);

    public static implicit operator CommandResult<T>(T value) => Success(value);

    public static implicit operator CommandResult<T>(CommandError error) => Failure(error);

    public override string ToString() => Error is null ? $"Success: {_value}" : Error.ToString();
}
