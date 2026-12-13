using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace PpaSettlement.Data;

/// <summary>
/// Every <see cref="DateTime"/> of the model is a UTC instant (SPEC.md section 3). On write, an instant whose kind is
/// not <see cref="DateTimeKind.Utc"/> is refused, so no writer can store a local or unspecified time as if it were
/// UTC. SQL Server's <c>datetime2</c> keeps no kind, so on read the stored value is marked as UTC, unchanged.
/// </summary>
public sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    instant => RequireUtc(instant),
    stored => DateTime.SpecifyKind(stored, DateTimeKind.Utc))
{
    /// <summary>The instant itself when it is UTC; otherwise an exception naming its kind.</summary>
    public static DateTime RequireUtc(DateTime instant) =>
        instant.Kind == DateTimeKind.Utc
            ? instant
            : throw new ArgumentException(
                $"A {instant.Kind} DateTime cannot be stored: every instant is stored in UTC.", nameof(instant));
}
