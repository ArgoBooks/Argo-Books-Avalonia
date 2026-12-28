using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Services;

namespace ArgoBooks.ViewModels;

/// <summary>How a status pill on the India screens is coloured, whatever its words say.</summary>
public enum IndiaTone
{
    Neutral,
    Info,
    Warning,
    Danger,
    Good
}

/// <summary>A product the sample shop sells.</summary>
public sealed record IndiaSampleProduct(string Name, decimal Price, bool IsService, string Hsn, string? GstUnit, decimal GstRate);

/// <summary>A customer of the sample shop; <paramref name="StateCode"/> is the GST state code.</summary>
public sealed record IndiaSampleCustomer(string Name, string? Gstin, string StateCode, string Kind, string? Mobile = null)
{
    public GstState State => GstStates.ByCode(StateCode)!;
}

/// <summary>A supplier of the sample shop.</summary>
public sealed record IndiaSampleSupplier(string Name, string? Gstin, string? Pan, string Note);

/// <summary>One line of an invoice: quantity times rate is the taxable value.</summary>
public sealed record IndiaSampleLine(string Description, string Hsn, decimal Quantity, string? Unit, decimal Rate, decimal GstRate)
{
    public decimal Taxable => Quantity * Rate;

    public decimal Gst => Math.Round(Taxable * GstRate / 100, 2);

    public decimal Amount => Taxable + Gst;
}

/// <summary>One table of GSTR-1, the monthly sales return.</summary>
public sealed record IndiaSalesTable(string Table, string Name, int Documents, decimal Taxable, decimal Igst, decimal Cgst, decimal Sgst);

/// <summary>A part of an employee's monthly pay, such as Basic or HRA.</summary>
public sealed record IndiaPayPart(string Name, decimal Amount);

/// <summary>An employee of the sample shop, with the monthly pay agreed.</summary>
public sealed record IndiaSampleEmployee(string Name, string Gender, string Job, DateTime Joined, IReadOnlyList<IndiaPayPart> Pay, string Note)
{
    public decimal MonthlyPay => Pay.Sum(p => p.Amount);
}

/// <summary>One employee's line of the December pay run.</summary>
public sealed record IndiaPayRunLine(string Employee, decimal Gross, decimal Pf, decimal Esi, decimal ProfessionalTax, decimal LabourWelfareFund, decimal Tds)
{
    public decimal Net => Gross - Pf - Esi - ProfessionalTax - LabourWelfareFund - Tds;
}

/// <summary>A payment owed to a government office after the December pay run.</summary>
public sealed record IndiaDue(string Office, decimal Amount, DateTime Due);

/// <summary>A bill from the carpentry contractor, and the TDS taken from it.</summary>
public sealed record IndiaContractorBill(DateTime Date, decimal Amount, decimal Tds);

/// <summary>
/// The India design's sample shop and every figure in its section 3, for the India screens to be agreed before the
/// engine is built. Each screen group keeps its own rows, flags and Fill method in its own part of this class.
/// </summary>
public partial class IndiaSampleViewModel : ViewModelBase
{
    public IndiaSampleViewModel()
    {
        FillSetup();
        FillInvoices();
        FillGstReturns();
        FillPayrollRuns();
        FillPayrollFilingsAndTax();
    }

    partial void FillSetup();

    partial void FillInvoices();

    partial void FillGstReturns();

    partial void FillPayrollRuns();

    partial void FillPayrollFilingsAndTax();

    #region The shop

    public static string CompanyName { get; } = "Deshmukh Home Furnishings";

    public static string Owner { get; } = "Anil Deshmukh";

    public static IReadOnlyList<string> AddressLines { get; } = new List<string> { "Shop 4, Prabhat Road, Erandwane", "Pune 411004, Maharashtra" };

    public static string City { get; } = "Pune";

    public static GstState State { get; } = GstStates.ByCode("27")!;

    public static string Pan { get; } = "AKXPD4821M";

    public static string Gstin { get; } = "27AKXPD4821M1ZM";

    public static string Tan { get; } = "PNED12345F";

    public static string BankName { get; } = "HDFC Bank, FC Road, Pune";

    public static string BankAccount { get; } = "50200012345678";

    public static string Ifsc { get; } = "HDFC0000123";

    public static string UpiId { get; } = "deshmukhhome@hdfcbank";

    /// <summary>The day every screen is drawn on, unless a screen says otherwise: December 2026 is the month being finished.</summary>
    public static DateTime Today { get; } = new(2027, 1, 15);

    public static decimal TurnoverLastYear { get; } = 2_40_00_000m;

    public static decimal TurnoverThisYear { get; } = 1_86_40_000m;

    /// <summary>The share of this year's turnover received by bank, UPI or card; the rest came in cash.</summary>
    public static decimal DigitalShare { get; } = 0.96m;

    public static IReadOnlyList<IndiaSampleProduct> Products { get; } = new List<IndiaSampleProduct>
    {
        new("Teak dining table, 6-seater", 38_000m, false, "9403", "NOS", 18m),
        new("Office chair, high back", 6_400m, false, "9401", "NOS", 18m),
        new("Bar stool, sheesham", 4_500m, false, "9401", "NOS", 18m),
        new("Pendant lamp, brass", 3_200m, false, "9405", "NOS", 18m),
        new("Cotton curtain panel", 1_450m, false, "6303", "NOS", 5m),
        new("Fitting and installation", 0m, true, "9987", null, 18m),
    };

    public static IReadOnlyList<IndiaSampleCustomer> Customers { get; } = new List<IndiaSampleCustomer>
    {
        new("Kothari Developers LLP", "27AAKFK3302L1ZA", "27", "Registered business"),
        new("Café Mocha Hospitality LLP", "27AAJFC8821P1ZT", "27", "Registered business", "+91 98220 45123"),
        new("Goa Coastal Resorts Pvt Ltd", "30AACCG4410H1ZB", "30", "Registered business"),
        new("Ravi Menon", null, "29", "Consumer"),
        new("Walk-in customers", null, "27", "Consumer"),
    };

    public static IReadOnlyList<IndiaSampleSupplier> Suppliers { get; } = new List<IndiaSampleSupplier>
    {
        new("Gujarat Furniture Works", "24AAGFG1180Q1Z6", null, "Inter-state purchases, so IGST"),
        new("Mahalaxmi Timber Mart", "27ABMPM5521C1ZT", null, "Timber"),
        new("Shree Sai Hardware", "27ACXPS9012D1Z6", null, "Hardware"),
        new("Pune Packaging Co.", "27AAEFP7743N1ZM", null, "Packaging"),
        new("Ahmedabad Lighting House", "24AAHFA2290R1Z4", null, "Lamps"),
        new("Shree Ganesh Interiors", null, "AWZPS7711K", "Carpentry contractor Ganesh Sutar, an individual; TDS applies"),
        new("Suresh Bhosale", null, "ALQPB3306H", "Landlord; shop rent ₹45,000 a month, GST under reverse charge, no TDS"),
        new("Adv. Kiran Pawar", null, null, "Legal fees ₹15,000 in December, reverse charge"),
        new("Joshi & Associates, Chartered Accountants", "27AAFFJ6610B1ZS", "AAFFJ6610B", "Fees ₹40,000 this year, under the TDS line"),
    };

    #endregion

    #region December's sales

    public static IReadOnlyList<IndiaSalesTable> DecemberSales { get; } = new List<IndiaSalesTable>
    {
        new("4A", "Sales to registered businesses", 9, 4_86_000m, 19_800m, 33_840m, 33_840m),
        new("5", "Sales over ₹1 lakh to consumers in other states", 1, 1_20_000m, 21_600m, 0m, 0m),
        new("7", "Other sales to consumers", 53, 7_17_000m, 5_760m, 52_225m, 52_225m),
        new("9B", "Credit and debit notes, registered", 1, -18_000m, 0m, -1_620m, -1_620m),
    };

    public static IndiaSalesTable DecemberSalesTotal { get; } = new("", "Total", 64, 13_05_000m, 47_160m, 84_445m, 84_445m);

    /// <summary>The GST on December's sales, IGST plus CGST plus SGST.</summary>
    public static decimal DecemberSalesTax { get; } = 2_16_050m;

    public static string FirstDecemberInvoice { get; } = "INV/26-27/0398";

    public static string LastDecemberInvoice { get; } = "INV/26-27/0461";

    public static string CancelledInvoice { get; } = "INV/26-27/0420";

    public static string CreditNote { get; } = "CN/26-27/0009";

    /// <summary>The invoice the credit note corrects: Kothari Developers, 2 office chairs returned and installation cut by ₹5,200.</summary>
    public static string CreditedInvoice { get; } = "INV/26-27/0412";

    /// <summary>The invoice shown in full: Café Mocha, dated 21 December, due 5 January.</summary>
    public static string SampleInvoice { get; } = "INV/26-27/0438";

    public static DateTime SampleInvoiceDate { get; } = new(2026, 12, 21);

    public static DateTime SampleInvoiceDue { get; } = new(2027, 1, 5);

    public static IReadOnlyList<IndiaSampleLine> SampleInvoiceLines { get; } = new List<IndiaSampleLine>
    {
        new("Bar stool, sheesham", "9401", 6, "NOS", 4_500m, 18m),
        new("Pendant lamp, brass", "9405", 2, "NOS", 3_200m, 18m),
        new("Fitting and installation", "9987", 1, null, 2_600m, 18m),
    };

    /// <summary>₹42,480: ₹36,000 taxable plus ₹3,240 CGST and ₹3,240 SGST.</summary>
    public static decimal SampleInvoiceTotal { get; } = 42_480m;

    #endregion

    #region December's purchases and GSTR-3B

    public static int GstR2bDocuments { get; } = 14;

    public static int GstR2bSuppliers { get; } = 8;

    public static decimal GstR2bOffered { get; } = 90_900m;

    /// <summary>The credit claimed: matched documents, at the lower figure where GSTR-2B and the books differ.</summary>
    public static decimal CreditClaimed { get; } = 88_308m;

    /// <summary>Rent ₹45,000 and legal fees ₹15,000, on which the shop pays the GST itself.</summary>
    public static decimal ReverseChargeTaxable { get; } = 60_000m;

    public static decimal ReverseChargeCgst { get; } = 5_400m;

    public static decimal ReverseChargeSgst { get; } = 5_400m;

    /// <summary>All the tax GSTR-3B settles: the sales tax plus the reverse charge.</summary>
    public static decimal GstR3bOwed { get; } = 2_26_850m;

    public static decimal GstR3bPaidWithCredit { get; } = 99_108m;

    public static decimal GstR3bCash { get; } = 1_27_742m;

    public static DateTime GstR1Filed { get; } = new(2027, 1, 10);

    public static DateTime GstR2bMade { get; } = new(2027, 1, 14);

    public static DateTime GstR3bDue { get; } = new(2027, 1, 20);

    #endregion

    #region Payroll

    public static IReadOnlyList<IndiaSampleEmployee> Employees { get; } = new List<IndiaSampleEmployee>
    {
        new("Rahul Patil", "M", "Store manager", new DateTime(2019, 6, 1),
            [new("Basic", 26_000m), new("HRA", 13_000m), new("Special allowance", 13_000m)], "PF on ₹25,000, not in the pension scheme; a manager, so no Labour Welfare Fund"),
        new("Priya Kulkarni", "F", "Interior designer", new DateTime(2024, 7, 15),
            [new("Basic", 62_500m), new("HRA", 25_000m), new("Special allowance", 37_500m)], "New tax regime, TDS ₹8,125 a month"),
        new("Sneha Joshi", "F", "Sales assistant", new DateTime(2025, 2, 1),
            [new("Basic", 10_000m), new("HRA", 4_000m), new("Special allowance", 5_500m)], "ESI covered"),
        new("Amit Shinde", "M", "Delivery driver", new DateTime(2023, 3, 10),
            [new("Basic", 9_000m), new("HRA", 3_600m), new("Conveyance", 2_000m), new("Special allowance", 3_400m)], "6 hours overtime in December; leaves on 15 January 2027"),
        new("Vikas More", "M", "Fitter", new DateTime(2021, 8, 5),
            [new("Basic", 11_000m), new("HRA", 4_400m), new("Special allowance", 6_600m)], "1 day without pay in December"),
        new("Meena Gaikwad", "F", "Helper", new DateTime(2026, 4, 1),
            [new("Basic", 9_000m), new("HRA", 2_500m), new("Special allowance", 2_500m)], ""),
    };

    public static DateTime DecemberPayDate { get; } = new(2026, 12, 31);

    public static IReadOnlyList<IndiaPayRunLine> DecemberPayRun { get; } = new List<IndiaPayRunLine>
    {
        new("Rahul Patil", 52_000m, 3_000m, 0m, 200m, 0m, 0m),
        new("Priya Kulkarni", 1_25_000m, 3_000m, 0m, 200m, 25m, 8_125m),
        new("Sneha Joshi", 19_500m, 1_860m, 117m, 0m, 25m, 0m),
        new("Amit Shinde", 18_715m, 1_488m, 93m, 200m, 25m, 0m),
        new("Vikas More", 21_290m, 2_044m, 128m, 200m, 25m, 0m),
        new("Meena Gaikwad", 14_000m, 1_380m, 87m, 0m, 25m, 0m),
    };

    public static IndiaPayRunLine DecemberPayRunTotal { get; } = new("Total", 2_50_505m, 12_772m, 425m, 800m, 125m, 8_125m);

    public static decimal EmployerPension { get; } = 4_701m;

    public static decimal EmployerPf { get; } = 8_071m;

    public static decimal EmployerEdli { get; } = 532m;

    public static decimal EmployerPfAdmin { get; } = 532m;

    public static decimal EmployerEsi { get; } = 1_835m;

    public static decimal EmployerLabourWelfareFund { get; } = 375m;

    /// <summary>The employer's share on top of gross pay: PF ₹12,772, EDLI, PF admin, ESI and Labour Welfare Fund.</summary>
    public static decimal EmployerShare { get; } = 16_046m;

    public static decimal DecemberPayCost { get; } = 2_66_551m;

    /// <summary>What December's pay run owes the government offices, ₹38,293 in all.</summary>
    public static IReadOnlyList<IndiaDue> DecemberPayDues { get; } = new List<IndiaDue>
    {
        new("EPFO", 26_608m, new DateTime(2027, 1, 15)),
        new("ESIC", 2_260m, new DateTime(2027, 1, 15)),
        new("Income Tax", 8_125m, new DateTime(2027, 1, 7)),
        new("Labour Welfare Fund, Maharashtra", 500m, new DateTime(2027, 1, 15)),
        new("Professional Tax", 800m, new DateTime(2027, 3, 15)),
    };

    #endregion

    #region TDS and income tax

    /// <summary>Shree Ganesh Interiors' bills this year; December's TDS includes ₹250 caught up from November's bill.</summary>
    public static IReadOnlyList<IndiaContractorBill> ContractorBills { get; } = new List<IndiaContractorBill>
    {
        new(new DateTime(2026, 10, 18), 45_000m, 450m),
        new(new DateTime(2026, 11, 25), 25_000m, 0m),
        new(new DateTime(2026, 12, 22), 38_000m, 630m),
    };

    public static decimal ContractorDecemberPaid { get; } = 37_370m;

    public static decimal PresumptiveProfitSoFar { get; } = 11_33_312m;

    public static decimal BooksProfitSoFar { get; } = 18_72_000m;

    public static decimal PresumptiveProfitFullYear { get; } = 15_20_000m;

    /// <summary>The year's tax under the new regime, all due as advance tax by 15 March.</summary>
    public static decimal IncomeTaxFullYear { get; } = 1_12_320m;

    public static DateTime AdvanceTaxDue { get; } = new(2027, 3, 15);

    #endregion

    #region Writing figures

    /// <summary>A rupee amount with paise and lakh grouping: ₹1,27,742.00.</summary>
    public static string Rupees(decimal amount) => CurrencyInfo.FormatAmount(amount, "INR");

    /// <summary>A rupee amount in whole rupees, as stat cards show it: ₹1,27,742.</summary>
    public static string RupeesWhole(decimal amount) => MoneyFormat.Format(amount, "INR", "₹", 0);

    /// <summary>An amount in a table whose heading says it is in rupees: 4,86,000.00.</summary>
    public static string Amount(decimal amount) => MoneyFormat.Number(amount, "INR");

    public static string InWords(decimal amount) => IndianNumbers.InWords(amount);

    /// <summary>A date as Indian invoices, payslips and returns print it: 21-12-2026.</summary>
    public static string DocumentDate(DateTime date) => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    /// <summary>A short date for a screen: 15 Jan 2027.</summary>
    public static string ShortDate(DateTime date) => date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    #endregion
}
