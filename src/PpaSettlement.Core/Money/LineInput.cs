namespace PpaSettlement.Core.Money;

/// <summary>
/// One invoice line before it is priced (SPEC.md section 2, <c>InvoiceLine</c>): a site's month total of one kind, the
/// contract's tax-exclusive unit price for that kind, and the tax rate. Any caller may make one; nothing trusts it
/// before <see cref="InvoicePricing.Price"/> checks it.
/// </summary>
public sealed record LineInput(string SiteCode, LineKind Kind, long EnergyWh, decimal UnitPriceYenPerKwh, int TaxRatePercent);
