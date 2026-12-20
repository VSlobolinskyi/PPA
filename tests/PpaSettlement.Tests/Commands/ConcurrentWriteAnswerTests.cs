using PpaSettlement.Data.Commands;
using PpaSettlement.Data.Entities;
using PpaSettlement.Migrations;
using PpaSettlement.Testing;

namespace PpaSettlement.Tests.Commands;

/// <summary>The frame's answer to a SNAPSHOT update conflict, with no database: the error is built as SQL Server words it.</summary>
[Trait("Kind", "unit")]
public sealed class ConcurrentWriteAnswerTests
{
    /// <summary>
    /// A SNAPSHOT update conflict (3960) names the losing command's own record, as the frame's table declares it for
    /// each of the four commands, never the table the message names: here <c>dbo.Approvals</c>, the table the
    /// invoicing command's foreign-key check read when its delete of a draft met a committed approval. A command the
    /// table does not hold is answered with "a record". Each answer is <c>ConcurrentWrite</c> and holds none of the
    /// database's text.
    /// </summary>
    [Fact]
    public void SnapshotConflictNamesTheCommandsOwnRecord()
    {
        using var context = new SettlementDbContextFactory().CreateDbContext([]);
        var conflict = new InvalidOperationException("A transient failure.", SqlErrors.Create(3960, 16, WakeUpError.Server,
            "Snapshot isolation transaction aborted due to update conflict. You cannot use snapshot isolation to access "
            + "table 'dbo.Approvals' directly or indirectly in database 'settlement' to update, delete, or insert the row "
            + "that has been modified or deleted by another transaction."));
        var expected = new (Type Command, string Record)[]
        {
            (typeof(ReadingCommand), "the GenerationReading or ConsumptionReading record"),
            (typeof(SettlementCommand), "the SettlementRun record"),
            (typeof(InvoicingCommand), "the Invoice record"),
            (typeof(ApprovalCommand), "the Approval record"),
            (typeof(object), "a record"),
        };

        foreach (var (command, record) in expected)
        {
            var error = ConcurrentWriteAnswer.Of(conflict, context.Model, command);
            Assert.Equal((CommandErrorCode?)CommandErrorCode.ConcurrentWrite, error?.Code);
            Assert.True(error!.Message.Contains($"write of {record} lost", StringComparison.Ordinal), $"{command.Name}: {error.Message}");
            Assert.DoesNotContain("Snapshot isolation", error.Message, StringComparison.Ordinal);
            if (command != typeof(ApprovalCommand))
            {
                Assert.DoesNotContain(nameof(Approval), error.Message, StringComparison.Ordinal);
            }
        }
    }
}
