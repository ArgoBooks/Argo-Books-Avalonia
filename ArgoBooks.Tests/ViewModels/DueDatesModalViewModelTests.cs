using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.DueDates;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The Due dates window and its reminders, with the India design's S23 sample on 15 January 2027.</summary>
public class DueDatesModalViewModelTests : ModalViewModelTestBase
{
    public DueDatesModalViewModelTests()
    {
        Company.Settings.Localization.Currency = "INR";
    }

    private static DueDatesModalViewModel Window(DueDatesService? service = null) =>
        new(service ?? S23DueDates.Service(), () => S23DueDates.Today);

    [Fact]
    public void S23_ShowsEveryRowAsTheDesignWritesIt()
    {
        var window = Window();

        window.Open();

        Assert.True(window.IsOpen);
        Assert.Equal(
        [
            ("Fri 15 Jan", "PF (EPFO): upload ECR and pay", "December pay", "26,608.00", "Due today", IndiaTone.Warning),
            ("Fri 15 Jan", "ESI (ESIC): upload contributions and pay", "December pay", "2,260.00", "Due today", IndiaTone.Warning),
            ("Fri 15 Jan", "Labour Welfare Fund, Maharashtra", "July–December", "500.00", "Paid 12 Jan", IndiaTone.Good),
            ("Mon 18 Jan", "Final pay for Amit Shinde", "Left 15 Jan", "20,407.00", "Due", IndiaTone.Warning),
            ("Wed 20 Jan", "GSTR-3B and GST payment", "December", "1,27,742.00", "Due", IndiaTone.Warning),
            ("Sun 31 Jan", "Form 138 (was 24Q): TDS on salaries", "Oct–Dec", "", "Ready", IndiaTone.Info),
            ("Sun 31 Jan", "Form 140 (was 26Q): TDS on supplier payments", "Oct–Dec", "", "Ready", IndiaTone.Info),
            ("Sun 31 Jan", "Labour Welfare Fund return (Form A-1)", "July–December", "", "Open", IndiaTone.Neutral),
            ("Sun 7 Feb", "TDS deposit: salaries and supplier payments", "January", "", "Open", IndiaTone.Neutral),
            ("Thu 11 Feb", "GSTR-1", "January", "", "Open", IndiaTone.Neutral),
            ("Sat 20 Feb", "GSTR-3B and GST payment", "January", "", "Open", IndiaTone.Neutral),
            ("Mon 15 Mar", "Advance tax: the whole year", "2026-27", "1,12,320.00", "Open", IndiaTone.Neutral),
            ("Mon 15 Mar", "Professional Tax return (Form III)", "2026-27", "9,500.00", "Open", IndiaTone.Neutral),
        ], window.DueDates.Select(r => (r.DateText, r.What, r.For, r.AmountText, r.Status, r.Tone)));
    }

    [Fact]
    public void S23_ShowsTheNext60DaysOfEveryKind_AndNamesTheRestOfTheYear()
    {
        var window = Window();

        window.Open();

        Assert.Equal("Next 60 days", window.Spans[window.SpanIndex]);
        Assert.Equal("All", window.Kinds[window.KindIndex]);
        Assert.Equal(["Next 30 days", "Next 60 days", "Next 90 days", "Rest of 2026-27"], window.Spans);
        Assert.Equal(["All", "GST", "Payroll", "TDS", "Income tax"], window.Kinds);
    }

    [Fact]
    public void ChoosingAKind_ShowsOnlyThoseRows()
    {
        var window = Window();
        window.Open();

        window.KindIndex = 4;

        Assert.Equal(["Advance tax: the whole year"], window.DueDates.Select(r => r.What));
    }

    [Fact]
    public void OpenedForAKind_StartsFilteredToIt()
    {
        var window = Window();

        window.Open(DueDateKind.Gst);

        Assert.Equal("GST", window.Kinds[window.KindIndex]);
        Assert.Equal(3, window.DueDates.Count);
    }

    [Fact]
    public void ChoosingTheNext30Days_StopsAt14February()
    {
        var window = Window();
        window.Open();

        window.SpanIndex = 0;

        Assert.Equal("Thu 11 Feb", window.DueDates[^1].DateText);
        Assert.Equal(10, window.DueDates.Count);
    }

    [Fact]
    public void RestOfTheYear_RunsTo31March()
    {
        Assert.Equal(new DateTime(2027, 3, 31), DueDatesModalViewModel.Until(S23DueDates.Today, 3));
    }

    [Fact]
    public void WithNothingDue_SaysSo()
    {
        var window = Window(new DueDatesService());

        window.Open();

        Assert.False(window.HasDueDates);
        Assert.Empty(window.DueDates);
    }

    [Fact]
    public void AnExtendedDate_ShowsTheOldDateStruckThrough()
    {
        var window = Window(new DueDatesService(new S23DueDates.Provider("gst",
            S23DueDates.Item("gst:gstr3b:2027-01", new DateTime(2027, 2, 27), DueDateKind.Gst, new("GSTR-3B and GST payment"), new("January"),
                extendedFrom: new DateTime(2027, 2, 20)))));

        window.Open();

        var row = Assert.Single(window.DueDates);
        Assert.True(row.IsExtended);
        Assert.Equal("Sat 27 Feb", row.DateText);
        Assert.Equal("Sat 20 Feb", row.ExtendedFromText);
    }

    [Fact]
    public void AFiledReturn_SaysWhenItWasFiled()
    {
        var window = Window(new DueDatesService(new S23DueDates.Provider("gst",
            S23DueDates.Item("gst:gstr3b:2026-12", new DateTime(2027, 1, 20), DueDateKind.Gst, new("GSTR-3B and GST payment"), new("December"),
                1_27_742m, DueDateTask.File, doneOn: new DateTime(2027, 1, 19)))));

        window.Open();

        Assert.Equal("Filed 19 Jan", Assert.Single(window.DueDates).Status);
    }

    [Fact]
    public void ClickingARow_ClosesTheWindow_AndOpensWhatTheItemNames()
    {
        DueDateRow? opened = null;
        DueDatesModalViewModel.RegisterOpener("test-final-settlement", row => opened = row);
        var window = Window(new DueDatesService(new S23DueDates.Provider("payroll",
            S23DueDates.Item("payroll:final-pay:amit-shinde", new DateTime(2027, 1, 18), DueDateKind.Payroll, new("Final pay for {0}", "Amit Shinde"),
                new("Left {0}", new DateTime(2027, 1, 15)), 20_407m) with { Opens = "test-final-settlement" })));
        window.Open();

        window.DueDates[0].OpenCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Equal("payroll:final-pay:amit-shinde", opened?.Id);
    }

    [Fact]
    public void IndiaPayrollRows_WithoutThePayrollPlan_OpenNeitherThePaymentsNorTheFilingsWindow()
    {
        Company.Settings.Company.Country = "India";
        var shell = new AppShellViewModel();
        IndiaRemittanceModalViewModel payments = shell.IndiaRemittanceModalViewModel;
        IndiaPayrollFilingsModalViewModel filings = shell.IndiaPayrollFilingsModalViewModel;
        var window = Window(new DueDatesService(new S23DueDates.Provider("payroll",
            S23DueDates.Item("payroll:epfo:2026-12", new DateTime(2027, 1, 15), DueDateKind.Payroll, new("PF (EPFO)"), new("December pay"), 26_608m)
                with { Opens = IndiaPayrollDueDates.Opens },
            S23DueDates.Item(IndiaPayrollDueDates.Form138Prefix + "2026-Q3", new DateTime(2027, 1, 31), DueDateKind.Payroll, new("Form 138"), new("Oct–Dec"),
                task: DueDateTask.File) with { Opens = IndiaPayrollDueDates.FilingsOpens })));

        foreach (string id in new[] { "payroll:epfo:2026-12", IndiaPayrollDueDates.Form138Prefix + "2026-Q3" })
        {
            window.Open();
            window.DueDates.Single(r => r.Row.Id == id).OpenCommand.Execute(null);
        }

        Assert.False(payments.IsPayDuesOpen);
        Assert.False(filings.IsPayrollFilingsOpen);
    }

    [Fact]
    public void TheReminderBox_ReadsAndSavesTheCompanysSetting()
    {
        Company.Settings.Notifications.DueDateReminders = false;
        var window = Window();

        window.Open();
        Assert.False(window.RemindBeforeDueDates);
        Assert.False(Company.ChangesMade);

        window.RemindBeforeDueDates = true;

        Assert.True(Company.Settings.Notifications.DueDateReminders);
        Assert.True(Company.ChangesMade);
    }

    [Fact]
    public void S23_RemindersOn15January_NameEachDateItsDayAndAmount()
    {
        var notices = DueDateReminders.For(Company, S23DueDates.Today, S23DueDates.Service());

        Assert.Equal(
        [
            new DueDateNotice("PF (EPFO): upload ECR and pay", "Due today · December pay · ₹26,608.00"),
            new DueDateNotice("ESI (ESIC): upload contributions and pay", "Due today · December pay · ₹2,260.00"),
            new DueDateNotice("Final pay for Amit Shinde", "Due Mon 18 Jan · Left 15 Jan · ₹20,407.00"),
        ], notices);
    }

    [Fact]
    public void Reminders_OfALateDate_SayHowLongAgo()
    {
        var service = new DueDatesService(new S23DueDates.Provider("gst",
            S23DueDates.Item("gst:gstr3b:2026-11", new DateTime(2026, 12, 21), DueDateKind.Gst, new("GSTR-3B and GST payment"), DueText.Month(new DateTime(2026, 11, 1)),
                task: DueDateTask.File)));

        var notice = Assert.Single(DueDateReminders.For(Company, S23DueDates.Today, service));

        Assert.Equal("Overdue since Mon 21 Dec · November", notice.Message);
    }

    [Fact]
    public void Reminders_ComeAsOneNotification_WhenThereAreMoreThanThree()
    {
        var notices = DueDateReminders.For(Company, new DateTime(2027, 1, 17), S23DueDates.Service());

        var notice = Assert.Single(notices);
        Assert.Equal("Due dates", notice.Title);
        Assert.Equal("4 returns and payments are due within 3 days or overdue.", notice.Message);
    }

    [Fact]
    public void Reminders_AreOff_WhenTheCompanyTurnedThemOff()
    {
        Company.Settings.Notifications.DueDateReminders = false;

        Assert.Empty(DueDateReminders.For(Company, S23DueDates.Today, S23DueDates.Service()));
    }
}
