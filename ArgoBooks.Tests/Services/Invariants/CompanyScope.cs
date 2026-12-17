using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services;
using ArgoBooks.Services;

namespace ArgoBooks.Tests.Services.Invariants;

/// <summary>
/// Makes a company the one the app's view models work on, with the shared exchange rates in place and an
/// empty undo history, then puts everything back as it was found.
/// </summary>
internal sealed class CompanyScope : IDisposable
{
    private readonly CompanyManager? _priorManager;
    private readonly ExchangeRateService? _priorRates;

    private CompanyScope(CompanyData data, ExchangeRateService rates)
    {
        _priorManager = App.CompanyManager;
        _priorRates = ReportHelpers.SetInstance(rates);
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        App.UndoRedoManager.Clear();
    }

    public static CompanyScope Enter(CompanyData data, ExchangeRateService rates) => new(data, rates);

    public static UndoRedoManager Undo => App.UndoRedoManager;

    public void Dispose()
    {
        App.UndoRedoManager.Clear();
        App.SetCompanyManagerForTesting(_priorManager);
        ReportHelpers.SetInstance(_priorRates);
    }
}
