using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Tds;

namespace ArgoBooks.Core.Services.India;

/// <summary>The TCS one kind of goods on a sale collected, as the TCS tab lists it.</summary>
/// <param name="Pan">The buyer's PAN, or null when they haven't given a valid one.</param>
/// <param name="PaidOn">The day the month's TCS was paid to the government, or null while it isn't.</param>
public sealed record TcsSaleRow(Invoice Invoice, string Customer, string? Pan, InvoiceTcs Tcs, DateTime? PaidOn)
{
    public DateTime Date => Invoice.IssueDate.Date;
}

/// <summary>What a line of a sale's totals block is.</summary>
public enum TcsPaperLineKind
{
    Taxable,
    Gst,
    Tcs,
    RoundOff,
    Total
}

/// <summary>A line of a sale's totals block as its paper prints it.</summary>
/// <param name="Column">For GST, the tax: CGST, SGST, UTGST or IGST.</param>
/// <param name="Rate">For GST or TCS, the rate in percent.</param>
public sealed record TcsPaperLine(TcsPaperLineKind Kind, decimal Amount, string? Column = null, decimal Rate = 0m, TcsGoods? Goods = null);

/// <summary>A buyer's Form 133 certificate for a quarter, due fifteen days after Form 143.</summary>
public sealed record TcsCertificateRow(
    int TaxYear, TdsQuarter Quarter, string CustomerId, string Customer, decimal Tcs, DateTime Due, TdsCertificateState State, DateTime? SentOn);

/// <summary>The TCS an Indian company collected on its sales, what it paid and filed, the Form 143 statement each quarter, and what it still owes.</summary>
public static class SalesTcsBook
{
    /// <summary>Every issued sale that collected TCS.</summary>
    public static IEnumerable<Invoice> Sales(CompanyData data) =>
        IndiaCompany.Is(data) ? data.Invoices.Where(i => i.Status is not (InvoiceStatus.Draft or InvoiceStatus.Cancelled) && SalesTcs.On(i) > 0) : [];

    /// <summary>Whether the TCS tab has anything to show: the company collects TCS, or did.</summary>
    public static bool IsUsed(CompanyData data) =>
        SalesTcs.Collects(data) || Sales(data).Any() || data.SupplierTds is { } records && (records.TcsDeposits.Count > 0 || records.TcsReturns.Count > 0);

    #region Collected

    /// <summary>Each kind of goods on the sales dated in the quarter, in date order.</summary>
    public static IReadOnlyList<TcsSaleRow> Collected(CompanyData data, int taxYear, TdsQuarter quarter)
    {
        var months = DepositMonths(data, DateTime.MaxValue).ToDictionary(m => m.Month);
        return Lines(data, taxYear, quarter)
            .Select(l => new TcsSaleRow(l.Invoice, l.Customer, l.Pan, l.Tcs,
                months.GetValueOrDefault(SupplierTdsBook.MonthOf(l.Invoice.IssueDate)) is { IsPaid: true } month ? month.PaidOn : null))
            .ToList();
    }

    /// <summary>The TCS on the sales dated between the dates, in rupees.</summary>
    public static decimal CollectedBetween(CompanyData data, DateTime from, DateTime to) =>
        Sales(data).Where(i => i.IssueDate.Date >= from.Date && i.IssueDate.Date <= to.Date).Sum(SalesTcs.On);

    #endregion

    /// <summary>A sale's totals block the way its paper prints it: the taxable value, each GST row worked out on the rate's whole taxable value, the TCS, any round-off and the total.</summary>
    public static IReadOnlyList<TcsPaperLine> PaperTotals(CompanyData data, Invoice invoice)
    {
        var customer = data.GetCustomer(invoice.CustomerId);
        var home = IndiaInvoices.HomeState(data);
        var place = home == null ? null : IndiaInvoices.PlaceOfSupply(invoice, customer, home);
        var taxed = (invoice.India?.Kind ?? IndiaDocumentKind.TaxInvoice) == IndiaDocumentKind.TaxInvoice
                    && invoice.India?.ReverseCharge != true && place != null && place.Code != GstStates.OtherCountryCode;
        var rows = invoice.LineItems.Select(l =>
        {
            var rate = IndiaInvoices.GstRate(l, l.ProductId is { Length: > 0 } id ? data.GetProduct(id) : null);
            return (Rate: rate, Taxable: IndiaInvoices.Taxable(l, rate, invoice.PricesIncludeTax && taxed));
        }).ToList();

        var lines = new List<TcsPaperLine> { new(TcsPaperLineKind.Taxable, rows.Sum(r => r.Taxable)) };
        if (taxed)
        {
            (string Name, decimal Share)[] columns = place!.Code == home!.Code
                ? [("CGST", 0.5m), (InvoiceTemplates.IndiaInvoiceHtml.UtgstCodes.Contains(home.Code) ? "UTGST" : "SGST", 0.5m)]
                : [("IGST", 1m)];
            foreach (var (name, share) in columns)
            {
                foreach (var rate in rows.Where(r => r.Rate != 0).GroupBy(r => r.Rate).OrderBy(g => g.Key))
                    lines.Add(new TcsPaperLine(TcsPaperLineKind.Gst, Math.Round(rate.Sum(r => r.Taxable) * rate.Key * share / 100m, 2, MidpointRounding.AwayFromZero), name, rate.Key * share));
            }
        }
        foreach (var tcs in invoice.India?.Tcs ?? [])
            lines.Add(new TcsPaperLine(TcsPaperLineKind.Tcs, tcs.Tcs, Rate: tcs.Rate, Goods: tcs.Goods));
        if (invoice.India is { RoundOff: not 0m } rounded)
            lines.Add(new TcsPaperLine(TcsPaperLineKind.RoundOff, rounded.RoundOff));
        lines.Add(new TcsPaperLine(TcsPaperLineKind.Total, invoice.Total));
        return lines;
    }

    #region Deposits

    /// <summary>Each month's TCS with the deposits that paid it, as it stands on <paramref name="today"/>.</summary>
    public static IEnumerable<TdsDepositMonth> DepositMonths(CompanyData data, DateTime today)
    {
        var deposits = data.SupplierTds?.TcsDeposits ?? [];
        var collected = Sales(data)
            .GroupBy(i => SupplierTdsBook.MonthOf(i.IssueDate))
            .ToDictionary(g => g.Key, g => g.Sum(SalesTcs.On));
        foreach (var deposit in deposits)
            collected.TryAdd(SupplierTdsBook.MonthOf(deposit.Month), 0m);
        return collected.OrderBy(c => c.Key).Select(c => Month(c.Key, c.Value, deposits, today));
    }

    /// <summary>The TCS deposits of a tax year, latest month first: every month from the first sale to the last month that has ended or has sales.</summary>
    public static IReadOnlyList<TdsDepositMonth> DepositsTab(CompanyData data, int taxYear, DateTime today)
    {
        var start = new DateTime(taxYear, 4, 1);
        var end = start.AddYears(1);
        var months = DepositMonths(data, today).Where(m => m.Month >= start && m.Month < end).ToList();
        if (months.Count == 0)
            return [];
        var first = months.Min(m => m.Month);
        var lastEnded = SupplierTdsBook.MonthOf(today).AddMonths(-1);
        var last = months.Select(m => m.Month).Append(lastEnded < end ? lastEnded : end.AddMonths(-1)).Max();
        var rows = new List<TdsDepositMonth>();
        for (var month = last; month >= first; month = month.AddMonths(-1))
            rows.Add(months.FirstOrDefault(m => m.Month == month) ?? new TdsDepositMonth(month, null, 0m, null, [], TdsDepositState.NothingTaken));
        return rows;
    }

    private static TdsDepositMonth Month(DateTime month, decimal tcs, IEnumerable<SupplierTdsDeposit> all, DateTime today)
    {
        var deposits = all.Where(d => SupplierTdsBook.MonthOf(d.Month) == month).OrderBy(d => d.PaidOn).ToList();
        if (tcs <= 0 && deposits.Count == 0)
            return new TdsDepositMonth(month, null, 0m, null, [], TdsDepositState.NothingTaken);
        var due = IndiaTcs.DepositDue(month);
        var paid = deposits.Sum(d => d.Tax);
        var state = paid >= tcs && deposits.Count > 0
            ? deposits.Max(d => d.PaidOn).Date > due ? TdsDepositState.PaidLate : TdsDepositState.Paid
            : paid > 0 ? TdsDepositState.Short
            : today.Date > due ? TdsDepositState.Overdue
            : TdsDepositState.ToPay;
        return new TdsDepositMonth(month, null, tcs, due, deposits, state);
    }

    /// <summary>Records a payment of a month's TCS, giving it an id.</summary>
    public static SupplierTdsDeposit AddDeposit(CompanyData data, SupplierTdsDeposit deposit)
    {
        if (string.IsNullOrEmpty(deposit.Id))
            deposit.Id = $"TCSD-{Guid.NewGuid():N}"[..13];
        deposit.Month = SupplierTdsBook.MonthOf(deposit.Month);
        deposit.Form141Supplier = null;
        SupplierTdsBook.Records(data).TcsDeposits.Add(deposit);
        return deposit;
    }

    public static void RemoveDeposit(CompanyData data, SupplierTdsDeposit deposit)
    {
        data.SupplierTds?.TcsDeposits.Remove(deposit);
        SupplierTdsBook.Tidy(data);
    }

    /// <summary>The payments of TCS to the government made between the dates.</summary>
    public static IEnumerable<SupplierTdsDeposit> DepositsBetween(CompanyData data, DateTime from, DateTime to) =>
        IndiaCompany.Is(data) ? (data.SupplierTds?.TcsDeposits ?? []).Where(d => d.PaidOn.Date >= from.Date && d.PaidOn.Date <= to.Date) : [];

    #endregion

    #region Form 143

    /// <summary>The four quarters of the tax year's Form 143.</summary>
    public static IReadOnlyList<TdsReturnQuarter> Returns(CompanyData data, int taxYear, DateTime today) =>
        Enum.GetValues<TdsQuarter>().Select(q => Return(data, taxYear, q, today)).ToList();

    public static TdsReturnQuarter Return(CompanyData data, int taxYear, TdsQuarter quarter, DateTime today)
    {
        var start = SupplierTdsBook.Start(taxYear, quarter);
        var due = IndiaTcs.Form143Due(start);
        var lines = Lines(data, taxYear, quarter);
        var filed = Filed(data, taxYear, quarter);
        var ended = today.Date >= start.AddMonths(3);
        var problems = filed == null && ended && lines.Count > 0 ? Problems(data, taxYear, quarter, DateOnly.FromDateTime(today)) : [];
        var state = filed != null ? TdsReturnState.Filed
            : !ended ? TdsReturnState.Open
            : lines.Count == 0 ? TdsReturnState.NothingTaken
            : problems.Any(p => p.Blocks) ? TdsReturnState.NotReady
            : TdsReturnState.Ready;
        var late = filed == null && lines.Count > 0 && today.Date > due;
        return new TdsReturnQuarter(taxYear, quarter, start, due, lines.Count, lines.Sum(l => l.Tcs.Tcs), state, filed, problems, late);
    }

    public static SupplierTdsReturn? Filed(CompanyData data, int taxYear, TdsQuarter quarter) =>
        data.SupplierTds?.TcsReturns.FirstOrDefault(r => r.TaxYear == taxYear && r.Quarter == (int)quarter);

    /// <summary>Marks the quarter's Form 143 as filed, replacing an earlier mark.</summary>
    public static SupplierTdsReturn MarkFiled(CompanyData data, int taxYear, TdsQuarter quarter, DateTime filedOn, string token)
    {
        var records = SupplierTdsBook.Records(data);
        records.TcsReturns.RemoveAll(r => r.TaxYear == taxYear && r.Quarter == (int)quarter);
        var filed = new SupplierTdsReturn { TaxYear = taxYear, Quarter = (int)quarter, FiledOn = filedOn.Date, Token = TdsText.Digits(token) };
        records.TcsReturns.Add(filed);
        return filed;
    }

    public static void UnmarkFiled(CompanyData data, SupplierTdsReturn filed)
    {
        data.SupplierTds?.TcsReturns.Remove(filed);
        SupplierTdsBook.Tidy(data);
    }

    /// <summary>Everything to fix or know before making the quarter's file, the file's own checks included once the rest are fixed.</summary>
    public static IReadOnlyList<TdsFilingProblem> Problems(CompanyData data, int taxYear, TdsQuarter quarter, DateOnly createdOn)
    {
        var (statement, problems) = Build(data, taxYear, quarter);
        if (statement == null || problems.Any(p => p.Blocks))
            return problems;
        var list = problems.ToList();
        list.AddRange(TdsStatementWriter.Check(statement, createdOn)
            .Select(p => p.Kind)
            .Distinct()
            .Select(kind => new TdsFilingProblem(TdsFilingIssue.FileFormat, FileProblem: kind)));
        return list;
    }

    /// <summary>The quarter's Form 143 statement, or null with the problems that stop it being built. A buyer without a PAN is named in a problem that doesn't block.</summary>
    public static (TdsStatement? Statement, IReadOnlyList<TdsFilingProblem> Problems) Build(CompanyData data, int taxYear, TdsQuarter quarter)
    {
        var problems = SupplierTdsBook.PartyProblems(data);
        var lines = Lines(data, taxYear, quarter);
        foreach (var customer in lines.Where(l => l.Pan == null).Select(l => l.Customer).Distinct())
            problems.Add(new TdsFilingProblem(TdsFilingIssue.SupplierWithoutPan, customer));

        var deposits = data.SupplierTds?.TcsDeposits ?? [];
        var challans = new List<TdsChallan>();
        foreach (var month in lines.GroupBy(l => SupplierTdsBook.MonthOf(l.Invoice.IssueDate)).OrderBy(g => g.Key))
        {
            var tcs = month.Sum(l => l.Tcs.Tcs);
            var paid = deposits.Where(d => SupplierTdsBook.MonthOf(d.Month) == month.Key).OrderBy(d => d.PaidOn).ToList();
            if (paid.Sum(d => d.Tax) < tcs)
            {
                problems.Add(new TdsFilingProblem(TdsFilingIssue.NotPaid, Month: month.Key));
                continue;
            }
            foreach (var deposit in paid)
            {
                if (TdsText.Digits(deposit.BsrCode).Length == 0)
                    problems.Add(new TdsFilingProblem(TdsFilingIssue.NoBsrCode, Month: month.Key));
                if (TdsText.Digits(deposit.ChallanNumber).Length == 0)
                    problems.Add(new TdsFilingProblem(TdsFilingIssue.NoChallanNumber, Month: month.Key));
            }
            challans.AddRange(Allocate(month.ToList(), paid).Select(c => new TdsChallan
            {
                Tax = c.Deposit.Tax,
                Interest = c.Deposit.Interest,
                Fee = c.Deposit.Fee,
                BsrCode = TdsText.Digits(c.Deposit.BsrCode),
                SerialNumber = TdsText.Digits(c.Deposit.ChallanNumber),
                PaidOn = DateOnly.FromDateTime(c.Deposit.PaidOn),
                Deductees = c.Lines.Select(Collectee).ToList()
            }));
        }

        if (problems.Any(p => p.Blocks))
            return (null, problems);

        var (collector, person) = SupplierTdsBook.Parties(data);
        return (new TdsStatement
        {
            Form = TdsForm.Form143,
            TaxYear = taxYear,
            Quarter = quarter,
            Deductor = collector,
            ResponsiblePerson = person,
            PreviousToken = SupplierTdsBook.PreviousToken(data.SupplierTds?.TcsReturns, taxYear, quarter),
            Challans = challans
        }, problems);
    }

    /// <summary>One amount Form 143 reports: a kind of goods on a sale.</summary>
    private sealed record Line(Invoice Invoice, InvoiceTcs Tcs, Customer? Buyer, string Customer, string? Pan);

    private static List<Line> Lines(CompanyData data, int taxYear, TdsQuarter quarter)
    {
        var start = SupplierTdsBook.Start(taxYear, quarter);
        var end = start.AddMonths(3);
        return Sales(data)
            .Where(i => i.IssueDate.Date >= start && i.IssueDate.Date < end)
            .OrderBy(i => i.IssueDate.Date).ThenBy(i => i.CreatedAt)
            .SelectMany(i =>
            {
                var buyer = data.GetCustomer(i.CustomerId);
                var pan = SalesTcs.PanOf(buyer);
                return i.India!.Tcs!.Where(t => t.Tcs > 0).Select(t => new Line(i, t, buyer, buyer?.Name ?? "", pan));
            })
            .ToList();
    }

    private static TdsDeductee Collectee(Line line)
    {
        var on = DateOnly.FromDateTime(line.Invoice.IssueDate);
        var abroad = SalesTcs.IsNonResident(line.Buyer);
        var higher = line.Pan == null && line.Tcs.NoPan;
        return new TdsDeductee
        {
            Pan = line.Pan ?? SupplierTdsBook.NoPanText,
            Name = line.Customer,
            SectionCode = line.Tcs.Code,
            PaidOn = on,
            Amount = line.Tcs.Base,
            Tax = line.Tcs.Tcs,
            DeductedOn = on,
            Rate = line.Tcs.Rate,
            Remark = higher ? 'C' : null,
            Collectee = new TdsCollectee(CollecteeCode(line.Pan, line.Buyer), abroad, abroad ? false : null)
        };
    }

    /// <summary>The kind of buyer from the fourth letter of their PAN; without one, a person unless the record names a company.</summary>
    private static TdsCollecteeCode CollecteeCode(string? pan, Customer? buyer) => pan?[3] switch
    {
        'C' => TdsCollecteeCode.Company,
        'P' => TdsCollecteeCode.Individual,
        'H' => TdsCollecteeCode.HinduUndividedFamily,
        'F' => TdsCollecteeCode.Firm,
        'A' => TdsCollecteeCode.AssociationOfPersons,
        'B' => TdsCollecteeCode.BodyOfIndividuals,
        'J' => TdsCollecteeCode.ArtificialJuridicalPerson,
        null => string.IsNullOrWhiteSpace(buyer?.CompanyName) ? TdsCollecteeCode.Individual : TdsCollecteeCode.Others,
        _ => TdsCollecteeCode.Others
    };

    /// <summary>Puts each line on a deposit of its month, filling each deposit's tax in turn; the last takes any left over.</summary>
    private static IEnumerable<(SupplierTdsDeposit Deposit, List<Line> Lines)> Allocate(List<Line> lines, List<SupplierTdsDeposit> deposits)
    {
        var groups = deposits.Select(d => (Deposit: d, Lines: new List<Line>(), Left: d.Tax)).ToList();
        foreach (var line in lines)
        {
            var index = groups.FindIndex(g => g.Left >= line.Tcs.Tcs);
            if (index < 0)
                index = groups.Count - 1;
            var group = groups[index];
            group.Lines.Add(line);
            groups[index] = group with { Left = group.Left - line.Tcs.Tcs };
        }
        return groups.Where(g => g.Lines.Count > 0).Select(g => (g.Deposit, g.Lines));
    }

    #endregion

    #region Form 133

    /// <summary>Each buyer's Form 133 for every quarter of the tax year that has ended and collected TCS.</summary>
    public static IReadOnlyList<TcsCertificateRow> Certificates(CompanyData data, int taxYear, DateTime today)
    {
        var rows = new List<TcsCertificateRow>();
        foreach (var quarter in Enum.GetValues<TdsQuarter>())
        {
            var start = SupplierTdsBook.Start(taxYear, quarter);
            if (today.Date < start.AddMonths(3))
                continue;
            var filed = Filed(data, taxYear, quarter) != null;
            foreach (var buyer in Lines(data, taxYear, quarter).Where(l => !string.IsNullOrEmpty(l.Invoice.CustomerId)).GroupBy(l => l.Invoice.CustomerId))
            {
                var sent = data.SupplierTds?.TcsCertificates.FirstOrDefault(c => c.TaxYear == taxYear && c.Quarter == (int)quarter && c.CustomerId == buyer.Key);
                rows.Add(new TcsCertificateRow(
                    taxYear, quarter, buyer.Key, buyer.First().Customer, buyer.Sum(l => l.Tcs.Tcs), IndiaTcs.Form133Due(start),
                    sent != null ? TdsCertificateState.Sent : filed ? TdsCertificateState.Ready : TdsCertificateState.NotReady,
                    sent?.SentOn));
            }
        }
        return rows;
    }

    public static SalesTcsCertificate MarkSent(CompanyData data, int taxYear, TdsQuarter quarter, string customerId, DateTime sentOn)
    {
        var records = SupplierTdsBook.Records(data);
        records.TcsCertificates.RemoveAll(c => c.TaxYear == taxYear && c.Quarter == (int)quarter && c.CustomerId == customerId);
        var sent = new SalesTcsCertificate { TaxYear = taxYear, Quarter = (int)quarter, CustomerId = customerId, SentOn = sentOn.Date };
        records.TcsCertificates.Add(sent);
        return sent;
    }

    public static void UnmarkSent(CompanyData data, SalesTcsCertificate sent)
    {
        data.SupplierTds?.TcsCertificates.Remove(sent);
        SupplierTdsBook.Tidy(data);
    }

    #endregion
}
