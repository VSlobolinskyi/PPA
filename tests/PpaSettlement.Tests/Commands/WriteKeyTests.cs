using PpaSettlement.Data.Commands;

namespace PpaSettlement.Tests.Commands;

/// <summary>The commands' write key: the command draws it, and no caller can set it.</summary>
[Trait("Kind", "unit")]
public sealed class WriteKeyTests
{
    private static readonly Guid Tenant = Guid.Parse("6f1c2a52-0f7e-4d8e-9a43-3b1d7f0c5e21");
    private static readonly Guid Id = Guid.Parse("0b9e4d1a-7c35-4f62-8e1b-5a2c9d3f7e40");

    /// <summary>
    /// Rule T2: a key a caller chose could be another tenant's row id, and the command's answer would tell that caller
    /// the id exists there. So <c>WriteKey</c> has no set method on any command that carries one (an <c>init</c>
    /// accessor is a set method too, so it is refused as well), and a new command's key is drawn, never empty.
    /// </summary>
    [Fact]
    public void WriteKeyIsTheCommandsOwn()
    {
        Assert.Null(typeof(ReadingCommand).GetProperty(nameof(ReadingCommand.WriteKey))!.SetMethod);
        Assert.Null(typeof(SettlementCommand).GetProperty(nameof(SettlementCommand.WriteKey))!.SetMethod);
        Assert.Null(typeof(ApprovalCommand).GetProperty(nameof(ApprovalCommand.WriteKey))!.SetMethod);

        var reading = new ReadingCommand(Tenant, [new(ReadingSource.Plant, Id, new DateTime(2026, 11, 10, 3, 0, 0, DateTimeKind.Utc), 1)]);
        var settlement = new SettlementCommand(Tenant, Id, new DateOnly(2026, 11, 1));
        var approval = new ApprovalCommand(Tenant, Id, "Approver A (synthetic)");
        Assert.NotEqual(Guid.Empty, reading.WriteKey);
        Assert.NotEqual(Guid.Empty, settlement.WriteKey);
        Assert.NotEqual(Guid.Empty, approval.WriteKey);
    }
}
