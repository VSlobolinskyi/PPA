namespace PpaSettlement.Core.Time;

/// <summary>
/// A billing month: a JST calendar month (SPEC.md rule H2), from 00:00 JST on its first day to 00:00 JST on the first
/// day of the next. Its bounds are UTC instants, so November 2026 runs from <c>2026-10-31T15:00:00Z</c> up to, not
/// including, <c>2026-11-30T15:00:00Z</c>. Records store it as its first day (<see cref="FirstDay"/>).
/// </summary>
public readonly record struct BillingMonth
{
    public BillingMonth(int year, int month)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(month, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(month, 12);
        Year = year;
        Month = month;
        _ = FirstDay; // Refuses a year DateOnly cannot hold.
    }

    public int Year { get; }

    public int Month { get; }

    /// <summary>The month's first day, as a record's <c>BillingMonth</c> holds it.</summary>
    public DateOnly FirstDay => new(Year, Month, 1);

    /// <summary>The month whose first day <paramref name="firstDay"/> is; any other day is refused.</summary>
    public static BillingMonth FromFirstDay(DateOnly firstDay)
    {
        if (firstDay.Day != 1)
        {
            throw new ArgumentException($"{firstDay:yyyy-MM-dd} is not the first day of a month.", nameof(firstDay));
        }
        return new BillingMonth(firstDay.Year, firstDay.Month);
    }

    /// <summary>The month that holds <paramref name="instantUtc"/>: the month of its JST date. A non-UTC instant is refused.</summary>
    public static BillingMonth Containing(DateTime instantUtc)
    {
        RequireUtc(instantUtc, nameof(instantUtc));
        var jst = instantUtc + Jst.Offset;
        return new BillingMonth(jst.Year, jst.Month);
    }

    /// <summary>00:00 JST on the first day, in UTC.</summary>
    public DateTime StartUtc => DateTime.SpecifyKind(FirstDay.ToDateTime(TimeOnly.MinValue) - Jst.Offset, DateTimeKind.Utc);

    /// <summary>00:00 JST on the first day of the next month, in UTC: the first instant not in this month.</summary>
    public DateTime EndUtc => Next.StartUtc;

    public BillingMonth Next => Month == 12 ? new BillingMonth(Year + 1, 1) : new BillingMonth(Year, Month + 1);

    public BillingMonth Previous => Month == 1 ? new BillingMonth(Year - 1, 12) : new BillingMonth(Year, Month - 1);

    public int Days => DateTime.DaysInMonth(Year, Month);

    /// <summary>48 for each day of the month.</summary>
    public int HalfHourCount => Days * HalfHour.PerDay;

    /// <summary>The start of each of the month's half-hours, in order, in UTC.</summary>
    public IEnumerable<DateTime> HalfHours()
    {
        var start = StartUtc;
        for (var i = 0; i < HalfHourCount; i++)
        {
            yield return start + i * HalfHour.Length;
        }
    }

    /// <summary>Whether <paramref name="instantUtc"/> falls in this month. A non-UTC instant is refused.</summary>
    public bool Contains(DateTime instantUtc)
    {
        RequireUtc(instantUtc, nameof(instantUtc));
        return instantUtc >= StartUtc && instantUtc < EndUtc;
    }

    public override string ToString() => $"{Year:D4}-{Month:D2}";

    private static void RequireUtc(DateTime instant, string name)
    {
        if (instant.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException($"The instant's kind is {instant.Kind}; it must be in UTC.", name);
        }
    }
}
