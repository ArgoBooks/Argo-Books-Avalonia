using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.Payroll.Ie;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Sample = ArgoBooks.Tests.Services.Payroll.Ie.IeSampleCompany;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Save and open dialogs that keep what was saved and hand back the files a test queues.</summary>
internal sealed class FakeIeFiles : IIeFileDialogs
{
    public List<(string Title, string FileName, byte[] Bytes)> Saved { get; } = [];

    public List<(string Title, string TypeName, IReadOnlyList<string> Patterns, bool Many)> Opened { get; } = [];

    public Queue<IeChosenFiles> Chosen { get; } = new();

    /// <summary>Whether the save dialog writes the file, or the owner cancels it.</summary>
    public bool Writes { get; set; } = true;

    public Task<IeSavedFile> SaveJsonAsync(string title, string fileName, byte[] bytes)
    {
        if (!Writes)
            return Task.FromResult(new IeSavedFile(false, null));
        Saved.Add((title, fileName, bytes));
        return Task.FromResult(new IeSavedFile(true, $"Saved {fileName}."));
    }

    public Task<IeChosenFiles> OpenAsync(string title, string typeName, IReadOnlyList<string> patterns, bool many)
    {
        Opened.Add((title, typeName, patterns, many));
        return Task.FromResult(Chosen.Count > 0 ? Chosen.Dequeue() : new IeChosenFiles([]));
    }

    public void Choose(params (string Name, string Text)[] files) => Chosen.Enqueue(new IeChosenFiles([.. files.Select(f => new IeChosenFile(f.Name, f.Text))]));

    public string LastText => System.Text.Encoding.UTF8.GetString(Saved[^1].Bytes);
}

/// <summary>Corrib Bakehouse (design section 3) in the app's company on Friday 29 January 2027, for the Irish filing windows.</summary>
public abstract class IeFilingWindowTestBase : ModalViewModelTestBase, IDisposable
{
    protected static readonly DateTime Morning = new(2027, 1, 29, 9, 0, 0);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-ie-u3-" + Guid.NewGuid().ToString("N"));
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _uiCulture = CultureInfo.CurrentUICulture;
    private int _minutes;

    protected IeFilingWindowTestBase()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-IE");
        CompanyData sample = Sample.Company();
        Company.Settings.Company.Name = "Corrib Bakehouse Limited";
        Company.Settings.Company.Country = sample.Settings.Company.Country;
        Company.Settings.Localization.Currency = "EUR";
        Company.Settings.Company.IePayroll = sample.Settings.Company.IePayroll;
        Company.IePayrollFilings = sample.IePayrollFilings;
        Company.Employees.AddRange(sample.Employees);
        foreach (IeAepnEntry aepn in Company.Employees.Select(e => e.Ie?.Aepn).OfType<IeAepnEntry>())
        {
            aepn.Status = "Active";
            aepn.AepnNumber = "1";
        }

        Rates = new IePayrollRateService(new UsCachePlatformService(_cache));
        Rates.GetAll();
        Clock = Morning;
    }

    public new void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        CultureInfo.CurrentUICulture = _uiCulture;
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
        base.Dispose();
    }

    protected IePayrollRateService Rates { get; }

    internal FakeIeFiles Files { get; } = new();

    /// <summary>Now in Irish time, as the windows see it.</summary>
    protected DateTime Clock { get; set; }

    protected bool HasPayroll { get; set; } = true;

    protected List<PayRun> Weeks { get; private set; } = [];

    protected PayRun January { get; private set; } = null!;

    protected PayRun Week(int number) => Weeks[number - 1];

    /// <summary>Approves January's five weekly runs and its monthly run through the real service.</summary>
    protected void RunJanuary(int weeks = 5, bool monthly = true)
    {
        var service = new IePayrollService(rates: Rates);
        Weeks = Sample.RunWeeks(service, Company, weeks);
        if (monthly)
            January = Sample.January(service, Company);
    }

    private DateTime Earlier() => new DateTime(2027, 1, 28, 9, 0, 0).AddMinutes(++_minutes);

    protected IePayrollSubmission File(PayRun run) => IePayrollSubmissionFile.For(Company, run, Earlier(), IeSubmissionScene.AppVersion)!;

    /// <summary>Records the run's file and imports Revenue's response accepting every payslip, the day before.</summary>
    protected IeSubmission Accept(PayRun run)
    {
        IePayrollSubmission file = File(run);
        IeSubmission recorded = IePayrollSubmissionFile.Record(Company, file).Submission!;
        IeResponseRead read = IeSubmissionResponseImporter.Read(Company, recorded, IeSubmissionScene.Completed(file), Earlier());
        return IeSubmissionResponseImporter.Apply(Company, read).Submission!;
    }

    /// <summary>The morning of 29 January: weeks 1 to 4 accepted, their MyFutureFund files uploaded and paid on each pay date.</summary>
    protected void MorningOf29January()
    {
        RunJanuary();
        foreach (PayRun run in Weeks.Take(4))
        {
            Accept(run);
            if (IeMyFutureFundFile.For(Company, run, run.PayDate.AddHours(10), IeSubmissionScene.AppVersion) is { } mff)
            {
                IeMyFutureFundFile.Record(Company, mff);
                IeMyFutureFundFile.MarkUploaded(Company, mff, run.PayDate.AddHours(11));
            }
        }
        foreach (IeDue due in IeRemittances.Dues(Company, 2027, Rates).Where(d => d.Payee == IePayee.Naersa && d.PeriodStart < Sample.January29).ToList())
            IeRemittances.Record(Company, due, due.PeriodStart, null, 0m);
    }

    /// <summary>Every January run accepted, as IE11 shows the statement.</summary>
    protected void AllJanuaryAccepted()
    {
        MorningOf29January();
        Accept(Week(5));
        Accept(January);
    }

    /// <summary>The Due dates rows the Irish provider gives on the day, as the Due dates window would open them.</summary>
    protected IReadOnlyList<DueDateRow> DueRows(DateTime? today = null) =>
        new DueDatesService(new IePayrollDueDates(Rates)).Between(Company, today ?? Sample.January29, new DateTime(2027, 12, 31));

    protected Func<DateTime> Now => () => Clock;
}
