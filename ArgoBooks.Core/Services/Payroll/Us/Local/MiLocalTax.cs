using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Michigan's city income taxes on wages: a resident rate on a resident's pay and a non-resident rate on pay earned in the city.</summary>
public sealed class MiLocalTax : IUsLocalTax
{
    private const string DetroitId = "MI-DETROIT";
    private const decimal PredominantShare = 25m;
    private const string CertificateKey = "dw4";

    public string State => "MI";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(CertificateKey, "City certificate (DW-4) on file", UsStateFormFieldKind.Toggle,
            Help: "Detroit's employee withholding certificate (Form 5527). Without it, Detroit tax is withheld at the resident rate on all pay with no exemptions."),
        new UsStateFormField("exemptions", "City income tax exemptions", UsStateFormFieldKind.Count,
            Help: "The number of personal and dependency exemptions on the employee's city certificate, such as Detroit's DW-4 (Form 5527)."),
        new UsStateFormField("workPercent", "Share of pay earned in the work city", UsStateFormFieldKind.Percent,
            Help: "For an employee who lives outside the work city, the percent of their pay from this employer earned there. Leave blank for 100."),
    ];

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input)
    {
        var lines = new List<UsTaxLine>();
        List<UsLocalAreaRates> homeAreas = input.HomeAreas.ToList();
        bool certified = input.Form?.Toggle(CertificateKey) == true;
        decimal exemptions = Math.Max(0m, input.Form?.Number("exemptions") ?? 0m);
        decimal share = WorkShare(input.Form);

        var workLines = new List<UsTaxLine>();
        foreach (UsLocalAreaRates work in input.WorkAreas.Where(w => homeAreas.All(h => h.Id != w.Id)))
        {
            // Without Detroit's certificate the whole pay is taxed at the resident rate with no exemptions.
            if (work.Id == DetroitId && !certified)
            {
                workLines.Add(Line(input, work, work.ResidentRate, 1m, 0m));
                continue;
            }

            if (share < PredominantShare)
            {
                continue;
            }

            workLines.Add(Line(input, work, work.NonresidentRate, share / 100m, exemptions));
        }

        foreach (UsLocalAreaRates home in homeAreas)
        {
            if (home.Id != DetroitId)
            {
                lines.Add(Line(input, home, home.ResidentRate, 1m, exemptions));
                continue;
            }

            UsTaxLine detroit = Line(input, home, home.ResidentRate, 1m, certified ? exemptions : 0m);
            if (certified)
            {
                // A certified Detroit resident is charged Detroit's tax less the other city's tax withheld on the same pay.
                detroit.Employee = Math.Max(0m, detroit.Employee - workLines.Where(l => l.TaxableWages > 0m).Sum(l => l.Employee));
            }

            lines.Add(detroit);
        }

        lines.AddRange(workLines);
        return lines.Where(l => l.TaxableWages > 0m).ToList();
    }

    private static decimal WorkShare(UsStateForm? form)
    {
        if (form == null || !form.Fields.TryGetValue("workPercent", out string? text) || string.IsNullOrWhiteSpace(text))
        {
            return 100m;
        }

        return Math.Clamp(form.Number("workPercent"), 0m, 100m);
    }

    private static UsTaxLine Line(UsLocalTaxInput input, UsLocalAreaRates area, decimal rate, decimal share, decimal exemptions)
    {
        decimal perExemption = Money(Exemption(area) / Math.Max(input.PayPeriodsPerYear, 1));
        decimal regular = Math.Max(0m, input.Wages * share - exemptions * perExemption);
        decimal taxable = regular + input.SupplementalWages * share;
        string collector = input.Rates.Collectors
            .FirstOrDefault(c => string.Equals(c.Id, area.CollectorId, StringComparison.OrdinalIgnoreCase))?.Name ?? area.CollectorId;

        return new UsTaxLine
        {
            Code = UsTaxCodes.Local(area.Id),
            Name = $"{area.Name} income tax",
            AgencyId = UsTaxCodes.LocalAgency(area.CollectorId),
            AgencyName = collector,
            Employee = Money(taxable * rate),
            TaxableWages = Money(taxable),
        };
    }

    private static decimal Exemption(UsLocalAreaRates area) =>
        area.Parameters.ValueKind == JsonValueKind.Object && area.Parameters.TryGetProperty("exemption", out JsonElement value)
            ? value.GetDecimal()
            : 0m;

    private static decimal Money(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
