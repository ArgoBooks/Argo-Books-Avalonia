using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.ViewModels;

namespace ArgoBooks.IndiaScreens;

/// <summary>
/// The sample shop's due dates on 15 January 2027 as GST, payroll, TDS and income tax give them, for the Due dates window (S23)
/// until each of those parts registers its own provider.
/// </summary>
internal static class SampleDueDates
{
    private static readonly DueText December = DueText.Month(new DateTime(2026, 12, 1));
    private static readonly DueText January = DueText.Month(new DateTime(2027, 1, 1));
    private static readonly DueText OctToDec = DueText.Quarter(new DateTime(2026, 12, 1));
    private static readonly DueText JulyToDecember = new("July–December");
    private static readonly DueText Year = DueText.FinancialYear(IndiaSampleViewModel.Today);
    private static readonly SharedDueRow JanuaryTdsDeposit = new("tds-deposit:2027-01", new DueText("TDS deposit: salaries and supplier payments"));

    public static DueDatesService Service() => new(Gst(), Payroll(), Tds(), IncomeTax());

    private static SampleProvider Gst() => new("gst",
        Item("gst:gstr1:2026-12", 2027, 1, 11, DueDateKind.Gst, "GSTR-1", December, task: DueDateTask.File, doneOn: new DateTime(2027, 1, 10)),
        Item("gst:gstr3b:2026-12", 2027, 1, 20, DueDateKind.Gst, "GSTR-3B and GST payment", December, IndiaSampleViewModel.GstR3bCash, DueDateTask.File, ready: true),
        Item("gst:gstr1:2027-01", 2027, 2, 11, DueDateKind.Gst, "GSTR-1", January, task: DueDateTask.File),
        Item("gst:gstr3b:2027-01", 2027, 2, 20, DueDateKind.Gst, "GSTR-3B and GST payment", January, task: DueDateTask.File));

    private static SampleProvider Payroll()
    {
        var dues = IndiaSampleViewModel.DecemberPayDues.ToDictionary(d => d.Office, d => d.Amount);
        var decemberPay = new DueText("{0} pay", December);
        return new SampleProvider("payroll",
            Item("payroll:tds:2026-12", 2027, 1, 7, DueDateKind.Payroll, "TDS deposit: salaries", December, dues["Income Tax"], doneOn: new DateTime(2027, 1, 6)),
            Item("payroll:epfo:2026-12", 2027, 1, 15, DueDateKind.Payroll, "PF (EPFO): upload ECR and pay", decemberPay, dues["EPFO"], ready: true),
            Item("payroll:esic:2026-12", 2027, 1, 15, DueDateKind.Payroll, "ESI (ESIC): upload contributions and pay", decemberPay, dues["ESIC"], ready: true),
            Item("payroll:lwf:MH:2026-H2", 2027, 1, 15, DueDateKind.Payroll, "Labour Welfare Fund, Maharashtra", JulyToDecember, dues["Labour Welfare Fund, Maharashtra"], doneOn: new DateTime(2027, 1, 12)),
            Item("payroll:final-pay:amit-shinde", 2027, 1, 18, DueDateKind.Payroll, new DueText("Final pay for {0}", "Amit Shinde"),
                new DueText("Left {0}", new DateTime(2027, 1, 15)), 20_407m, ready: true),
            Item("payroll:form138:2026-Q3", 2027, 1, 31, DueDateKind.Payroll, "Form 138 (was 24Q): TDS on salaries", OctToDec, task: DueDateTask.File, ready: true),
            Item("payroll:lwf-return:MH:2026-H2", 2027, 1, 31, DueDateKind.Payroll, "Labour Welfare Fund return (Form A-1)", JulyToDecember, task: DueDateTask.File),
            Item("payroll:tds:2027-01", 2027, 2, 7, DueDateKind.Payroll, "TDS deposit: salaries", January, shared: JanuaryTdsDeposit),
            Item("payroll:pt-return:MH:2026-27", 2027, 3, 15, DueDateKind.Payroll, "Professional Tax return (Form III)", Year, 9_500m, DueDateTask.File));
    }

    private static SampleProvider Tds() => new("tds",
        Item("tds:form140:2026-Q3", 2027, 1, 31, DueDateKind.Tds, "Form 140 (was 26Q): TDS on supplier payments", OctToDec, task: DueDateTask.File, ready: true),
        Item("tds:deposit:2027-01", 2027, 2, 7, DueDateKind.Tds, "TDS deposit: supplier payments", January, shared: JanuaryTdsDeposit));

    private static SampleProvider IncomeTax() => new("income-tax",
        Item("income-tax:advance:2026-27", 2027, 3, 15, DueDateKind.IncomeTax, "Advance tax: the whole year", Year, IndiaSampleViewModel.IncomeTaxFullYear));

    private static DueDateItem Item(string id, int year, int month, int day, DueDateKind kind, string what, DueText forText, decimal? amount = null,
        DueDateTask task = DueDateTask.Pay, bool ready = false, DateTime? doneOn = null, SharedDueRow? shared = null) =>
        Item(id, year, month, day, kind, new DueText(what), forText, amount, task, ready, doneOn, shared);

    private static DueDateItem Item(string id, int year, int month, int day, DueDateKind kind, DueText what, DueText forText, decimal? amount = null,
        DueDateTask task = DueDateTask.Pay, bool ready = false, DateTime? doneOn = null, SharedDueRow? shared = null) => new()
    {
        Id = id,
        Date = new DateTime(year, month, day),
        Kind = kind,
        What = what,
        For = forText,
        Amount = amount,
        Task = task,
        IsReady = ready,
        DoneOn = doneOn,
        SharedRow = shared,
    };

    private sealed class SampleProvider(string id, params DueDateItem[] items) : IDueDateProvider
    {
        public string Id => id;

        public IEnumerable<DueDateItem> DueDates(DueDateQuery query) => items;
    }
}
