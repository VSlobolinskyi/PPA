using MediatR;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Api.Infrastructure.Pipeline;
using PpaSettlement.Data;

namespace PpaSettlement.Api.Features.Customers;

/// <summary>The route tenant's customers. The tenant is the route's, through the context's tenant filter.</summary>
public sealed class CustomersQuery : IRequest<IReadOnlyList<CustomerItem>>;

/// <summary>One customer as the route answers it.</summary>
public sealed record CustomerItem(Guid Id, string Code, string Name);

/// <summary>
/// Reads the customers through the request's <see cref="SettlementDbContext"/>, which the route's tenant scopes (rule
/// T1), ordered by code.
/// </summary>
public sealed class CustomersHandler(SettlementDbContext context) : IRequestHandler<CustomersQuery, IReadOnlyList<CustomerItem>>
{
    public async Task<IReadOnlyList<CustomerItem>> Handle(CustomersQuery request, CancellationToken cancellationToken) =>
        await context.Customers.AsNoTracking()
            .OrderBy(c => c.Code)
            .Select(c => new CustomerItem(c.Id, c.Code, c.Name))
            .ToListAsync(cancellationToken);
}

/// <summary><c>GET /t/{key}/customers</c>: 200 with the tenant's customers; 404 for a key no tenant has.</summary>
public sealed class CustomersEndpoint : MediatorEndpointWithoutInput<CustomersQuery, IReadOnlyList<CustomerItem>>
{
    public override void Configure()
    {
        // Below /t/{key}/, the data routes' group, which applies the per-address limit; {key} is
        // RouteTenancy.KeyParameter, the segment the tenant is resolved from.
        Get("/customers");
        Group<DataRoutes>();
        AllowAnonymous();
    }
}
