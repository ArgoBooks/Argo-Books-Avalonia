using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>West Virginia's local taxes on wages: the city service fees of Huntington, Morgantown, Parkersburg and Wheeling, a flat dollar amount for each calendar week worked in the city.</summary>
public sealed class WvLocalTax : IUsLocalTax
{
    private const decimal WeeksPerYear = 52m;

    public const string PriorPaymentKey = "priorPayment";

    public string State => "WV";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(PriorPaymentKey, "City service fee already paid through another employer", UsStateFormFieldKind.Toggle,
            Help: "Tick this when the employee gave you a signed prior payment form, so no fee is withheld here."),
    ];

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        // Only the city worked in charges the fee, and nothing is owed for a period with no pay.
        if (input.WorkAreas.Count == 0 || input.Wages + input.SupplementalWages <= 0m || input.Form?.Toggle(PriorPaymentKey) == true)
        {
            return [];
        }

        // A pay period covers 52 weeks divided by the periods in the year, which is the computed fee the cities let an employer withhold.
        decimal weeks = WeeksPerYear / Math.Max(input.PayPeriodsPerYear, 1);

        return input.WorkAreas
            .Where(a => a.FlatAmount is > 0m)
            .Select(a => new UsTaxLine
            {
                Code = UsTaxCodes.Local(a.Id),
                Name = $"{a.Name} city service fee",
                AgencyId = UsTaxCodes.LocalAgency(a.CollectorId),
                AgencyName = CollectorName(input.Rates, a),
                Employee = Math.Round(a.FlatAmount!.Value * weeks, 2, MidpointRounding.AwayFromZero),
            })
            .ToList();
    }

    private static string CollectorName(UsPayrollRateTable rates, UsLocalAreaRates area) =>
        rates.Collectors.FirstOrDefault(c => string.Equals(c.Id, area.CollectorId, StringComparison.OrdinalIgnoreCase))?.Name ?? area.CollectorId;
}
