using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Tds;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.India;

/// <summary>A bill from a supplier the company deducts TDS from, as the TDS window's Deducted tab lists it.</summary>
/// <param name="Bill">The bill.</param>
/// <param name="Supplier">The supplier's name.</param>
/// <param name="Pan">The supplier's PAN, or null when they haven't given a valid one.</param>
/// <param name="Rate">The rate of the bill's own TDS, or of the usual rate while it takes none.</param>
/// <param name="Tds">What the bill took: on itself and on the earlier bills it caught up.</param>
/// <param name="PaidOn">The day the month's TDS was paid to the government, or null while it isn't, or when the bill took nothing.</param>
/// <param name="TakenLater">The TDS a later bill took on this one when the year passed its limit.</param>
/// <param name="LaterBillDate">The date of that later bill.</param>
public sealed record TdsDeductedBill(
    Expense Bill, string Supplier, string? Pan, SupplierTdsDeduction Deduction, decimal Rate, decimal Tds,
    DateTime? PaidOn, decimal TakenLater, DateTime? LaterBillDate)
{
    public DateTime Date => Bill.Date.Date;

    public decimal Base => Deduction.Base;

    public TdsPayment Payment => Deduction.Payment;
}

/// <summary>Where a month's TDS stands with the government.</summary>
public enum TdsDepositState
{
    /// <summary>No bill of the month took TDS.</summary>
    NothingTaken,

    /// <summary>Not paid, and its day hasn't passed.</summary>
    ToPay,

    Overdue,

    /// <summary>Paid, but less than was taken.</summary>
    Short,

    Paid,

    PaidLate
}

/// <summary>A month's TDS and the deposits that paid it: the monthly challan, or one supplier's Form 141.</summary>
/// <param name="Month">The month's first day.</param>
/// <param name="Form141Supplier">The supplier a Form 141 deposit is for, or null for the monthly challan.</param>
/// <param name="Due">The day it must be paid by, or null when nothing was taken.</param>
public sealed record TdsDepositMonth(
    DateTime Month, string? Form141Supplier, decimal Tds, DateTime? Due, IReadOnlyList<SupplierTdsDeposit> Deposits, TdsDepositState State)
{
    public decimal Paid => Deposits.Sum(d => d.Tax);

    public DateTime? PaidOn => Deposits.Count == 0 ? null : Deposits.Max(d => d.PaidOn);

    public bool IsForm141 => Form141Supplier != null;

    public bool IsPaid => State is TdsDepositState.Paid or TdsDepositState.PaidLate;
}

/// <summary>Where a quarter's Form 140 statement stands.</summary>
public enum TdsReturnState
{
    /// <summary>The quarter hasn't ended.</summary>
    Open,

    /// <summary>No TDS was taken in the quarter, so no statement is needed.</summary>
    NothingTaken,

    /// <summary>Something must be fixed before the file can be made.</summary>
    NotReady,

    Ready,

    Filed
}

/// <summary>What stops a quarter's Form 140 file being made, or is worth knowing first.</summary>
public enum TdsFilingIssue
{
    NoTan,
    NoCompanyPan,
    NoResponsiblePerson,

    /// <summary>A supplier has no PAN, so the statement marks their TDS as taken at the higher rate. Worth knowing, but nothing to fix.</summary>
    SupplierWithoutPan,

    /// <summary>A supplier's TDS was taken at the usual rate, but their PAN is now missing, so the statement can't name them.</summary>
    SupplierPanMissing,

    /// <summary>A month's TDS isn't recorded as paid in full.</summary>
    NotPaid,
    NoBsrCode,
    NoChallanNumber,

    /// <summary>A rule of the file format, named by <see cref="TdsFilingProblem.FileProblem"/>.</summary>
    FileFormat
}

/// <summary>A problem with a quarter's statement, with the supplier or month it is about.</summary>
public sealed record TdsFilingProblem(TdsFilingIssue Issue, string? Supplier = null, DateTime? Month = null, TdsProblem? FileProblem = null)
{
    /// <summary>Whether it stops the file being made.</summary>
    public bool Blocks => Issue != TdsFilingIssue.SupplierWithoutPan;
}

/// <summary>A quarter's row on the Quarterly returns tab.</summary>
/// <param name="Lines">The deductee lines the statement reports: one per amount TDS was taken on.</param>
public sealed record TdsReturnQuarter(
    int TaxYear, TdsQuarter Quarter, DateTime Start, DateTime Due, int Lines, decimal Tds, TdsReturnState State,
    SupplierTdsReturn? Filed, IReadOnlyList<TdsFilingProblem> Problems, bool IsLate);

/// <summary>Where a supplier's Form 131 certificate for a quarter stands.</summary>
public enum TdsCertificateState
{
    /// <summary>The quarter's statement isn't filed yet, so the portal has no certificate to download.</summary>
    NotReady,

    Ready,
    Sent
}

/// <summary>A supplier's Form 131 certificate for a quarter, due fifteen days after the statement.</summary>
public sealed record TdsCertificateRow(
    int TaxYear, TdsQuarter Quarter, string SupplierId, string Supplier, decimal Tds, DateTime Due, TdsCertificateState State, DateTime? SentOn);

/// <summary>The TDS an Indian company took from suppliers' bills, what it paid and filed, the Form 140 statement each quarter, and what it still owes.</summary>
public static class SupplierTdsBook
{
    /// <summary>What a statement writes for a supplier without a PAN, with remark C for the higher rate.</summary>
    public const string NoPanText = "PANNOTAVBL";

    /// <summary>Every bill of a supplier the company deducts TDS from, whatever it took.</summary>
    public static IEnumerable<Expense> Bills(CompanyData data) =>
        IndiaCompany.Is(data) ? data.Expenses.Where(e => e.Tds != null) : [];

    /// <summary>The records, created when the first is added.</summary>
    public static SupplierTdsRecords Records(CompanyData data) => data.SupplierTds ??= new SupplierTdsRecords();

    /// <summary>Drops the records once they are empty, so a company that never used them keeps no file for them.</summary>
    public static void Tidy(CompanyData data)
    {
        if (data.SupplierTds is { IsEmpty: true })
            data.SupplierTds = null;
    }

    #region Deducted

    /// <summary>The bills dated in the quarter of the tax year, in date order.</summary>
    public static IReadOnlyList<TdsDeductedBill> Deducted(CompanyData data, int taxYear, TdsQuarter quarter)
    {
        var start = Start(taxYear, quarter);
        var end = start.AddMonths(3);
        var bills = Bills(data).ToList();
        var months = DepositMonths(data, DateTime.MaxValue).ToDictionary(m => (m.Month, m.Form141Supplier));
        return bills
            .Where(b => b.Date.Date >= start && b.Date.Date < end)
            .OrderBy(b => b.Date.Date).ThenBy(b => b.CreatedAt)
            .Select(b =>
            {
                var deduction = b.Tds!;
                var supplier = b.SupplierId is { } id ? data.GetSupplier(id) : null;
                var later = bills.SelectMany(o => (o.Tds?.Rows ?? []).Where(r => r.EarlierBillId == b.Id).Select(r => (Bill: o, Row: r))).ToList();
                var month = months.GetValueOrDefault((MonthOf(b.Date), deduction.Form141 ? b.SupplierId : null));
                var ownRate = deduction.Rows.FirstOrDefault(r => r.EarlierBillId == null)?.Rate ?? deduction.Rows.FirstOrDefault()?.Rate;
                return new TdsDeductedBill(
                    b, supplier?.Name ?? "", PanOf(supplier), deduction,
                    ownRate ?? UsualRate(deduction, supplier),
                    deduction.Total,
                    deduction.Total > 0 && month is { IsPaid: true } ? month.PaidOn : null,
                    later.Sum(l => l.Row.Tds),
                    later.Select(l => (DateTime?)l.Bill.Date.Date).Min());
            })
            .ToList();
    }

    private static decimal UsualRate(SupplierTdsDeduction deduction, Models.Entities.Supplier? supplier) =>
        deduction.NoPan
            ? IndiaTds.NoPanRateFor(deduction.Payment, deduction.Form141)
            : IndiaTds.RateFor(deduction.Payment, supplier?.India?.Pan, deduction.Form141);

    #endregion

    #region Deposits

    /// <summary>Each month's TDS with its deposits, as it stands on <paramref name="today"/>: one per month for the challan, and one per supplier for Form 141.</summary>
    public static IEnumerable<TdsDepositMonth> DepositMonths(CompanyData data, DateTime today)
    {
        var deposits = data.SupplierTds?.Deposits ?? [];
        var taken = Bills(data)
            .Where(b => b.Tds!.Total > 0)
            .GroupBy(b => (Month: MonthOf(b.Date), Supplier: b.Tds!.Form141 ? b.SupplierId : null))
            .ToDictionary(g => g.Key, g => g.Sum(b => b.Tds!.Total));
        foreach (var deposit in deposits)
            taken.TryAdd((MonthOf(deposit.Month), deposit.Form141Supplier), 0m);

        return taken
            .OrderBy(t => t.Key.Month).ThenBy(t => t.Key.Supplier, StringComparer.Ordinal)
            .Select(t => Month(t.Key.Month, t.Key.Supplier, t.Value, deposits, today));
    }

    /// <summary>The Deposits tab for a tax year, latest month first: every month from the first bill to the last month that has ended or has bills, and each supplier's Form 141.</summary>
    public static IReadOnlyList<TdsDepositMonth> DepositsTab(CompanyData data, int taxYear, DateTime today)
    {
        var start = new DateTime(taxYear, 4, 1);
        var end = start.AddYears(1);
        var months = DepositMonths(data, today).Where(m => m.Month >= start && m.Month < end).ToList();
        var billMonths = Bills(data).Select(b => MonthOf(b.Date)).Where(m => m >= start && m < end).ToList();
        if (billMonths.Count == 0 && months.Count == 0)
            return [];

        var first = billMonths.Concat(months.Select(m => m.Month)).Min();
        var lastEnded = MonthOf(today).AddMonths(-1);
        var last = billMonths.Concat(months.Select(m => m.Month)).Append(lastEnded < end ? lastEnded : end.AddMonths(-1)).Max();
        var rows = new List<TdsDepositMonth>();
        for (var month = last; month >= first; month = month.AddMonths(-1))
        {
            var challan = months.FirstOrDefault(m => m.Month == month && !m.IsForm141);
            rows.Add(challan ?? new TdsDepositMonth(month, null, 0m, null, [], TdsDepositState.NothingTaken));
            rows.AddRange(months.Where(m => m.Month == month && m.IsForm141));
        }
        return rows;
    }

    private static TdsDepositMonth Month(DateTime month, string? form141Supplier, decimal tds, IEnumerable<SupplierTdsDeposit> all, DateTime today)
    {
        var deposits = all.Where(d => MonthOf(d.Month) == month && d.Form141Supplier == form141Supplier).OrderBy(d => d.PaidOn).ToList();
        if (tds <= 0 && deposits.Count == 0)
            return new TdsDepositMonth(month, form141Supplier, 0m, null, [], TdsDepositState.NothingTaken);

        var due = IndiaTds.DepositDue(month, form141Supplier != null);
        var paid = deposits.Sum(d => d.Tax);
        var state = paid >= tds && deposits.Count > 0
            ? deposits.Max(d => d.PaidOn).Date > due ? TdsDepositState.PaidLate : TdsDepositState.Paid
            : paid > 0 ? TdsDepositState.Short
            : today.Date > due ? TdsDepositState.Overdue
            : TdsDepositState.ToPay;
        return new TdsDepositMonth(month, form141Supplier, tds, due, deposits, state);
    }

    /// <summary>Records a deposit, giving it an id.</summary>
    public static SupplierTdsDeposit AddDeposit(CompanyData data, SupplierTdsDeposit deposit)
    {
        if (string.IsNullOrEmpty(deposit.Id))
            deposit.Id = $"TDSD-{Guid.NewGuid():N}"[..13];
        deposit.Month = MonthOf(deposit.Month);
        Records(data).Deposits.Add(deposit);
        return deposit;
    }

    public static void RemoveDeposit(CompanyData data, SupplierTdsDeposit deposit)
    {
        data.SupplierTds?.Deposits.Remove(deposit);
        Tidy(data);
    }

    #endregion

    #region Quarterly returns

    /// <summary>The four quarters of the tax year's Form 140.</summary>
    public static IReadOnlyList<TdsReturnQuarter> Returns(CompanyData data, int taxYear, DateTime today) =>
        Enum.GetValues<TdsQuarter>().Select(q => Return(data, taxYear, q, today)).ToList();

    public static TdsReturnQuarter Return(CompanyData data, int taxYear, TdsQuarter quarter, DateTime today)
    {
        var start = Start(taxYear, quarter);
        var due = IndiaTds.Form140Due(start);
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
        return new TdsReturnQuarter(taxYear, quarter, start, due, lines.Count, lines.Sum(l => l.Row.Tds), state, filed, problems, late);
    }

    public static SupplierTdsReturn? Filed(CompanyData data, int taxYear, TdsQuarter quarter) =>
        data.SupplierTds?.Returns.FirstOrDefault(r => r.TaxYear == taxYear && r.Quarter == (int)quarter);

    /// <summary>Marks the quarter's statement as filed, replacing an earlier mark.</summary>
    public static SupplierTdsReturn MarkFiled(CompanyData data, int taxYear, TdsQuarter quarter, DateTime filedOn, string token)
    {
        var records = Records(data);
        records.Returns.RemoveAll(r => r.TaxYear == taxYear && r.Quarter == (int)quarter);
        var filed = new SupplierTdsReturn { TaxYear = taxYear, Quarter = (int)quarter, FiledOn = filedOn.Date, Token = TdsText.Digits(token) };
        records.Returns.Add(filed);
        return filed;
    }

    public static void UnmarkFiled(CompanyData data, SupplierTdsReturn filed)
    {
        data.SupplierTds?.Returns.Remove(filed);
        Tidy(data);
    }

    /// <summary>Whether a token number is the 15 digits the portal gives.</summary>
    public static bool IsToken(string? token) => TdsText.Digits(token) is { Length: 15 } digits && digits.Length == (token ?? "").Trim().Length;

    /// <summary>Everything to fix or know before making the quarter's file, the problems the file's own checks find included once the rest are fixed.</summary>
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

    /// <summary>The quarter's Form 140 statement, or null with the problems that stop it being built.</summary>
    public static (TdsStatement? Statement, IReadOnlyList<TdsFilingProblem> Problems) Build(CompanyData data, int taxYear, TdsQuarter quarter)
    {
        var problems = PartyProblems(data);
        var lines = Lines(data, taxYear, quarter);
        foreach (var supplier in lines.Where(l => l.Deduction.NoPan).Select(l => l.Supplier).Distinct())
            problems.Add(new TdsFilingProblem(TdsFilingIssue.SupplierWithoutPan, supplier));
        foreach (var supplier in lines.Where(l => !l.Deduction.NoPan && l.Pan == null).Select(l => l.Supplier).Distinct())
            problems.Add(new TdsFilingProblem(TdsFilingIssue.SupplierPanMissing, supplier));

        var deposits = data.SupplierTds?.Deposits ?? [];
        var challans = new List<TdsChallan>();
        foreach (var month in lines.GroupBy(l => MonthOf(l.Bill.Date)).OrderBy(g => g.Key))
        {
            var tds = month.Sum(l => l.Row.Tds);
            var paid = deposits.Where(d => !d.IsForm141 && MonthOf(d.Month) == month.Key).OrderBy(d => d.PaidOn).ToList();
            if (tds == 0m)
            {
                challans.Add(new TdsChallan { IsNil = true, Deductees = month.Select(l => Deductee(l, quarter, taxYear)).ToList() });
                continue;
            }
            if (paid.Sum(d => d.Tax) < tds)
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
                Deductees = c.Lines.Select(l => Deductee(l, quarter, taxYear)).ToList()
            }));
        }

        if (problems.Any(p => p.Blocks))
            return (null, problems);

        var (deductor, person) = Parties(data);
        var statement = new TdsStatement
        {
            Form = TdsForm.Form140,
            TaxYear = taxYear,
            Quarter = quarter,
            Deductor = deductor,
            ResponsiblePerson = person,
            PreviousToken = PreviousToken(data.SupplierTds?.Returns, taxYear, quarter),
            Challans = challans
        };
        return (statement, problems);
    }

    /// <summary>What is missing from the company's own details for any of its TDS and TCS statements.</summary>
    internal static List<TdsFilingProblem> PartyProblems(CompanyData data)
    {
        var india = data.Settings.Company.India;
        var problems = new List<TdsFilingProblem>();
        if (!IndianIds.IsTan(india?.Tan))
            problems.Add(new TdsFilingProblem(TdsFilingIssue.NoTan));
        if (!IndianIds.IsPan(india?.Pan))
            problems.Add(new TdsFilingProblem(TdsFilingIssue.NoCompanyPan));
        var responsible = Responsible(data);
        if (responsible == null || string.IsNullOrWhiteSpace(responsible.Name) || string.IsNullOrWhiteSpace(responsible.Designation) || !IndianIds.IsPan(responsible.Pan))
            problems.Add(new TdsFilingProblem(TdsFilingIssue.NoResponsiblePerson));
        return problems;
    }

    /// <summary>The company and its responsible person as a statement names them, once <see cref="PartyProblems"/> finds nothing.</summary>
    internal static (TdsDeductor Deductor, TdsResponsiblePerson Person) Parties(CompanyData data)
    {
        var company = data.Settings.Company;
        var india = company.India!;
        var responsible = Responsible(data)!;
        var address = TdsAddress.From(company.Address, company.City, company.ProvinceState, company.PostalCode);
        return (new TdsDeductor
        {
            Tan = IndianIds.Clean(india.Tan),
            Pan = IndianIds.Clean(india.Pan),
            Name = company.Name,
            Address = address,
            Email = company.Email,
            Phone = company.Phone ?? "",
            Type = DeductorType(company.BusinessType),
            Gstin = IndiaCompany.Gstin(data)
        }, new TdsResponsiblePerson
        {
            Name = responsible.Name,
            Designation = responsible.Designation,
            Pan = IndianIds.Clean(responsible.Pan),
            Address = address,
            Email = company.Email,
            Phone = company.Phone ?? ""
        });
    }

    /// <summary>The token of the latest statement filed before the quarter, which the next one quotes.</summary>
    internal static string? PreviousToken(IEnumerable<SupplierTdsReturn>? filed, int taxYear, TdsQuarter quarter) =>
        filed?.Where(r => r.TaxYear * 10 + r.Quarter < taxYear * 10 + (int)quarter)
            .OrderByDescending(r => r.TaxYear * 10 + r.Quarter)
            .FirstOrDefault()?.Token;

    /// <summary>The person the statements name: the one set in Edit Company, or for a sole proprietor or HUF the owner whose PAN the business uses.</summary>
    public static TdsResponsibleDetails? Responsible(CompanyData data)
    {
        var company = data.Settings.Company;
        if (company.India?.TdsResponsible is { } set)
            return set;
        if (company.BusinessType is not (null or CompanyInfo.SoleProprietorship or CompanyInfo.HinduUndividedFamily))
            return null;
        var owner = IndiaCompany.GstRegistration(data)?.India?.LegalName;
        if (string.IsNullOrWhiteSpace(owner) || !IndianIds.IsPan(company.India?.Pan))
            return null;
        return new TdsResponsibleDetails
        {
            Name = owner,
            Designation = company.BusinessType == CompanyInfo.HinduUndividedFamily ? "Karta" : "Proprietor",
            Pan = IndianIds.Clean(company.India!.Pan)
        };
    }

    internal static TdsDeductorType DeductorType(string? businessType) => businessType switch
    {
        null or CompanyInfo.SoleProprietorship or CompanyInfo.HinduUndividedFamily => TdsDeductorType.IndividualOrHuf,
        CompanyInfo.Partnership or CompanyInfo.Llp => TdsDeductorType.Firm,
        CompanyInfo.Trust or CompanyInfo.Charity => TdsDeductorType.Trust,
        CompanyInfo.CoOperative or CompanyInfo.NonProfit or CompanyInfo.OtherBusinessType => TdsDeductorType.AssociationOfPersons,
        _ => TdsDeductorType.Company
    };

    /// <summary>One amount the statement reports: a row of a bill's TDS, with the bill that holds it.</summary>
    private sealed record Line(Expense Bill, SupplierTdsDeduction Deduction, SupplierTdsRow Row, string Supplier, string? Pan);

    /// <summary>The quarter's Form 140 lines: every row of TDS taken on a bill dated in it, Form 141 left out, the nil-rate certificate rows kept.</summary>
    private static List<Line> Lines(CompanyData data, int taxYear, TdsQuarter quarter)
    {
        var start = Start(taxYear, quarter);
        var end = start.AddMonths(3);
        return Bills(data)
            .Where(b => !b.Tds!.Form141 && b.Date.Date >= start && b.Date.Date < end)
            .OrderBy(b => b.Date.Date).ThenBy(b => b.CreatedAt)
            .SelectMany(b =>
            {
                var supplier = b.SupplierId is { } id ? data.GetSupplier(id) : null;
                // A bill's catch-up rows come first, in the order of the bills they catch up, as the earlier amounts were credited first.
                return b.Tds!.Rows
                    .OrderBy(r => r.EarlierBillId == null ? 1 : 0).ThenBy(r => r.EarlierBillDate)
                    .Select(r => new Line(b, b.Tds, r, supplier?.Name ?? "", PanOf(supplier)));
            })
            .ToList();
    }

    private static TdsDeductee Deductee(Line line, TdsQuarter quarter, int taxYear)
    {
        var deducted = DateOnly.FromDateTime(line.Bill.Date);
        var credited = line.Row.EarlierBillDate is { } earlier ? DateOnly.FromDateTime(earlier) : deducted;
        // An earlier bill from a past quarter is reported on the day its TDS was taken, since every date in the statement falls inside its quarter.
        if (credited < TdsQuarters.Start(taxYear, quarter))
            credited = deducted;
        // The rate the TDS was taken at, not the supplier's PAN today, decides whether the statement reports it as taken without a PAN.
        var noPan = line.Deduction.NoPan;
        return new TdsDeductee
        {
            Pan = noPan ? NoPanText : line.Pan!,
            Name = line.Supplier,
            SectionCode = line.Deduction.SectionCode,
            PaidOn = credited,
            Amount = line.Row.Base,
            Tax = line.Row.Tds,
            DeductedOn = line.Row.Tds > 0 ? deducted : null,
            Rate = line.Row.Rate,
            Remark = noPan ? 'C' : line.Row.Certificate != null ? 'A' : null,
            CertificateNumber = noPan ? null : line.Row.Certificate
        };
    }

    /// <summary>Puts each line on a deposit of its month so that no deposit carries more tax than it paid, keeping the lines' order within each; one deposit takes them all.</summary>
    private static IEnumerable<(SupplierTdsDeposit Deposit, List<Line> Lines)> Allocate(List<Line> lines, List<SupplierTdsDeposit> deposits)
    {
        var taken = deposits.Select(_ => new List<int>()).ToList();
        var left = deposits.Select(d => d.Tax).ToList();
        var rest = Enumerable.Range(0, lines.Count).ToList();

        // A business often pays each kind of payment on its own challan, so a deposit of exactly one section's tax takes that section's lines.
        foreach (var section in rest.GroupBy(i => lines[i].Deduction.SectionCode).ToList())
        {
            var index = Enumerable.Range(0, deposits.Count).FirstOrDefault(d => taken[d].Count == 0 && left[d] == section.Sum(i => lines[i].Row.Tds), -1);
            if (index < 0)
                continue;
            taken[index].AddRange(section);
            left[index] = 0m;
            rest.RemoveAll(section.Contains);
        }

        // The largest go first, each to the fullest deposit that still holds it, which leaves the most room for the rest.
        foreach (var i in rest.OrderByDescending(i => lines[i].Row.Tds))
        {
            var tds = lines[i].Row.Tds;
            var fits = Enumerable.Range(0, deposits.Count).Where(d => left[d] >= tds).ToList();
            var index = fits.Count > 0 ? fits.MinBy(d => left[d]) : Enumerable.Range(0, deposits.Count).MaxBy(d => left[d]);
            taken[index].Add(i);
            left[index] -= tds;
        }

        return Enumerable.Range(0, deposits.Count)
            .Where(d => taken[d].Count > 0)
            .Select(d => (deposits[d], taken[d].Order().Select(i => lines[i]).ToList()));
    }

    #endregion

    #region Certificates

    /// <summary>Each supplier's Form 131 for every quarter of the tax year that has ended and took TDS.</summary>
    public static IReadOnlyList<TdsCertificateRow> Certificates(CompanyData data, int taxYear, DateTime today)
    {
        var rows = new List<TdsCertificateRow>();
        foreach (var quarter in Enum.GetValues<TdsQuarter>())
        {
            var start = Start(taxYear, quarter);
            if (today.Date < start.AddMonths(3))
                continue;
            var filed = Filed(data, taxYear, quarter) != null;
            foreach (var supplier in Lines(data, taxYear, quarter).Where(l => l.Bill.SupplierId != null).GroupBy(l => l.Bill.SupplierId!))
            {
                var sent = data.SupplierTds?.Certificates.FirstOrDefault(c => c.TaxYear == taxYear && c.Quarter == (int)quarter && c.SupplierId == supplier.Key);
                rows.Add(new TdsCertificateRow(
                    taxYear, quarter, supplier.Key, supplier.First().Supplier, supplier.Sum(l => l.Row.Tds), IndiaTds.Form131Due(start),
                    sent != null ? TdsCertificateState.Sent : filed ? TdsCertificateState.Ready : TdsCertificateState.NotReady,
                    sent?.SentOn));
            }
        }
        return rows;
    }

    public static SupplierTdsCertificate MarkSent(CompanyData data, int taxYear, TdsQuarter quarter, string supplierId, DateTime sentOn)
    {
        var records = Records(data);
        records.Certificates.RemoveAll(c => c.TaxYear == taxYear && c.Quarter == (int)quarter && c.SupplierId == supplierId);
        var sent = new SupplierTdsCertificate { TaxYear = taxYear, Quarter = (int)quarter, SupplierId = supplierId, SentOn = sentOn.Date };
        records.Certificates.Add(sent);
        return sent;
    }

    public static void UnmarkSent(CompanyData data, SupplierTdsCertificate sent)
    {
        data.SupplierTds?.Certificates.Remove(sent);
        Tidy(data);
    }

    #endregion

    #region The books

    /// <summary>The part of <paramref name="amount"/>, a bill's total in any currency, that its TDS keeps back from the supplier for the government.</summary>
    public static decimal Withheld(Expense expense, decimal amount) =>
        expense.Tds is { Total: > 0 } tds && expense.Total != 0 ? amount * tds.Total / expense.Total : 0m;

    /// <summary>The payments of supplier TDS to the government made between the dates.</summary>
    public static IEnumerable<SupplierTdsDeposit> DepositsBetween(CompanyData data, DateTime from, DateTime to) =>
        IndiaCompany.Is(data) ? (data.SupplierTds?.Deposits ?? []).Where(d => d.PaidOn.Date >= from.Date && d.PaidOn.Date <= to.Date) : [];

    #endregion

    /// <summary>The first day of the quarter of the tax year.</summary>
    public static DateTime Start(int taxYear, TdsQuarter quarter) => new DateTime(taxYear, 4, 1).AddMonths(3 * ((int)quarter - 1));

    /// <summary>The tax year, as the year it starts in, and quarter a date falls in.</summary>
    public static (int TaxYear, TdsQuarter Quarter) QuarterOf(DateTime date) => TdsQuarters.Of(DateOnly.FromDateTime(date));

    public static DateTime MonthOf(DateTime date) => new(date.Year, date.Month, 1);

    private static string? PanOf(Models.Entities.Supplier? supplier) =>
        IndianIds.IsPan(supplier?.India?.Pan) ? IndianIds.Clean(supplier!.India!.Pan) : null;
}
