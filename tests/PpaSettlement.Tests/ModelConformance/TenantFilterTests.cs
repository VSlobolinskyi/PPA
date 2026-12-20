using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using PpaSettlement.Data;
using PpaSettlement.Data.Entities;
using PpaSettlement.Migrations;

namespace PpaSettlement.Tests.ModelConformance;

[Trait("Kind", "model-conformance")]
public sealed class TenantFilterTests
{
    /// <summary>
    /// Rule T1's mechanism: every entity of the model with a <c>TenantId</c> has a query filter comparing its own
    /// <c>TenantId</c> with the context's <c>CurrentTenantId</c>, and <c>Tenant</c>, which has none, has no filter.
    /// Read from the model, so a record added later without the filter fails here.
    /// </summary>
    [Fact]
    public void EveryTenantOwnedRecordIsFiltered()
    {
        using var context = new SettlementDbContextFactory().CreateDbContext([]);
        var model = context.GetService<IDesignTimeModel>().Model;

        var owned = model.GetEntityTypes().Where(e => e.FindProperty(nameof(Customer.TenantId)) is not null).ToList();
        Assert.Equal(14, owned.Count);

        var wrong = new List<string>();
        foreach (var entity in owned)
        {
            var filters = entity.GetDeclaredQueryFilters().ToList();
            if (!filters.Any(f => f.Expression is { } lambda && ReadsTenant(lambda)))
            {
                wrong.Add($"{entity.ClrType.Name}: no query filter of TenantId on CurrentTenantId");
            }
        }

        var tenant = model.FindEntityType(typeof(Tenant));
        Assert.NotNull(tenant);
        if (tenant.GetDeclaredQueryFilters().Count != 0)
        {
            wrong.Add("Tenant: a query filter, though it has no TenantId");
        }

        Assert.True(wrong.Count == 0, "Tenant filters (rule T1):" + Environment.NewLine + string.Join(Environment.NewLine, wrong));
    }

    /// <summary>Whether the filter is <c>record.TenantId == context.CurrentTenantId</c>, in either order.</summary>
    private static bool ReadsTenant(LambdaExpression filter)
    {
        if (filter.Body is not BinaryExpression { NodeType: ExpressionType.Equal } equal || filter.Parameters is not [var record])
        {
            return false;
        }
        var left = Unwrap(equal.Left);
        var right = Unwrap(equal.Right);
        return (IsRecordTenant(left, record) && IsCurrentTenant(right)) || (IsRecordTenant(right, record) && IsCurrentTenant(left));
    }

    private static Expression Unwrap(Expression expression) =>
        expression is UnaryExpression { NodeType: ExpressionType.Convert } convert ? convert.Operand : expression;

    private static bool IsRecordTenant(Expression expression, ParameterExpression record) =>
        expression is MemberExpression { Member.Name: nameof(Customer.TenantId) } member && member.Expression == record;

    private static bool IsCurrentTenant(Expression expression) =>
        expression is MemberExpression { Member.Name: nameof(SettlementDbContext.CurrentTenantId) } member
        && member.Member.DeclaringType == typeof(SettlementDbContext);
}
