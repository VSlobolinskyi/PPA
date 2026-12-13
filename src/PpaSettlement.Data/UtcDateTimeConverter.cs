using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace PpaSettlement.Data;

/// <summary>
/// Every <see cref="DateTime"/> of the model is a UTC instant (SPEC.md section 3). SQL Server's <c>datetime2</c> keeps no
/// kind, so a value read back would be <see cref="DateTimeKind.Unspecified"/>; this marks it as UTC, unchanged. It
/// writes the value as given: refusing a non-UTC or unaligned instant is each record's writer's check.
/// </summary>
public sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    instant => instant,
    stored => DateTime.SpecifyKind(stored, DateTimeKind.Utc));
