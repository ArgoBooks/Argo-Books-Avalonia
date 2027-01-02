using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>Renders each employee's Appendix 8A, the benefits in kind behind IR8A item d8, one A4 page each in IRAS's item order.</summary>
public static class SgAppendix8aPdfRenderer
{
    /// <param name="declaredOn">The declaration's date; today when not given.</param>
    public static byte[] Render(CompanyData data, IReadOnlyList<(Employee Employee, SgYearBenefits Benefits)> rows, int year, ITranslationProvider? t = null,
        DateTime? declaredOn = null)
    {
        ITranslationProvider translations = t ?? DefaultTranslationProvider.Instance;
        return SgFormPdf.Render(rows.Select(row => Form(data, row.Employee, row.Benefits, year, translations, declaredOn ?? DateTime.Today)).ToList());
    }

    /// <summary>One employee's appendix as text, one string per row with its parts joined by " | ", for tests to read.</summary>
    public static IReadOnlyList<string> Lines(CompanyData data, Employee employee, SgYearBenefits benefits, int year, ITranslationProvider? t = null,
        DateTime? declaredOn = null) =>
        SgFormPdf.Lines(Form(data, employee, benefits, year, t ?? DefaultTranslationProvider.Instance, declaredOn ?? DateTime.Today));

    private static SgForm Form(CompanyData data, Employee employee, SgYearBenefits b, int year, ITranslationProvider t, DateTime declaredOn)
    {
        SgEmployee sg = employee.Sg ?? new SgEmployee();
        SgPayrollSetup setup = data.Settings.Company.SgPayroll ?? new SgPayrollSetup();
        var sections = new List<SgFormSection>();

        if (b.Accommodation.Count == 0)
        {
            sections.Add(new SgFormSection(t.Translate("PLACE OF RESIDENCE PROVIDED BY THE EMPLOYER"),
                [new SgFormRow("1", t.Translate("Address"), t.Translate("None"))]));
        }

        for (int i = 0; i < b.Accommodation.Count; i++)
        {
            SgAccommodation a = b.Accommodation[i];
            string title = b.Accommodation.Count > 1
                ? string.Format(t.Translate("PLACE OF RESIDENCE {0} OF {1} PROVIDED BY THE EMPLOYER"), i + 1, b.Accommodation.Count)
                : t.Translate("PLACE OF RESIDENCE PROVIDED BY THE EMPLOYER");
            decimal residence = Math.Max(0m, a.RentPaidByEmployer - a.RentPaidByEmployee);

            sections.Add(new SgFormSection(title,
            [
                new("1", t.Translate("Address"), a.Address.Trim()),
                new("", t.Translate("Period of occupation"), string.Format(t.Translate("{0} to {1}"), SgFormPdf.Date(a.From), SgFormPdf.Date(a.To))),
                new("", t.Translate("Number of days"), a.Days.ToString(CultureInfo.InvariantCulture)),
                new("", t.Translate("Number of employees sharing the premises"), a.EmployeesSharing.ToString(CultureInfo.InvariantCulture)),
                // Argo Books values a residence by the rent paid, the only method IRAS's import file accepts, so the annual value items are always 0.
                new("2a", t.Translate("Annual value of the premises for the period"), Money(0m)),
                new("2b", t.Translate("Value of furniture and fittings"), Money(0m)),
                new("2c", t.Translate("Rent paid by the employer, furniture and fittings included"), Money(a.RentPaidByEmployer)),
                new("2d", t.Translate("Taxable value of the place of residence (2a + 2b, or 2c)"), Money(a.RentPaidByEmployer)),
                new("2e", t.Translate("Total rent paid by the employee"), Money(a.RentPaidByEmployee)),
                new("2f", t.Translate("Total taxable value of the place of residence (2d − 2e)"), Money(residence), Bold: true),
                new("2g", t.Translate("Utilities, telephone, suitcase, golf bag, camera and electronic gadgets"), Money(a.Utilities)),
                new("2h", t.Translate("Driver (annual cost × private mileage ÷ total mileage)"), Money(a.Driver)),
                new("2i", t.Translate("Servant, gardener or upkeep of the compound"), Money(a.Servant)),
                new("2j", t.Translate("Taxable value of utilities and housekeeping costs (2g + 2h + 2i)"), Money(a.Utilities + a.Driver + a.Servant), Bold: true),
            ]));
        }

        sections.Add(new SgFormSection(t.Translate("HOTEL ACCOMMODATION PROVIDED"),
        [
            new("3a", t.Translate("Actual cost of a hotel or a serviced apartment in a hotel building"), Money(b.HotelCost)),
            new("3b", t.Translate("Amount paid by the employee"), Money(b.HotelPaidByEmployee)),
            new("3c", t.Translate("Taxable value of hotel accommodation (3a − 3b)"), Money(Math.Max(0m, b.HotelCost - b.HotelPaidByEmployee)), Bold: true),
        ]));

        sections.Add(new SgFormSection(t.Translate("OTHERS"),
        [
            new("4a", t.Translate("Cost of home leave passages and incidental benefits for the employee and family"), Money(b.LeavePassages)),
            new("4b", t.Translate("Interest paid by the employer for the employee, or the benefit of a loan at below the market rate"), Money(b.InterestPaid)),
            new("4c", t.Translate("Insurance premiums paid by the employer"), Money(b.InsurancePremiums)),
            new("4d", t.Translate("Free or subsidised holidays, air passage included"), Money(b.Holidays)),
            new("4e", t.Translate("Educational expenses, a tutor included"), Money(b.Education)),
            new("4f", t.Translate("Entrance or transfer fees and yearly subscriptions to social or recreational clubs"), Money(b.ClubFees)),
            new("4g", t.Translate("Gains from assets sold to the employee below the open market value"), Money(b.AssetGains)),
            new("4h", t.Translate("Full cost of motor vehicles given to the employee"), Money(b.MotorVehicle)),
            new("4i", t.Translate("Car benefits"), Money(b.CarBenefit)),
            new("4j", t.Translate("Other non-monetary awards or benefits"), Money(b.OtherBenefits)),
            new("", t.Translate("Total value of benefits-in-kind (items 2 to 4), for item d8 of Form IR8A"), Money(b.Total), Bold: true),
        ]));

        sections.Add(SgFormPdf.Declaration(data, setup, declaredOn, t));

        return new SgForm(
            data.Settings.Company.Name,
            t.Translate("Appendix 8A"),
            [
                string.Format(t.Translate("Year of Assessment {0}"), year + 1),
                string.Format(t.Translate("Value of benefits-in-kind for the year ended {0}"), SgFormPdf.LongDate(new DateTime(year, 12, 31))),
            ],
            [
                new SgFormField(t.Translate("Full name as on NRIC, FIN or passport"), employee.Name.Trim()),
                new SgFormField(t.Translate("Employee's tax ref. no."), SgFormPdf.TaxReference(SgIds.TypeOf(sg), sg.IdNumber, t)),
            ],
            sections,
            t.Translate("Give this with the employee's Form IR8A. Do not send it to IRAS unless IRAS asks for it."));
    }

    // Appendix 8A amounts keep their cents; only the total that goes in IR8A d8 drops them.
    private static string Money(decimal value) => MoneyFormat.Number(value, "SGD");
}
