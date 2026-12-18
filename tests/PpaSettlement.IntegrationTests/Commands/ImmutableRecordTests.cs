using Microsoft.EntityFrameworkCore;
using PpaSettlement.Data;
using PpaSettlement.Data.Commands;
using static PpaSettlement.IntegrationTests.Commands.MonthOfReadings;

namespace PpaSettlement.IntegrationTests.Commands;

/// <summary>
/// The context's save guard (SPEC.md rules I4 and I6, section 2's <c>Approval</c>): an issued invoice's rows and a
/// settlement run's rows are refused any update or delete through the change tracker, on a context scoped to their
/// tenant and on one with no tenant; a draft's rows stay writable.
/// </summary>
[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class ImmutableRecordTests(SqlServerFixture sql)
{
    /// <summary>
    /// Rule I4: "an invoice with an approval, its lines, its tax lines and the approval are never ... deleted". A draft
    /// issued through the approval command; removing the invoice, one of its lines, its tax line or its approval, and
    /// saving, is refused with <see cref="ImmutableRecordException"/> naming the record, whether the context is scoped
    /// to the tenant or has none, and every table's state is unchanged.
    /// </summary>
    [Theory]
    [InlineData(nameof(Invoice), true)]
    [InlineData(nameof(Invoice), false)]
    [InlineData(nameof(InvoiceLine), true)]
    [InlineData(nameof(InvoiceLine), false)]
    [InlineData(nameof(InvoiceTaxLine), true)]
    [InlineData(nameof(InvoiceTaxLine), false)]
    [InlineData(nameof(Approval), true)]
    [InlineData(nameof(Approval), false)]
    public async Task IssuedInvoiceCannotBeDeleted(string record, bool scoped)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "imm_del", cancel);
        var a = Seeded.Tenant("tenant-a");
        var issued = await IssuedAsync(database, a, cancel);
        var row = await RowAsync(database, a, record, issued.Invoice, cancel);
        var before = await database.TableStatesAsync(cancel);

        await using var context = database.NewContext(scoped ? a.Id : null);
        context.Remove(row);
        var refused = await Assert.ThrowsAsync<ImmutableRecordException>(() => context.SaveChangesAsync(cancel));

        Assert.Equal(record, refused.Record);
        Assert.Contains("rule I4", refused.Message, StringComparison.Ordinal);
        Assert.Equal(before, await database.TableStatesAsync(cancel));
    }

    /// <summary>
    /// Rule I4: "never updated". The issued invoice's <c>TotalYen</c>, a line's <c>AmountYen</c>, the tax line's
    /// <c>TaxYen</c> and the approval's <c>ApprovedBy</c>, each changed and saved alone, are refused. So is a change to
    /// a draft's line saved together with an <c>Approval</c> of that draft: the save that issues the invoice cannot
    /// change it. Every table's state is unchanged.
    /// </summary>
    [Theory]
    [InlineData(nameof(Invoice))]
    [InlineData(nameof(InvoiceLine))]
    [InlineData(nameof(InvoiceTaxLine))]
    [InlineData(nameof(Approval))]
    [InlineData("line with its approval")]
    public async Task IssuedInvoiceRowsCannotBeUpdated(string change)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "imm_upd", cancel);
        var a = Seeded.Tenant("tenant-a");
        var withItsApproval = change == "line with its approval";
        var invoice = withItsApproval ? (await DraftAsync(database, a, cancel)).Invoice : (await IssuedAsync(database, a, cancel)).Invoice;
        var before = await database.TableStatesAsync(cancel);

        await using var context = database.NewContext(a.Id);
        switch (change)
        {
            case nameof(Invoice):
                (await context.Invoices.SingleAsync(i => i.Id == invoice, cancel)).TotalYen += 1;
                break;
            case nameof(InvoiceLine):
                (await context.InvoiceLines.FirstAsync(l => l.InvoiceId == invoice, cancel)).AmountYen += 1;
                break;
            case nameof(InvoiceTaxLine):
                (await context.InvoiceTaxLines.SingleAsync(t => t.InvoiceId == invoice, cancel)).TaxYen += 1;
                break;
            case nameof(Approval):
                (await context.Approvals.SingleAsync(x => x.InvoiceId == invoice, cancel)).ApprovedBy = "Approver B (synthetic)";
                break;
            default:
                (await context.InvoiceLines.FirstAsync(l => l.InvoiceId == invoice, cancel)).AmountYen += 1;
                context.Approvals.Add(new Approval
                {
                    Id = Guid.NewGuid(),
                    TenantId = a.Id,
                    InvoiceId = invoice,
                    ApprovedBy = "Approver A (synthetic)",
                    ApprovedAtUtc = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc),
                });
                break;
        }
        var refused = await Assert.ThrowsAsync<ImmutableRecordException>(() => context.SaveChangesAsync(cancel));

        Assert.Equal(withItsApproval ? nameof(InvoiceLine) : change, refused.Record);
        Assert.Equal(before, await database.TableStatesAsync(cancel));
    }

    /// <summary>
    /// Rule I6: "a run and its intervals and allocations are written once". A run (one an issued invoice prices), one
    /// of its intervals and one of its allocations, each updated and each deleted on a context scoped to the tenant,
    /// are refused with <see cref="ImmutableRecordException"/> naming the record, and every table's state is
    /// unchanged.
    /// </summary>
    [Theory]
    [InlineData(nameof(SettlementRun), false)]
    [InlineData(nameof(SettlementRun), true)]
    [InlineData(nameof(SettlementInterval), false)]
    [InlineData(nameof(SettlementInterval), true)]
    [InlineData(nameof(Allocation), false)]
    [InlineData(nameof(Allocation), true)]
    public async Task RunRowsCannotBeChanged(string record, bool delete)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "imm_run", cancel);
        var a = Seeded.Tenant("tenant-a");
        var (run, _) = await IssuedAsync(database, a, cancel);
        var before = await database.TableStatesAsync(cancel);

        await using var context = database.NewContext(a.Id);
        object row = record switch
        {
            nameof(SettlementRun) => await context.SettlementRuns.SingleAsync(r => r.Id == run, cancel),
            nameof(SettlementInterval) => await context.SettlementIntervals.FirstAsync(i => i.SettlementRunId == run, cancel),
            _ => await context.Allocations.FirstAsync(x => x.SettlementRunId == run, cancel),
        };
        if (delete)
        {
            context.Remove(row);
        }
        else
        {
            switch (row)
            {
                case SettlementRun r:
                    r.GenerationWh += 1;
                    break;
                case SettlementInterval i:
                    i.SurplusWh += 1;
                    break;
                case Allocation x:
                    x.PpaWh += 1;
                    break;
            }
        }
        var refused = await Assert.ThrowsAsync<ImmutableRecordException>(() => context.SaveChangesAsync(cancel));

        Assert.Equal(record, refused.Record);
        Assert.Contains("rule I6", refused.Message, StringComparison.Ordinal);
        Assert.Equal(before, await database.TableStatesAsync(cancel));
    }

    /// <summary>
    /// Rule I4: "Before approval, the invoicing command may delete its own draft". The guard refuses only an issued
    /// invoice's rows: a draft's line updated and saved is accepted, and reads back changed.
    /// </summary>
    [Fact]
    public async Task DraftRowsStayWritable()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "imm_draft", cancel);
        var a = Seeded.Tenant("tenant-a");
        var (_, invoice) = await DraftAsync(database, a, cancel);
        Guid line;
        decimal amount;
        await using (var context = database.NewContext(a.Id))
        {
            var row = await context.InvoiceLines.FirstAsync(l => l.InvoiceId == invoice, cancel);
            row.AmountYen += 1;
            (line, amount) = (row.Id, row.AmountYen);
            Assert.Equal(1, await context.SaveChangesAsync(cancel));
        }

        await using var read = database.NewContext(a.Id);
        Assert.Equal(amount, (await read.InvoiceLines.AsNoTracking().SingleAsync(l => l.Id == line, cancel)).AmountYen);
    }

    /// <summary>The row of <paramref name="record"/> of the issued invoice, read untracked, for a context to remove.</summary>
    private static async Task<object> RowAsync(
        TestDatabase database, Seeded.TenantIds tenant, string record, Guid invoice, CancellationToken cancel)
    {
        await using var read = database.NewContext(tenant.Id);
        return record switch
        {
            nameof(Invoice) => await read.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoice, cancel),
            nameof(InvoiceLine) => await read.InvoiceLines.AsNoTracking().FirstAsync(l => l.InvoiceId == invoice, cancel),
            nameof(InvoiceTaxLine) => await read.InvoiceTaxLines.AsNoTracking().SingleAsync(t => t.InvoiceId == invoice, cancel),
            _ => await read.Approvals.AsNoTracking().SingleAsync(x => x.InvoiceId == invoice, cancel),
        };
    }

    /// <summary>The tenant's November drafted (<see cref="DraftAsync"/>) and issued through the approval command.</summary>
    private static async Task<(Guid Run, Guid Invoice)> IssuedAsync(
        TestDatabase database, Seeded.TenantIds tenant, CancellationToken cancel)
    {
        var draft = await DraftAsync(database, tenant, cancel);
        await using var host = new CommandHost(database);
        var approved = await host.SendAsync(new ApprovalCommand(tenant.Id, draft.Invoice, "Approver A (synthetic)"), cancel);
        Assert.True(approved.Succeeded, approved.ToString());
        return draft;
    }
}
