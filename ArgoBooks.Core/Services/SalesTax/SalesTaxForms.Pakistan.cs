using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>Pakistan's monthly sales tax return, STR-7, in the edition SRO 2271(I)/2026 substituted, with the rows a trader fills.</summary>
public static partial class SalesTaxForms
{
    private const string FurtherTaxCode = "PK:standard-further";

    /// <summary>How far back a credit carried from one month to the next is followed.</summary>
    private const int CarryMonths = 12;

    /// <summary>The STR-7 figures for a month, by the form's row numbers.</summary>
    private sealed record Str7(
        decimal Row1Value, decimal Row1, decimal Row2Value, decimal Row4Value, decimal Row4, decimal Row6,
        decimal Row9Value, decimal Row15, decimal Row16, decimal Row23aValue, decimal Row23a)
    {
        public decimal Row5 => Row1 + Row4;
        public decimal Row8 => Row5 + Row6;
        public decimal Row17 => Row15 - Row16;

        /// <summary>Section 8B(1): input tax covers at most 90% of output tax, with capital goods on top when the rest is under that.</summary>
        public decimal Limit => Cents(Row15 * 0.9m);

        public decimal Row25
        {
            get
            {
                var usable = Row8 - Row4;
                return Math.Max(0m, Math.Min(Math.Min(usable, Limit), Row17) + (usable < Limit ? Row4 : 0m));
            }
        }

        public decimal Row26 => Row8 - Row25;
        public decimal Row30 => Row26;
        public decimal Row32 => Math.Max(0m, Row17 - Row25) + Row23a;
    }

    private static SalesTaxForm PakistanReturn(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, SalesTaxRulesService rules,
        SalesTaxFormBooks books)
    {
        var f = Str7Figures(data, reg, period, rules, books, CarryMonths);
        SalesTaxFormLine Row(string number, string label, decimal tax, decimal? value = null) => new(number, label, tax) { Value = value };

        List<SalesTaxFormSection> sections =
        [
            new("Sales Tax Credits",
            [
                Row("1", "Domestic Purchases from Registered Persons (excluding fixed assets) (Annex - A & I)", f.Row1, f.Row1Value) with
                {
                    Sources = ByCode(books.Amounts.Where(a => a.Kind == FormRecordKind.Purchase && a.Claimed != 0 && !a.Capital), a => a.Code, a => a.Claimed,
                        SalesTaxFormSourceKind.Purchases)
                },
                Row("2", "Domestic Purchases from Un-registered Persons (Annex - A & I)", 0m, f.Row2Value),
                Row("4", "Capital Goods / Fixed Assets (Domestic Purchases & Imports) (Annex-A, I & B)", f.Row4, f.Row4Value),
                Row("5", "Input for the month", f.Row5) with { Formula = "1 + 1a + 3 + 4" },
                Row("6", "Credit brought forward from previous tax period", f.Row6),
                Row("8", "Accumulated Credit", f.Row8) with { Formula = "5 + 6 + 7b + 6c - (6a + 6b + 7 + 7a)" }
            ]),
            new("Sales Tax Debits",
            [
                Row("9", "Total Goods or Services supplied locally (Including Reduced Rate Sales) (Annex-C & I)", f.Row15, f.Row9Value) with
                {
                    Sources = BySales(books.Amounts.Where(a => a.Own), a => a.BeforeTax, _ => true)
                },
                Row("15", "Output Tax", f.Row15) with { Formula = "9 + 14a + 19 + 20" },
                Row("16", "Sales Tax deducted by withholding agent(s) (Annex-C & I)", f.Row16),
                Row("17", "Accumulated Debit", f.Row17) with { Formula = "15 - 16" },
                Row("23a", "Further Tax charged on supplies made to Un-Registered Person (Annex-C & I)", f.Row23a, f.Row23aValue)
            ]),
            new("Payable/Refundable",
            [
                new SalesTaxFormLine("24", "Whether exclude from Section 8B(1), under SRO 1190(I)/2019", 0m) { Answer = "No" },
                Row("25", "Admissible Credit", f.Row25) with { Formula = "least of (8 - 4), 90% of 15 and 17; plus 4 when (8 - 4) is under 90% of 15" },
                Row("26", "Excess Unadjusted Credit", f.Row26) with { Formula = "8 - 25" },
                Row("30", "Credit to be carried forward", f.Row30) with { Formula = "(28 - 29) + 27" },
                Row("32", "Sales Tax Payable", f.Row32) with { Formula = "(17 - 25) + 23a" },
                Row("35", "Total amount to be paid", f.Row32) with { Formula = "32 + 33 + 34 + 34a + 34b" }
            ])
        ];
        return new SalesTaxForm(SalesTaxFormKind.PakistanStr7, books.Currency, sections, f.Row32, books.Pending);
    }

    private static Str7 Str7Figures(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, SalesTaxRulesService rules,
        SalesTaxFormBooks books, int depth)
    {
        bool InPeriod(DateTime day) => day.Date >= period.Start && day.Date <= period.End;
        decimal Part(string id) => Cents(books.Returns.Parts.Where(p => p.PartId == id).Sum(p => p.Collected - p.Refunded));
        var purchases = books.Amounts.Where(a => a.Kind == FormRecordKind.Purchase).ToList();
        var sales = books.Amounts.Where(a => a.Own && a.Kind is FormRecordKind.Sale or FormRecordKind.Refund).ToList();
        decimal Net(IEnumerable<FormAmount> amounts) => Cents(amounts.Sum(a => a.Kind == FormRecordKind.Refund ? -a.BeforeTax : a.BeforeTax));

        // Purchases with no sales tax from a supplier are what row 2 counts; wages, rent and the like have no supplier in the books.
        var unregistered = data.Expenses.Where(e => InPeriod(e.Date) && !string.IsNullOrEmpty(e.SupplierId) && e.TaxAmount == 0 && e.TaxParts.Count == 0);
        // Row 16 is what the buyers withheld on the invoices FBR holds, which Annex-C lists, so drafts and cancelled invoices don't count.
        var withheld = Pakistan.FbrAnnexC.For(data, period.Start, period.End).Withheld;

        return new Str7(
            Row1Value: Cents(purchases.Where(a => a.Claimed != 0 && !a.Capital).Sum(a => a.BeforeTax)),
            Row1: Cents(purchases.Where(a => a.Claimed != 0 && !a.Capital).Sum(a => a.Claimed)),
            Row2Value: Cents(unregistered.Sum(e => e.Total)),
            Row4Value: Cents(purchases.Where(a => a.Claimed != 0 && a.Capital).Sum(a => a.BeforeTax)),
            Row4: Cents(purchases.Where(a => a.Claimed != 0 && a.Capital).Sum(a => a.Claimed)),
            Row6: CarriedInto(data, reg, period, rules, depth),
            Row9Value: Net(sales),
            Row15: Part("pk-sales-tax"),
            Row16: Cents(withheld),
            Row23aValue: Net(sales.Where(a => a.CodeId == FurtherTaxCode)),
            Row23a: Part("pk-further-tax"));
    }

    /// <summary>Row 6: the credit the month before carried forward on its row 30.</summary>
    private static decimal CarriedInto(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, SalesTaxRulesService rules, int depth)
    {
        if (depth == 0)
            return 0m;
        var previous = new SalesTaxPeriods.Period(period.Start.AddMonths(-1), period.Start.AddDays(-1), null);
        var books = SalesTaxFormBooks.For(data, reg, previous, rules);
        return books.Amounts.Count == 0 ? 0m : Str7Figures(data, reg, previous, rules, books, depth - 1).Row30;
    }
}
