using System.Collections.ObjectModel;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Register of Employees the Employees page saves for a chosen year, as a PDF or a spreadsheet.</summary>
public partial class IePayrollHubViewModel
{
    /// <summary>The years the register can cover, newest first.</summary>
    public ObservableCollection<int> RegisterYears { get; } = [];

    [ObservableProperty]
    private int? _registerYear;

    [ObservableProperty]
    private string? _registerMessage;

    /// <summary>Fills the year list from the open company each time the register menu opens.</summary>
    [RelayCommand]
    private void PrepareRegister()
    {
        int? chosen = RegisterYear;
        RegisterMessage = null;
        RegisterYears.Clear();
        if (App.CompanyManager?.CompanyData is not { } data)
            return;
        foreach (int year in IeRegisterOfEmployees.Years(data, DateTime.Today))
            RegisterYears.Add(year);
        RegisterYear = chosen is { } kept && RegisterYears.Contains(kept) ? kept : RegisterYears[0];
    }

    [RelayCommand]
    private async Task SaveRegisterPdfAsync()
    {
        if (App.CompanyManager?.CompanyData is not { } data || RegisterYear is not int year)
            return;
        var t = LanguageServiceTranslationProvider.Instance;
        RegisterMessage = await IePayrollFiles.SavePdfAsync("Save the Register of Employees".Translate(), IeRegisterOfEmployees.FileName(year, "pdf", t),
            () => IeRegisterOfEmployees.Pdf(data, year, t), "Payroll.IeRegisterPdf");
    }

    [RelayCommand]
    private async Task SaveRegisterSpreadsheetAsync()
    {
        if (App.CompanyManager?.CompanyData is not { } data || RegisterYear is not int year)
            return;
        var t = LanguageServiceTranslationProvider.Instance;
        RegisterMessage = await IePayrollFiles.SaveAsync("Save the Register of Employees".Translate(), IeRegisterOfEmployees.FileName(year, "xlsx", t),
            "xlsx", "Spreadsheet (XLSX)".Translate(), () => IeRegisterOfEmployees.Spreadsheet(data, year, t), "Payroll.IeRegisterSpreadsheet",
            saved => "Saved {0}.".TranslateFormat(saved));
    }
}
