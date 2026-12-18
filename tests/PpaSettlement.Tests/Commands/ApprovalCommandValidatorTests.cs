using PpaSettlement.Data.Commands;

namespace PpaSettlement.Tests.Commands;

/// <summary>
/// The approval command's input, through the commands' validation step as the pipeline runs it, with no database: a
/// refused command never reaches its handler.
/// </summary>
[Trait("Kind", "unit")]
public sealed class ApprovalCommandValidatorTests
{
    private static readonly Guid Tenant = Guid.Parse("6f1c2a52-0f7e-4d8e-9a43-3b1d7f0c5e21");
    private static readonly Guid Invoice = Guid.Parse("0b9e4d1a-7c35-4f62-8e1b-5a2c9d3f7e40");

    /// <summary>
    /// SPEC.md rule I3: "The approver's name is 1 to 200 characters and not only white space; another fails with
    /// <c>InvalidInput</c> and writes nothing." An empty name, a name of spaces, a name of one ideographic space
    /// (U+3000, white space too) and a 201-character name are each refused <c>InvalidInput</c>, naming
    /// <c>ApprovedBy</c>, before the handler runs; a 200-character name and a one-character name pass. A character is
    /// a UTF-16 code unit.
    /// </summary>
    [Fact]
    public async Task ApprovalInputRefused()
    {
        foreach (var name in new[] { "", "   ", "　", new string('a', 201) })
        {
            var refused = await ValidateAsync(new ApprovalCommand(Tenant, Invoice, name));
            Assert.False(refused.HandlerRan, $"A name of {name.Length} characters reached the handler.");
            Assert.Equal((CommandErrorCode?)CommandErrorCode.InvalidInput, refused.Result.Error?.Code);
            // Ignoring case: FluentValidation's property-name resolver is process-wide, and the API's host, which other
            // tests in this process start, sets it to camel case.
            Assert.Contains(nameof(ApprovalCommand.ApprovedBy), refused.Result.Error!.Message, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var name in new[] { new string('a', 200), "A" })
        {
            var passed = await ValidateAsync(new ApprovalCommand(Tenant, Invoice, name));
            Assert.True(passed.HandlerRan, passed.Result.ToString());
        }
    }

    /// <summary>
    /// A copy of the command made with <c>with</c> is a new command: it keeps the tenant, the invoice and the name, and
    /// has a new, non-empty write key, so its approval is a write of its own.
    /// </summary>
    [Fact]
    public void ApprovalCopyDrawsANewWriteKey()
    {
        var command = new ApprovalCommand(Tenant, Invoice, "Approver A (synthetic)");

        var copy = command with { };

        Assert.Equal((Tenant, Invoice, "Approver A (synthetic)"), (copy.TenantId, copy.InvoiceId, copy.ApprovedBy));
        Assert.NotEqual(Guid.Empty, copy.WriteKey);
        Assert.NotEqual(command.WriteKey, copy.WriteKey);
    }

    private static async Task<(CommandResult<Guid> Result, bool HandlerRan)> ValidateAsync(ApprovalCommand command)
    {
        var behavior = new CommandValidationBehavior<ApprovalCommand, CommandResult<Guid>>([new ApprovalCommandValidator()]);
        var ran = false;
        var result = await behavior.Handle(command, _ =>
        {
            ran = true;
            return Task.FromResult<CommandResult<Guid>>(command.WriteKey);
        }, TestContext.Current.CancellationToken);
        return (result, ran);
    }
}
