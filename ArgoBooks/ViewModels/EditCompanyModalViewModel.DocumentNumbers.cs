using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Core.Services;

namespace ArgoBooks.ViewModels;

/// <summary>The Document numbers row of Edit Company, which an Indian company has because its GST documents are numbered from series.</summary>
public partial class EditCompanyModalViewModel
{
    /// <summary>True when the company being edited is in India.</summary>
    public bool ShowsDocumentNumbers => Countries.NormalizeCountry(Country) == "India";

    /// <summary>The number the next invoice takes, such as "Next invoice: INV/26-27/0462".</summary>
    public string DocumentNumbersSummary => App.CompanyManager?.CompanyData is { } data
        ? "Next invoice: {0}".TranslateFormat(new DocumentNumbering(data).Peek(DocumentKind.TaxInvoice, DateTime.Today))
        : "";

    [RelayCommand]
    private void OpenDocumentNumbers() => App.DocumentNumbersModalViewModel?.Open(ShowDocumentNumbers);

    private void ShowDocumentNumbers()
    {
        OnPropertyChanged(nameof(ShowsDocumentNumbers));
        OnPropertyChanged(nameof(DocumentNumbersSummary));
    }
}
