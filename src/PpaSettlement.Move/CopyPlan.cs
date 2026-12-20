using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using PpaSettlement.Core;
using PpaSettlement.Data;
using PpaSettlement.Data.Entities;

namespace PpaSettlement.Move;

/// <summary>
/// One table of the copy: its columns, its key, the foreign-key columns written in a second pass because they close a
/// cycle (<see cref="Deferred"/>), and the columns the first pass writes with a fixed value so the table's check
/// constraint holds while those keys are empty (<see cref="Substitutes"/>).
/// </summary>
internal sealed record CopyTable(
    string Schema,
    string Name,
    IReadOnlyList<string> Columns,
    IReadOnlyList<string> Key,
    IReadOnlyList<string> Deferred,
    IReadOnlyDictionary<string, int> Substitutes)
{
    /// <summary>The table's name, schema and all, bracketed for T-SQL.</summary>
    public string Quoted => $"{Sql.Bracket(Schema)}.{Sql.Bracket(Name)}";
}

/// <summary>
/// The tables the copy writes and their order, read from the EF Core model, never from a list kept by hand: every table
/// of the model, each after the tables its foreign keys name. A cycle of foreign keys has no such order; it is broken at
/// its keys that hold a nullable column. SQL Server checks no part of a composite foreign key while one of its columns
/// is null, so the first pass writes those nullable columns empty, and the key's other columns as they are, and the
/// second pass sets them, once every row exists. Today the model has two: <c>Contract</c>'s key on (<c>Id</c>,
/// <c>RemainderSiteId</c>) to its own sites, since a contract names its designated site and a site names its contract,
/// and <c>Invoice</c>'s key on (<c>TenantId</c>, <c>CorrectsInvoiceId</c>), an invoice naming the invoice it corrects;
/// the deferred columns are <c>RemainderSiteId</c> and <c>CorrectsInvoiceId</c>. The contract's check constraint allows
/// an empty site only with <c>LargestRemainder</c>, so the first pass writes that mode, as the seed job does, and the
/// second pass sets the mode and the site together.
/// </summary>
internal sealed class CopyPlan
{
    /// <summary>
    /// The check constraints the copy knows how to satisfy while a deferred key is empty: the constraint's name, the
    /// column the first pass writes with a fixed value, and that value.
    /// </summary>
    private static readonly Dictionary<string, (string Column, int Value)> KnownConstraints = new(StringComparer.Ordinal)
    {
        ["CK_Contracts_RemainderSite"] = (nameof(Contract.RemainderMode), (int)RemainderMode.LargestRemainder),
    };

    private CopyPlan(IReadOnlyList<CopyTable> tables) => Tables = tables;

    /// <summary>The tables in the order the first pass writes them.</summary>
    public IReadOnlyList<CopyTable> Tables { get; }

    /// <summary>
    /// The plan for <paramref name="context"/>'s model. It fails, before anything is written, when a cycle of foreign
    /// keys has no key with a nullable column, or when a table whose key is deferred has a check constraint the copy
    /// does not know.
    /// </summary>
    public static CopyPlan For(SettlementDbContext context)
    {
        var model = context.GetService<IDesignTimeModel>().Model;
        var defaultSchema = model.GetDefaultSchema() ?? "dbo";
        var tables = model.GetRelationalModel().Tables.OrderBy(t => t.Name, StringComparer.Ordinal).ToList();
        var edges = tables
            .SelectMany(t => t.ForeignKeyConstraints.Select(fk => (Dependent: t, Principal: fk.PrincipalTable, Key: fk)))
            .ToList();

        // A key closes a cycle when its principal reaches its dependent again, or names the dependent's own table. One
        // that holds a nullable column is deferred: with that column empty, SQL Server checks none of the key.
        var deferred = edges
            .Where(e => e.Dependent == e.Principal || Reaches(e.Principal, e.Dependent, edges))
            .Where(e => e.Key.Columns.Any(c => c.IsNullable))
            .ToList();
        var ordering = edges.Except(deferred).ToList();

        var ordered = new List<ITable>();
        var left = new List<ITable>(tables);
        while (left.Count > 0)
        {
            var ready = left.FirstOrDefault(t => ordering.All(e => e.Dependent != t || ordered.Contains(e.Principal)));
            if (ready is null)
            {
                throw new MoveException(
                    "The model's foreign keys form a cycle with no key holding a nullable column, which no order of " +
                    "inserts can satisfy: " +
                    string.Join(", ", left.Select(t => t.Name)));
            }
            ordered.Add(ready);
            left.Remove(ready);
        }

        return new CopyPlan(ordered.Select(table =>
        {
            // Only a deferred key's nullable columns are written empty; its other columns are the row's own, written in
            // the first pass (a contract's Id, an invoice's TenantId).
            var deferredColumns = deferred
                .Where(e => e.Dependent == table)
                .SelectMany(e => e.Key.Columns.Where(c => c.IsNullable).Select(c => c.Name))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var substitutes = new Dictionary<string, int>(StringComparer.Ordinal);
            if (deferredColumns.Count > 0)
            {
                foreach (var check in table.CheckConstraints)
                {
                    var name = check.Name ?? check.ModelName;
                    if (!KnownConstraints.TryGetValue(name, out var substitute))
                    {
                        throw new MoveException(
                            $"The copy writes {table.Name} across a cycle of foreign keys, with {string.Join(", ", deferredColumns)} " +
                            $"empty at first, and does not know a value that keeps its check constraint {name} true meanwhile.");
                    }
                    substitutes[substitute.Column] = substitute.Value;
                }
            }
            return new CopyTable(
                table.Schema ?? defaultSchema,
                table.Name,
                table.Columns.Select(c => c.Name).ToList(),
                table.PrimaryKey?.Columns.Select(c => c.Name).ToList()
                    ?? throw new MoveException($"The table {table.Name} has no primary key, which the second pass needs."),
                deferredColumns,
                substitutes);
        }).ToList());
    }

    private static bool Reaches(
        ITable from, ITable to, IReadOnlyList<(ITable Dependent, ITable Principal, IForeignKeyConstraint Key)> edges)
    {
        var seen = new HashSet<ITable> { from };
        var next = new Queue<ITable>([from]);
        while (next.TryDequeue(out var table))
        {
            if (table == to)
            {
                return true;
            }
            foreach (var edge in edges.Where(e => e.Dependent == table && seen.Add(e.Principal)))
            {
                next.Enqueue(edge.Principal);
            }
        }
        return false;
    }
}

/// <summary>
/// A failure the copy job raises itself, whose message names tables, columns and migrations from the model only, never a
/// row's value: the one kind of exception whose message the job prints.
/// </summary>
internal sealed class MoveException(string message) : Exception(message);

/// <summary>T-SQL quoting for names that come from the model, never from input.</summary>
internal static class Sql
{
    /// <summary>The name bracketed as <c>QUOTENAME</c> would.</summary>
    public static string Bracket(string name) => "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";
}
