using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>A government sales tax return the app can lay a period out on.</summary>
public enum SalesTaxFormKind
{
    CanadaGstHst,
    QuebecGstHstQst,
    AustraliaBas,
    NewZealandGst,
    SingaporeGstF5,
    PakistanStr7
}

/// <summary>What one amount behind a form line is, so the app can name it in the user's language.</summary>
public enum SalesTaxFormSourceKind
{
    Sales,
    Refunds,
    BadDebts,
    Purchases,
    NotClaimable,
    ReverseCharge,
    ReverseChargeClaimed,
    WithoutCode,
    QuickMethodAmount,
    QuickMethodCredit,
    QuickMethodRateCredit,
    Rounding,
    EarlierRefunds,
    Correction,
    CorrectedLater
}

/// <summary>One amount behind a form line; Name is the tax code it was recorded with, empty when it has none or the kind needs no name.</summary>
public sealed record SalesTaxFormSource(SalesTaxFormSourceKind Kind, string Name, decimal Amount);

/// <summary>One line of a government return: its number, the government's own wording and the amount to copy across.</summary>
public sealed record SalesTaxFormLine(string Number, string Label, decimal Amount)
{
    public IReadOnlyList<SalesTaxFormSource> Sources { get; init; } = [];

    /// <summary>How the form works the line out from other lines, such as "103 + 104", for a line that is a total.</summary>
    public string? Formula { get; init; }

    /// <summary>True when the government asks for whole dollars on this line.</summary>
    public bool WholeDollars { get; init; }

    /// <summary>The box to tick on a question line, such as "Yes", shown in place of an amount.</summary>
    public string? Answer { get; init; }

    /// <summary>The value the tax is on, for a return such as Pakistan's STR-7 that prints it beside the tax.</summary>
    public decimal? Value { get; init; }

    public bool IsTotal => Formula != null;
}

/// <summary>A part of a return under the government's own heading, which may be empty.</summary>
public sealed record SalesTaxFormSection(string Title, IReadOnlyList<SalesTaxFormLine> Lines);

/// <summary>A filing period laid out like the government's return; Result is what the business owes, negative for a refund.</summary>
public sealed record SalesTaxForm(SalesTaxFormKind Kind, string Currency, IReadOnlyList<SalesTaxFormSection> Sections, decimal Result, bool Pending)
{
    public bool QuickMethod { get; init; }

    /// <summary>True on a Revenu Québec return for a business based outside Quebec, which files only its QST there.</summary>
    public bool QstOnly { get; init; }

    /// <summary>True on a BAS laid out for the ATO's full reporting method with its GST calculation worksheet, rather than Simpler BAS.</summary>
    public bool FullReporting { get; init; }
}

/// <summary>Lays a registration's period out on the government's sales tax return, for the countries whose return the app knows.</summary>
public static partial class SalesTaxForms
{
    /// <summary>The return a registration files, or null when the app has no layout for it; the BAS and GST101A show only for a business based in that country.</summary>
    public static SalesTaxFormKind? KindFor(TaxRegistration reg) => reg.IsOss
        ? null
        : reg.AgencyId switch
        {
            "ca-cra" => SalesTaxFormKind.CanadaGstHst,
            "ca-rq" => SalesTaxFormKind.QuebecGstHstQst,
            "au-ato" when reg.IsHome => SalesTaxFormKind.AustraliaBas,
            "nz-ird" when reg.IsHome => SalesTaxFormKind.NewZealandGst,
            "sg-iras" when reg.IsHome && SgPhRelease.Ready => SalesTaxFormKind.SingaporeGstF5,
            "pk-fbr" when reg.IsHome && Pakistan.PakistanRelease.Ready => SalesTaxFormKind.PakistanStr7,
            _ => null
        };

    public static SalesTaxForm? For(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, SalesTaxRulesService? rules = null)
    {
        if (KindFor(reg) is not { } kind)
        {
            return null;
        }

        rules ??= SalesTaxRulesService.Shared;
        SalesTaxFormBooks books = SalesTaxFormBooks.For(data, reg, period, rules);
        return kind switch
        {
            SalesTaxFormKind.CanadaGstHst => Canada(data, reg, period, rules, books, quebec: false),
            SalesTaxFormKind.QuebecGstHstQst => Canada(data, reg, period, rules, books, quebec: true),
            SalesTaxFormKind.AustraliaBas => reg.FullReporting ? AustraliaFull(books) : Australia(books),
            SalesTaxFormKind.SingaporeGstF5 => SingaporeReturns.Form(books, SingaporeReturns.Plan(data, reg, rules), period),
            SalesTaxFormKind.PakistanStr7 => PakistanReturn(data, reg, period, rules, books),
            _ => NewZealand(books)
        };
    }

    private const string GstPool = "ca-cra";
    private const string QstPool = "ca-rq";

    private static SalesTaxForm Canada(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, SalesTaxRulesService rules,
        SalesTaxFormBooks books, bool quebec)
    {
        SalesTaxRules? file = SalesTaxRegistrations.RulesOf(reg, rules);
        string PoolOf(PartAmounts part) => file?.Part(part.PartId)?.AgencyId ?? part.AgencyId;
        FilingMethodRule? method = SalesTaxSchemes.MethodOf(reg, rules);
        Dictionary<string, SalesTaxSchemes.SchemePool>? schemes = method is { Kind: FilingMethodKind.PercentOfSales }
            ? SalesTaxSchemes.Pools(data, reg, method, rules, period)
            : null;
        bool pending = books.Pending || (schemes?.Values.Any(p => p.Pending) ?? false);

        CanadaTax Pool(string pool, bool takesLoose)
        {
            List<PartAmounts> parts = books.Returns.Parts.Where(p => PoolOf(p) == pool).ToList();
            List<FormTax> taxes = books.Taxes.Where(t => t.Pool == pool).ToList();
            WithoutPartsAmounts loose = takesLoose ? books.Loose : new WithoutPartsAmounts(0m, 0m, 0m);
            return new CanadaTax(parts, taxes, loose, schemes?.GetValueOrDefault(pool));
        }

        CanadaTax gst = Pool(GstPool, takesLoose: true);
        decimal sales = schemes == null
            ? books.Amounts.Where(a => a.Kind == FormRecordKind.Sale).Sum(a => a.BeforeTax)
              - books.Amounts.Where(a => a.Kind == FormRecordKind.Refund).Sum(a => a.BeforeTax)
            : gst.Scheme?.Base ?? 0m;
        List<SalesTaxFormSource> salesSources = schemes == null
            ? [..BySales(books.Amounts, a => a.BeforeTax, _ => true)]
            : [..BySales(books.Amounts, a => a.BeforeTax + a.Tax, a => a.HasParts && a.Tax != 0)];
        var revenue = new SalesTaxFormLine("101", "Total sales and other revenues", Dollars(Math.Max(0m, sales))) { Sources = salesSources, WholeDollars = true };

        decimal advance = books.Returns.Advance;
        List<SalesTaxFormSection> sections;
        decimal result;
        bool qstOnly = quebec && !FilesGstWith(data, reg, file);
        if (qstOnly)
        {
            CanadaLines qstLines = Pool(QstPool, takesLoose: true).Lines("20", reverseOnAdjustment: true, advance);
            sections = [new SalesTaxFormSection("QST", [..qstLines.NetTax, qstLines.Instalments, qstLines.Rebates, qstLines.Balance])];
            result = qstLines.Balance.Amount;
        }
        else if (!quebec)
        {
            CanadaLines lines = gst.Lines("10", reverseOnAdjustment: false, advance);
            var credits = new List<SalesTaxFormLine> { lines.Instalments, lines.Rebates, lines.Balance };
            sections = [new SalesTaxFormSection(string.Empty, [revenue]), new SalesTaxFormSection("Net tax calculation", lines.NetTax),
                new SalesTaxFormSection("Other credits if applicable", credits)];
            result = lines.Balance.Amount;
            if (gst.ReverseCharge != 0)
            {
                var selfAssessed = new SalesTaxFormLine("405", "Other GST/HST to be self-assessed", gst.ReverseCharge)
                    { Sources = ByCode(gst.Taxes.Where(t => t.ReverseCharge != 0), t => t.ReverseCharge, SalesTaxFormSourceKind.ReverseCharge) };
                var debits = new SalesTaxFormLine("113 B", "Total other debits", selfAssessed.Amount) { Formula = "205 + 405" };
                result = lines.Balance.Amount + debits.Amount;
                sections.Add(new SalesTaxFormSection("Other debits if applicable",
                    [selfAssessed, debits, new SalesTaxFormLine("113 C", "Balance", result) { Formula = "113 A + 113 B" }]));
            }

            string from = gst.ReverseCharge != 0 ? "113 C" : "113 A";
            sections.Add(new SalesTaxFormSection(string.Empty,
            [
                new SalesTaxFormLine("114", "Refund claimed", result < 0 ? -result : 0m) { Formula = from },
                new SalesTaxFormLine("115", "Amount owing", result > 0 ? result : 0m) { Formula = from }
            ]));
        }
        else
        {
            // Revenu Québec's return has no line for self-assessed tax, so tax the business charges itself is an adjustment that adds to the net tax.
            CanadaLines gstLines = gst.Lines("10", reverseOnAdjustment: true, advance);
            CanadaLines qstLines = Pool(QstPool, takesLoose: false).Lines("20", reverseOnAdjustment: true, 0m);
            sections =
            [
                new SalesTaxFormSection("GST/HST", [revenue, ..gstLines.NetTax, gstLines.Instalments, gstLines.Rebates, gstLines.Balance]),
                new SalesTaxFormSection("QST", [..qstLines.NetTax, qstLines.Instalments, qstLines.Rebates, qstLines.Balance])
            ];
            result = gstLines.Balance.Amount + qstLines.Balance.Amount;
        }

        SalesTaxFormKind kind = quebec ? SalesTaxFormKind.QuebecGstHstQst : SalesTaxFormKind.CanadaGstHst;
        return new SalesTaxForm(kind, books.Currency, sections, result, pending) { QuickMethod = schemes != null, QstOnly = qstOnly };
    }

    /// <summary>True when the business owes its GST/HST to the registration's agency, which for Revenu Québec is only when the business is based in Quebec.</summary>
    private static bool FilesGstWith(CompanyData data, TaxRegistration reg, SalesTaxRules? file)
    {
        string? country = data.Settings.Company.Country;
        string? region = Countries.Find(country)?.Code == file?.Country ? RegionCodes.Normalize(country, data.Settings.Company.ProvinceState) : null;
        return file?.Parts.Any(p => p.AgencyId == GstPool && TaxCodeCatalog.AgencyOf(p, region) == reg.AgencyId) ?? false;
    }

    /// <summary>One Canadian tax's figures for a period: GST with HST, or Quebec's QST, each with its own run of lines.</summary>
    private sealed class CanadaTax(List<PartAmounts> parts, List<FormTax> taxes, WithoutPartsAmounts loose, SalesTaxSchemes.SchemePool? scheme)
    {
        public List<FormTax> Taxes { get; } = taxes;

        public SalesTaxSchemes.SchemePool? Scheme { get; } = scheme;

        public decimal ReverseCharge { get; } = Cents(parts.Sum(p => p.ReverseCharge));

        // A bad debt written off goes back to the government as an adjustment, so it comes out of the refunds that lower the tax collected.
        private decimal BadDebt => Scheme == null ? Cents(Taxes.Where(t => t.Kind == FormRecordKind.BadDebt).Sum(t => t.Tax)) : 0m;

        public CanadaLines Lines(string prefix, bool reverseOnAdjustment, decimal advance)
        {
            bool qst = prefix == "20";
            decimal collected;
            List<SalesTaxFormSource> collectedSources;
            decimal claimed = Cents(parts.Sum(p => p.ClaimedBack) + loose.ClaimedBack);
            List<SalesTaxFormSource> claimedSources = ByCode(Taxes, t => t.Claimed + t.ReverseClaimed, SalesTaxFormSourceKind.Purchases);
            claimedSources.AddRange(Loose(loose.ClaimedBack));
            decimal deducted = BadDebt;
            List<SalesTaxFormSource> deductedSources = deducted != 0 ? [new SalesTaxFormSource(SalesTaxFormSourceKind.BadDebts, string.Empty, deducted)] : [];
            if (Scheme is { } scheme)
            {
                collected = Cents(scheme.Remittance + loose.Collected - loose.Refunded);
                collectedSources = [new SalesTaxFormSource(SalesTaxFormSourceKind.QuickMethodAmount, string.Empty, Cents(scheme.Remittance)),
                    ..Loose(loose.Collected - loose.Refunded)];
                decimal rateCredit = Cents(scheme.Credit - scheme.MethodCredit);
                claimed += rateCredit;
                if (rateCredit != 0)
                {
                    claimedSources.Add(new SalesTaxFormSource(SalesTaxFormSourceKind.QuickMethodRateCredit, string.Empty, rateCredit));
                }

                deducted = Cents(scheme.MethodCredit);
                deductedSources = deducted != 0 ? [new SalesTaxFormSource(SalesTaxFormSourceKind.QuickMethodCredit, string.Empty, deducted)] : [];
            }
            else
            {
                collected = Cents(parts.Sum(p => p.Collected - p.Refunded) + BadDebt + loose.Collected - loose.Refunded);
                collectedSources =
                [
                    ..ByCode(Taxes.Where(t => t.Kind == FormRecordKind.Sale), t => t.Tax, SalesTaxFormSourceKind.Sales),
                    ..ByCode(Taxes.Where(t => t.Kind == FormRecordKind.Refund), t => -t.Tax, SalesTaxFormSourceKind.Refunds),
                    ..Loose(loose.Collected - loose.Refunded)
                ];
            }

            // The tax collected line takes no negative figure, so refunds larger than the period's sales are deducted as an adjustment.
            if (collected < 0)
            {
                deducted -= collected;
                deductedSources = [..deductedSources, ..Negated(collectedSources)];
                collected = 0m;
                collectedSources = [];
            }

            decimal added = reverseOnAdjustment ? ReverseCharge : 0m;
            List<SalesTaxFormSource> addedSources = reverseOnAdjustment
                ? ByCode(Taxes.Where(t => t.ReverseCharge != 0), t => t.ReverseCharge, SalesTaxFormSourceKind.ReverseCharge)
                : [];
            decimal totalTax = collected + added;
            decimal totalCredits = claimed + deducted;
            decimal net = totalTax - totalCredits;
            decimal balance = net - advance;

            List<SalesTaxFormLine> netTax = qst
                ?
                [
                    new("203", "QST amounts collected or that became collectible", collected) { Sources = collectedSources },
                    new("204", "Adjustments increasing net tax", added) { Sources = addedSources },
                    new("205", "Total QST and adjustments for the period", totalTax) { Formula = "203 + 204" },
                    new("206", "Input tax refunds (ITRs)", claimed) { Sources = claimedSources },
                    new("207", "Adjustments decreasing net tax", deducted) { Sources = deductedSources },
                    new("208", "Total ITRs and adjustments", totalCredits) { Formula = "206 + 207" },
                    new("209", "Net QST", net) { Formula = "205 - 208" }
                ]
                :
                [
                    new("103", "GST/HST collected or collectible", collected) { Sources = collectedSources },
                    new("104", "Adjustments to be added to the net tax", added) { Sources = addedSources },
                    new("105", "Total GST/HST and adjustments for the period", totalTax) { Formula = "103 + 104" },
                    new("106", "GST/HST paid or payable (ITCs)", claimed) { Sources = claimedSources },
                    new("107", "Adjustments to be deducted when determining the net tax", deducted) { Sources = deductedSources },
                    new("108", "Total ITCs and adjustments", totalCredits) { Formula = "106 + 107" },
                    new("109", "Net tax", net) { Formula = "105 - 108" }
                ];
            return qst
                ? new CanadaLines(netTax, new SalesTaxFormLine("210", "QST instalment payments", advance),
                    new SalesTaxFormLine("211", "QST rebates", 0m), new SalesTaxFormLine("213 A", "QST balance", balance) { Formula = "209 - 210 - 211" })
                : new CanadaLines(netTax, new SalesTaxFormLine("110", "Instalment and other annual filer payments", advance),
                    new SalesTaxFormLine("111", "Rebates", 0m), new SalesTaxFormLine("113 A", "Balance", balance) { Formula = "109 - 110 - 111" });
        }
    }

    private sealed record CanadaLines(List<SalesTaxFormLine> NetTax, SalesTaxFormLine Instalments, SalesTaxFormLine Rebates, SalesTaxFormLine Balance);

    private static SalesTaxForm Australia(SalesTaxFormBooks books)
    {
        RegistrationAmounts returns = books.Returns;
        WithoutPartsAmounts loose = books.Loose;
        decimal badDebt = books.Taxes.Where(t => t.Kind == FormRecordKind.BadDebt).Sum(t => t.Tax);
        // The ATO has a refund on a sale from an earlier period reported as an adjustment at 1B, like a bad debt, rather than taken off 1A.
        List<FormTax> earlier = books.Taxes.Where(t => t.Kind == FormRecordKind.Refund && t.Earlier).ToList();
        decimal earlierTax = earlier.Sum(t => t.Tax);
        decimal onSales = returns.Parts.Sum(p => p.Collected - p.Refunded + p.ReverseCharge) + badDebt + earlierTax + loose.Collected - loose.Refunded;
        decimal onPurchases = returns.Parts.Sum(p => p.ClaimedBack) + badDebt + earlierTax + loose.ClaimedBack;
        List<SalesTaxFormSource> salesSources =
        [
            ..ByCode(books.Taxes.Where(t => t.Kind == FormRecordKind.Sale), t => t.Tax, SalesTaxFormSourceKind.Sales),
            ..ByCode(books.Taxes.Where(t => t.Kind == FormRecordKind.Refund && !t.Earlier), t => -t.Tax, SalesTaxFormSourceKind.Refunds),
            ..ByCode(books.Taxes.Where(t => t.ReverseCharge != 0), t => t.ReverseCharge, SalesTaxFormSourceKind.ReverseCharge),
            ..Loose(loose.Collected - loose.Refunded)
        ];
        List<SalesTaxFormSource> purchaseSources =
        [
            ..ByCode(books.Taxes, t => t.Claimed + t.ReverseClaimed, SalesTaxFormSourceKind.Purchases),
            ..ByCode(earlier, t => t.Tax, SalesTaxFormSourceKind.EarlierRefunds),
            ..(badDebt != 0 ? [new SalesTaxFormSource(SalesTaxFormSourceKind.BadDebts, string.Empty, Cents(badDebt))] : Array.Empty<SalesTaxFormSource>()),
            ..Loose(loose.ClaimedBack)
        ];
        // The BAS takes no negative figures, so GST below zero on one side counts on the other, which leaves what is owed the same.
        if (onSales < 0)
        {
            onPurchases -= onSales;
            purchaseSources.AddRange(Negated(salesSources));
            onSales = 0m;
            salesSources = [];
        }

        if (onPurchases < 0)
        {
            onSales -= onPurchases;
            salesSources.AddRange(Negated(purchaseSources));
            onPurchases = 0m;
            purchaseSources = [];
        }

        bool Sold(FormAmount a) => a.Treatment != TaxTreatment.OutOfScope && !a.Earlier;
        List<FormTax> reverse = books.Taxes.Where(t => t.ReverseCharge != 0).ToList();
        decimal total = books.Amounts.Where(a => a.Kind == FormRecordKind.Sale && Sold(a)).Sum(a => a.BeforeTax + a.Tax)
                        - books.Amounts.Where(a => a.Kind == FormRecordKind.Refund && Sold(a)).Sum(a => a.BeforeTax + a.Tax)
                        + reverse.Sum(t => t.ReverseCharge * WithGst);
        var g1 = new SalesTaxFormLine("G1", "Total sales", WholeDown(Math.Max(0m, total)))
        {
            WholeDollars = true,
            Sources = [..BySales(books.Amounts, a => a.BeforeTax + a.Tax, Sold), ..ByCode(reverse, t => t.ReverseCharge * WithGst, SalesTaxFormSourceKind.Purchases)]
        };
        var question = new SalesTaxFormLine(string.Empty, "Does the amount shown at G1 include GST?", 0m) { Answer = "Yes" };
        var gstOnSales = new SalesTaxFormLine("1A", "GST on sales", WholeDown(onSales)) { WholeDollars = true, Sources = salesSources };
        var gstOnPurchases = new SalesTaxFormLine("1B", "GST on purchases", WholeDown(onPurchases)) { WholeDollars = true, Sources = purchaseSources };
        return new SalesTaxForm(SalesTaxFormKind.AustraliaBas, books.Currency,
        [
            new SalesTaxFormSection("Goods and services tax (GST)", [g1, question]),
            new SalesTaxFormSection("Summary", [gstOnSales, gstOnPurchases])
        ], gstOnSales.Amount - gstOnPurchases.Amount, books.Pending);
    }

    // Australian GST is a tenth of the price, so a price with its GST is eleven times the GST, which is why the ATO's worksheet divides by 11.
    private const decimal WithGst = 11m;

    /// <summary>The BAS under the ATO's full reporting method, worked out on its GST calculation worksheet: G1 to G20, then 1A from G9 and 1B from G20.</summary>
    private static SalesTaxForm AustraliaFull(SalesTaxFormBooks books)
    {
        bool Sold(FormAmount a) => a.Treatment != TaxTreatment.OutOfScope && (a.Kind == FormRecordKind.Sale || a.Kind == FormRecordKind.Refund && !a.Earlier);
        bool Export(FormAmount a) => a.Treatment == TaxTreatment.ZeroRated && string.Equals(a.CodeId, "AU:export", StringComparison.OrdinalIgnoreCase);
        bool InputTaxed(FormAmount a) => a.Treatment == TaxTreatment.Exempt;
        bool Taxable(FormAmount a) => !Export(a) && !InputTaxed(a) && (a.Tax != 0 || a.Own && a.Treatment == TaxTreatment.Standard);
        bool OtherFree(FormAmount a) => !Export(a) && !InputTaxed(a) && !Taxable(a);
        decimal Gross(FormAmount a) => a.BeforeTax + a.Tax;
        List<FormAmount> sales = books.Amounts.Where(Sold).ToList();
        decimal Total(Func<FormAmount, bool> counts) =>
            sales.Where(a => a.Kind == FormRecordKind.Sale && counts(a)).Sum(Gross) - sales.Where(a => a.Kind == FormRecordKind.Refund && counts(a)).Sum(Gross);

        // A purchase under the reverse charge counts at G1 at its price with GST, as the ATO asks, so its GST reaches G9.
        List<FormTax> reverse = books.Taxes.Where(t => t.ReverseCharge != 0).ToList();
        decimal taxable = Total(Taxable) + reverse.Sum(t => t.ReverseCharge * WithGst);
        decimal exports = Math.Max(0m, Total(Export));
        decimal otherFree = Math.Max(0m, Total(OtherFree));
        decimal inputTaxed = Math.Max(0m, Total(InputTaxed));
        List<SalesTaxFormSource> taxableSources =
            [..BySales(sales, Gross, Taxable), ..ByCode(reverse, t => t.ReverseCharge * WithGst, SalesTaxFormSourceKind.Purchases)];

        // No label takes a negative figure, so taxable sales below zero show as 0 and count as a decreasing adjustment at G18.
        decimal salesBelowZero = taxable < 0 ? -taxable : 0m;
        taxable = Math.Max(0m, taxable);

        List<FormAmount> bought = books.Amounts.Where(a => a.Kind == FormRecordKind.Purchase && a.Own
            && (a.Treatment != TaxTreatment.OutOfScope || string.Equals(a.CodeId, "AU:imported-services", StringComparison.OrdinalIgnoreCase))).ToList();
        decimal Price(FormAmount a) => a.BeforeTax + a.Tax + a.ReverseCharge;
        decimal WithTax(FormAmount a)
        {
            decimal price = Price(a);
            decimal charged = (a.Taxed ?? a.Tax * WithGst) + a.ReverseCharge * WithGst;
            return price >= 0 ? Math.Clamp(charged, 0m, price) : Math.Clamp(charged, price, 0m);
        }

        decimal NoGst(FormAmount a) => Price(a) - WithTax(a);
        decimal Private(FormAmount a)
        {
            decimal withTax = WithTax(a);
            decimal unclaimed = (a.Tax - a.Claimed + a.ReverseCharge - a.ReverseClaimed) * WithGst;
            return withTax >= 0 ? Math.Clamp(unclaimed, 0m, withTax) : Math.Clamp(unclaimed, withTax, 0m);
        }

        decimal capital = bought.Where(a => a.Capital).Sum(Price);
        decimal running = bought.Where(a => !a.Capital).Sum(Price);
        decimal noGst = bought.Sum(NoGst);
        decimal unclaimable = bought.Sum(Private);
        decimal claimable = capital + running - noGst - unclaimable;
        // Purchases below zero show as 0, and what that changes in the GST credit goes on the adjustment for its side.
        decimal shown = Math.Max(0m, capital) + Math.Max(0m, running) - Math.Max(0m, noGst) - Math.Max(0m, unclaimable);
        decimal purchasesAbove = claimable < shown ? shown - claimable : 0m;
        decimal purchasesBelow = claimable > shown ? claimable - shown : 0m;

        List<FormAmount> earlier = books.Amounts.Where(a => a.Kind == FormRecordKind.Refund && a.Earlier && a.Treatment != TaxTreatment.OutOfScope).ToList();
        List<FormAmount> badDebts = books.Amounts.Where(a => a.Kind == FormRecordKind.BadDebt).ToList();
        decimal badDebtGross = Cents(badDebts.Sum(a => a.Tax) * WithGst);
        // The ATO has the increasing and decreasing adjustments netted, with only the overall amount at G7 or at G18.
        decimal overall = earlier.Sum(a => a.Tax) * WithGst + badDebts.Sum(a => a.Tax) * WithGst + salesBelowZero + purchasesBelow - purchasesAbove;
        List<SalesTaxFormSource> increasingSources = purchasesAbove != 0
            ? Negated(ByCode(bought, a => a.Code, a => Price(a) - NoGst(a) - Private(a), SalesTaxFormSourceKind.Purchases)).ToList()
            : [];
        List<SalesTaxFormSource> decreasingSources =
        [
            ..ByCode(earlier, a => a.Code, a => a.Tax * WithGst, SalesTaxFormSourceKind.EarlierRefunds),
            ..(badDebtGross != 0 ? [new SalesTaxFormSource(SalesTaxFormSourceKind.BadDebts, string.Empty, badDebtGross)] : Array.Empty<SalesTaxFormSource>()),
            ..(salesBelowZero != 0 ? Negated(taxableSources) : []),
            ..(purchasesBelow != 0 ? ByCode(bought, a => a.Code, a => Price(a) - NoGst(a) - Private(a), SalesTaxFormSourceKind.Purchases) : [])
        ];

        decimal g2 = WholeDown(exports), g3 = WholeDown(otherFree), g4 = WholeDown(inputTaxed);
        decimal g1 = WholeDown(taxable + exports + otherFree + inputTaxed);
        decimal g5 = g2 + g3 + g4;
        decimal g6 = g1 - g5;
        decimal g7 = WholeDown(Math.Max(0m, -overall));
        decimal g8 = g6 + g7;
        decimal g9 = WholeDown(g8 / WithGst);
        decimal g10 = WholeDown(Math.Max(0m, capital)), g11 = WholeDown(Math.Max(0m, running));
        decimal g12 = g10 + g11;
        decimal g14 = WholeDown(Math.Max(0m, noGst)), g15 = WholeDown(Math.Max(0m, unclaimable));
        decimal g16 = g14 + g15;
        decimal g17 = Math.Max(0m, g12 - g16);
        decimal g18 = WholeDown(Math.Max(0m, overall));
        decimal g19 = g17 + g18;
        decimal g20 = WholeDown(g19 / WithGst);

        List<SalesTaxFormSource> PurchaseSources(Func<FormAmount, bool> counts, Func<FormAmount, decimal> value, SalesTaxFormSourceKind kind) =>
            ByCode(bought.Where(counts), a => a.Code, value, kind);

        SalesTaxFormLine Line(string number, string label, decimal amount) => new(number, label, amount) { WholeDollars = true };
        List<SalesTaxFormSection> sections =
        [
            new("Sales",
            [
                Line("G1", "Total sales", g1) with { Sources = [..taxableSources, ..BySales(sales, Gross, a => !Taxable(a))] },
                new SalesTaxFormLine(string.Empty, "Does the amount shown at G1 include GST?", 0m) { Answer = "Yes" },
                Line("G2", "Export sales", g2) with { Sources = BySales(sales, Gross, Export) },
                Line("G3", "Other GST-free sales", g3) with { Sources = BySales(sales, Gross, OtherFree) },
                Line("G4", "Input taxed sales", g4) with { Sources = BySales(sales, Gross, InputTaxed) },
                Line("G5", "Subtotal", g5) with { Formula = "G2 + G3 + G4" },
                Line("G6", "Total sales subject to GST", g6) with { Formula = "G1 - G5" },
                Line("G7", "Adjustments", g7) with { Sources = overall < 0 ? [..increasingSources, ..Negated(decreasingSources)] : [] },
                Line("G8", "Total sales subject to GST after adjustments", g8) with { Formula = "G6 + G7" },
                Line("G9", "GST on sales", g9) with { Formula = "G8 ÷ 11" }
            ]),
            new("Purchases",
            [
                Line("G10", "Capital purchases", g10) with { Sources = PurchaseSources(a => a.Capital, Price, SalesTaxFormSourceKind.Purchases) },
                Line("G11", "Non-capital purchases", g11) with { Sources = PurchaseSources(a => !a.Capital, Price, SalesTaxFormSourceKind.Purchases) },
                Line("G12", "Subtotal", g12) with { Formula = "G10 + G11" },
                Line("G13", "Purchases for making input taxed sales", 0m),
                Line("G14", "Purchases without GST in the price", g14) with { Sources = PurchaseSources(_ => true, NoGst, SalesTaxFormSourceKind.Purchases) },
                Line("G15", "Estimated purchases for private use or not income tax deductible", g15)
                    with { Sources = PurchaseSources(_ => true, Private, SalesTaxFormSourceKind.NotClaimable) },
                Line("G16", "Subtotal", g16) with { Formula = "G13 + G14 + G15" },
                Line("G17", "Total purchases subject to GST", g17) with { Formula = "G12 - G16" },
                Line("G18", "Adjustments", g18) with { Sources = overall > 0 ? [..decreasingSources, ..Negated(increasingSources)] : [] },
                Line("G19", "Total purchases subject to GST after adjustments", g19) with { Formula = "G17 + G18" },
                Line("G20", "GST on purchases", g20) with { Formula = "G19 ÷ 11" }
            ]),
            new("Summary",
            [
                Line("1A", "GST on sales", g9) with { Formula = "G9" },
                Line("1B", "GST on purchases", g20) with { Formula = "G20" }
            ])
        ];
        return new SalesTaxForm(SalesTaxFormKind.AustraliaBas, books.Currency, sections, g9 - g20, books.Pending) { FullReporting = true };
    }

    private static SalesTaxForm NewZealand(SalesTaxFormBooks books)
    {
        RegistrationAmounts returns = books.Returns;
        bool ZeroRated(FormAmount a) => a.Own && a.Treatment == TaxTreatment.ZeroRated;
        // A sale without a tax code counts as standard-rated only when it carries GST the registration files.
        bool Standard(FormAmount a) => a.Own && a.Treatment is not (TaxTreatment.ZeroRated or TaxTreatment.Exempt or TaxTreatment.OutOfScope)
                                       && (a.Treatment != null || a.Tax != 0);
        decimal Gross(FormAmount a) => a.BeforeTax + a.Tax;
        decimal Total(Func<FormAmount, bool> counts) =>
            books.Amounts.Where(a => a.Kind == FormRecordKind.Sale && counts(a)).Sum(Gross)
            - books.Amounts.Where(a => a.Kind == FormRecordKind.Refund && !a.Earlier && counts(a)).Sum(Gross);
        // Inland Revenue has a price cut on a sale from an earlier period claimed with the purchases and expenses rather than taken off this period's sales.
        List<FormAmount> earlier = books.Amounts.Where(a => a.Kind == FormRecordKind.Refund && a.Earlier && Standard(a)).ToList();

        // No box takes a negative figure, so sales or purchases below zero show as 0 and their GST moves to an adjustment on the other side.
        decimal standard = Total(Standard);
        decimal zeroRated = Total(ZeroRated);
        bool ShownStandard(FormAmount a) => standard >= 0 && Standard(a);
        bool ShownZeroRated(FormAmount a) => zeroRated >= 0 && ZeroRated(a);
        decimal box6 = Cents(Math.Max(0m, zeroRated));
        decimal box7 = Cents(Math.Max(0m, standard));
        decimal box5 = box6 + box7;
        decimal box8 = Cents(box7 * 3m / 23m);
        decimal salesCredit = standard < 0 ? Cents(-standard * 3m / 23m) : 0m;

        List<FormAmount> claimedPurchases = books.Amounts.Where(a => a.Kind == FormRecordKind.Purchase && a.Own && a.Claimed != 0).ToList();
        // Box 11 holds only what GST was charged on, which for a purchase whose parts don't show it, such as a receipt partly free of GST, is worked back from its GST.
        decimal Charged(FormAmount a) => a.Taxed ?? a.Tax * 23m / 3m;
        decimal bought = claimedPurchases.Sum(Charged) + earlier.Sum(Gross);
        decimal box11 = Cents(Math.Max(0m, bought));
        decimal box12 = Cents(box11 * 3m / 23m);
        decimal purchasesDebit = bought < 0 ? Cents(-bought * 3m / 23m) : 0m;

        // GST101A puts what the purchases boxes can't show on the calculation sheet: tax charged on imported services, and the part of a purchase's GST that can't be claimed.
        decimal notClaimable = claimedPurchases.Sum(a => a.Tax - a.Claimed);
        decimal reverse = returns.Parts.Sum(p => p.ReverseCharge);
        decimal badDebt = books.Taxes.Where(t => t.Kind == FormRecordKind.BadDebt).Sum(t => t.Tax);
        decimal reverseClaimed = books.Taxes.Sum(t => t.ReverseClaimed);
        decimal box9 = Cents(reverse + notClaimable) + purchasesDebit;
        decimal box13 = Cents(reverseClaimed + badDebt) + salesCredit;
        // GST worked out as 3/23 of each total rounds apart from the tax recorded on each sale and purchase, so the difference goes on an adjustment and box 15 matches the Sales Tax page.
        decimal rest = books.Books.Owed - (box8 + box9 - box12 - box13);
        SalesTaxFormSource[] rounding = rest != 0 ? [new SalesTaxFormSource(SalesTaxFormSourceKind.Rounding, string.Empty, Math.Abs(rest))] : [];
        if (rest > 0)
        {
            box9 += rest;
        }
        else
        {
            box13 -= rest;
        }

        decimal box10 = box8 + box9;
        decimal box14 = box12 + box13;
        decimal box15 = box10 - box14;

        List<SalesTaxFormSection> sections =
        [
            new("Goods and services tax on your sales and income",
            [
                new("5", "Total sales and income for the period (including GST and any zero-rated supplies)", box5)
                    { Sources = BySales(books.Amounts, Gross, a => !a.Earlier && (ShownStandard(a) || ShownZeroRated(a))) },
                new("6", "Zero-rated supplies included in Box 5", box6) { Sources = BySales(books.Amounts, Gross, a => !a.Earlier && ShownZeroRated(a)) },
                new("7", "Subtract Box 6 from Box 5 and enter the difference here", box7) { Formula = "5 - 6" },
                new("8", "Multiply the amount in Box 7 by three (3) and then divide by twenty-three (23)", box8) { Formula = "7 × 3 ÷ 23" },
                new("9", "Adjustments from your calculation sheet", box9)
                {
                    Sources =
                    [
                        ..ByCode(books.Taxes.Where(t => t.ReverseCharge != 0), t => t.ReverseCharge, SalesTaxFormSourceKind.ReverseCharge),
                        ..ByCode(claimedPurchases, a => a.Code, a => a.Tax - a.Claimed, SalesTaxFormSourceKind.NotClaimable),
                        ..(bought < 0 ? ByCode(claimedPurchases, a => a.Code, a => -Charged(a) * 3m / 23m, SalesTaxFormSourceKind.Purchases) : []),
                        ..(bought < 0 ? ByCode(earlier, a => a.Code, a => -Gross(a) * 3m / 23m, SalesTaxFormSourceKind.EarlierRefunds) : []),
                        ..(rest > 0 ? rounding : [])
                    ]
                },
                new("10", "Add Box 8 and Box 9. This is your total GST collected on sales and income", box10) { Formula = "8 + 9" }
            ]),
            new("Goods and services tax on your purchases and expenses",
            [
                new("11", "Total purchases and expenses (including GST) – excluding any imported goods. Keep the records required to support your claims.", box11)
                {
                    Sources = bought >= 0
                        ? [..ByCode(claimedPurchases, a => a.Code, Charged, SalesTaxFormSourceKind.Purchases), ..ByCode(earlier, a => a.Code, Gross, SalesTaxFormSourceKind.EarlierRefunds)]
                        : []
                },
                new("12", "Multiply the amount in Box 11 by three (3) and then divide by twenty-three (23)", box12) { Formula = "11 × 3 ÷ 23" },
                new("13", "Credit adjustments from your calculation sheet", box13)
                {
                    Sources =
                    [
                        ..ByCode(books.Taxes.Where(t => t.ReverseClaimed != 0), t => t.ReverseClaimed, SalesTaxFormSourceKind.ReverseChargeClaimed),
                        ..(badDebt != 0 ? [new SalesTaxFormSource(SalesTaxFormSourceKind.BadDebts, string.Empty, Cents(badDebt))] : Array.Empty<SalesTaxFormSource>()),
                        ..(standard < 0 ? BySales(books.Amounts, a => -Gross(a) * 3m / 23m, a => !a.Earlier && Standard(a)) : []),
                        ..(rest < 0 ? rounding : [])
                    ]
                },
                new("14", "Add Box 12 and Box 13. This is your total GST credit for purchases and expenses", box14) { Formula = "12 + 13" }
            ]),
            new(string.Empty, [new("15", "Print the difference between Box 10 and Box 14 here", Math.Abs(box15)) { Formula = "10 - 14" }])
        ];
        return new SalesTaxForm(SalesTaxFormKind.NewZealandGst, books.Currency, sections, box15, books.Pending);
    }

    /// <summary>Sales and refunds by tax code, refunds taken off, counting only the records <paramref name="counts"/> keeps.</summary>
    private static List<SalesTaxFormSource> BySales(IEnumerable<FormAmount> amounts, Func<FormAmount, decimal> value, Func<FormAmount, bool> counts)
    {
        List<FormAmount> kept = amounts.Where(counts).ToList();
        return
        [
            ..ByCode(kept.Where(a => a.Kind == FormRecordKind.Sale), a => a.Code, value, SalesTaxFormSourceKind.Sales),
            ..ByCode(kept.Where(a => a.Kind == FormRecordKind.Refund), a => a.Code, a => -value(a), SalesTaxFormSourceKind.Refunds)
        ];
    }

    private static List<SalesTaxFormSource> ByCode(IEnumerable<FormTax> taxes, Func<FormTax, decimal> amount, SalesTaxFormSourceKind kind) =>
        ByCode(taxes, t => t.Code, amount, kind);

    private static List<SalesTaxFormSource> ByCode<T>(IEnumerable<T> items, Func<T, string> code, Func<T, decimal> amount, SalesTaxFormSourceKind kind) =>
        items.GroupBy(code)
            .Select(g => new SalesTaxFormSource(kind, g.Key, Cents(g.Sum(amount))))
            .Where(s => s.Amount != 0)
            .OrderByDescending(s => Math.Abs(s.Amount))
            .ThenBy(s => s.Name, StringComparer.Ordinal)
            .ToList();

    private static IEnumerable<SalesTaxFormSource> Negated(IEnumerable<SalesTaxFormSource> sources) => sources.Select(s => s with { Amount = -s.Amount });

    private static IEnumerable<SalesTaxFormSource> Loose(decimal amount) =>
        Cents(amount) is var cents and not 0 ? [new SalesTaxFormSource(SalesTaxFormSourceKind.WithoutCode, string.Empty, cents)] : [];

    private static decimal Cents(decimal amount) => TaxPartMath.Round(amount);

    private static decimal Dollars(decimal amount) => Math.Round(amount, 0, MidpointRounding.AwayFromZero);

    private static decimal WholeDown(decimal amount) => Math.Floor(amount);
}
