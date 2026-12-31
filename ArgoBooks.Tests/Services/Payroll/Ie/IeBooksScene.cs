using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>Corrib Bakehouse's January 2027 runs approved through the real service, with the rate service its payments and due dates read.</summary>
internal sealed class IeBooksScene : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-ie-e4b-" + Guid.NewGuid().ToString("N"));

    public IeBooksScene(int weeks = 5, bool monthly = true, Action<CompanyData>? before = null)
    {
        Rates = new IePayrollRateService(new UsCachePlatformService(_cache));
        Service = new IePayrollService(rates: Rates);
        Data = IeSampleCompany.Company();
        before?.Invoke(Data);
        Weeks = IeSampleCompany.RunWeeks(Service, Data, weeks);
        January = monthly ? IeSampleCompany.January(Service, Data) : null!;
    }

    public IePayrollRateService Rates { get; }

    public IePayrollService Service { get; }

    public CompanyData Data { get; }

    public List<PayRun> Weeks { get; }

    public PayRun January { get; }

    public PayRun Week(int number) => Weeks[number - 1];

    public void Dispose()
    {
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
    }
}
