using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.DueDates;

namespace ArgoBooks.Tests.Services.DueDates;

/// <summary>
/// The sample shop's due dates on Friday 15 January 2027 (India design, section 3 and S23), as GST, payroll, TDS and income tax
/// would give them, plus the December GSTR-1 and salary TDS already done before that day, which the list must leave out.
/// </summary>
internal static class S23DueDates
{
    public static readonly DateTime Today = new(2027, 1, 15);

    private static readonly DueText December = DueText.Month(new DateTime(2026, 12, 1));
    private static readonly DueText January = DueText.Month(new DateTime(2027, 1, 1));
    private static readonly DueText OctToDec = DueText.Quarter(new DateTime(2026, 12, 1));
    private static readonly DueText JulyToDecember = new("July–December");
    private static readonly DueText Year = DueText.FinancialYear(Today);
    private static readonly SharedDueRow JanuaryTdsDeposit = new("tds-deposit:2027-01", new DueText("TDS deposit: salaries and supplier payments"));

    public static DueDatesService Service() => new(Gst(), Payroll(), Tds(), IncomeTax());

    public static Provider Gst() => new("gst",
        Item("gst:gstr1:2026-12", new DateTime(2027, 1, 11), DueDateKind.Gst, new("GSTR-1"), December, task: DueDateTask.File, doneOn: new DateTime(2027, 1, 10)),
        Item("gst:gstr3b:2026-12", new DateTime(2027, 1, 20), DueDateKind.Gst, new("GSTR-3B and GST payment"), December, 1_27_742m, DueDateTask.File, ready: true),
        Item("gst:gstr1:2027-01", new DateTime(2027, 2, 11), DueDateKind.Gst, new("GSTR-1"), January, task: DueDateTask.File),
        Item("gst:gstr3b:2027-01", new DateTime(2027, 2, 20), DueDateKind.Gst, new("GSTR-3B and GST payment"), January, task: DueDateTask.File));

    public static Provider Payroll()
    {
        var decemberPay = new DueText("{0} pay", December);
        return new Provider("payroll",
            Item("payroll:tds:2026-12", new DateTime(2027, 1, 7), DueDateKind.Payroll, new("TDS deposit: salaries"), December, 8_125m, doneOn: new DateTime(2027, 1, 6)),
            Item("payroll:epfo:2026-12", new DateTime(2027, 1, 15), DueDateKind.Payroll, new("PF (EPFO): upload ECR and pay"), decemberPay, 26_608m, ready: true),
            Item("payroll:esic:2026-12", new DateTime(2027, 1, 15), DueDateKind.Payroll, new("ESI (ESIC): upload contributions and pay"), decemberPay, 2_260m, ready: true),
            Item("payroll:lwf:MH:2026-H2", new DateTime(2027, 1, 15), DueDateKind.Payroll, new("Labour Welfare Fund, Maharashtra"), JulyToDecember, 500m,
                doneOn: new DateTime(2027, 1, 12)),
            Item("payroll:final-pay:amit-shinde", new DateTime(2027, 1, 18), DueDateKind.Payroll, new("Final pay for {0}", "Amit Shinde"),
                new DueText("Left {0}", new DateTime(2027, 1, 15)), 20_407m, ready: true),
            Item("payroll:form138:2026-Q3", new DateTime(2027, 1, 31), DueDateKind.Payroll, new("Form 138 (was 24Q): TDS on salaries"), OctToDec,
                task: DueDateTask.File, ready: true),
            Item("payroll:lwf-return:MH:2026-H2", new DateTime(2027, 1, 31), DueDateKind.Payroll, new("Labour Welfare Fund return (Form A-1)"), JulyToDecember,
                task: DueDateTask.File),
            Item("payroll:tds:2027-01", new DateTime(2027, 2, 7), DueDateKind.Payroll, new("TDS deposit: salaries"), January, shared: JanuaryTdsDeposit),
            Item("payroll:pt-return:MH:2026-27", new DateTime(2027, 3, 15), DueDateKind.Payroll, new("Professional Tax return (Form III)"), Year, 9_500m,
                DueDateTask.File));
    }

    public static Provider Tds() => new("tds",
        Item("tds:form140:2026-Q3", new DateTime(2027, 1, 31), DueDateKind.Tds, new("Form 140 (was 26Q): TDS on supplier payments"), OctToDec,
            task: DueDateTask.File, ready: true),
        Item("tds:deposit:2027-01", new DateTime(2027, 2, 7), DueDateKind.Tds, new("TDS deposit: supplier payments"), January, shared: JanuaryTdsDeposit));

    public static Provider IncomeTax() => new("income-tax",
        Item("income-tax:advance:2026-27", new DateTime(2027, 3, 15), DueDateKind.IncomeTax, new("Advance tax: the whole year"), Year, 1_12_320m));

    public static DueDateItem Item(string id, DateTime date, DueDateKind kind, DueText what, DueText forText, decimal? amount = null,
        DueDateTask task = DueDateTask.Pay, bool ready = false, DateTime? doneOn = null, SharedDueRow? shared = null, DateTime? extendedFrom = null) => new()
    {
        Id = id,
        Date = date,
        ExtendedFrom = extendedFrom,
        Kind = kind,
        What = what,
        For = forText,
        Amount = amount,
        Task = task,
        IsReady = ready,
        DoneOn = doneOn,
        SharedRow = shared,
    };

    /// <summary>A provider that gives the same items whatever it is asked.</summary>
    public sealed class Provider(string id, params DueDateItem[] items) : IDueDateProvider
    {
        public string Id => id;

        public IEnumerable<DueDateItem> DueDates(DueDateQuery query) => items;

        public IEnumerable<DueDateKind> KindsFor(CompanyData data) => items.Select(i => i.Kind);
    }
}
