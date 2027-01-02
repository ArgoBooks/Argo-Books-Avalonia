using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Pakistan;
using ArgoBooks.Core.Services.Pakistan;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One line of Annex-C as the window shows it.</summary>
public sealed record FbrAnnexCRowView(
    string Number, string BuyerName, string BuyerId, string BuyerType, bool Unregistered, string Supply, string InvoiceNumber, string Date,
    string Description, string HsCode, string Quantity, string Value, string SalesTax, string FurtherTax, string Withheld);

/// <summary>The window that lists a month's invoices as IRIS loads them into Annex-C, with the totals the return takes from them.</summary>
public partial class FbrAnnexCModalViewModel : ViewModelBase
{
    private static readonly CultureInfo Pk = CultureInfo.GetCultureInfo("en-PK");

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    public ObservableCollection<FbrAnnexCRowView> Rows { get; } = [];

    [ObservableProperty]
    private string _totalValue = string.Empty;

    [ObservableProperty]
    private string _totalSalesTax = string.Empty;

    [ObservableProperty]
    private string _totalFurtherTax = string.Empty;

    [ObservableProperty]
    private string _totalWithheld = string.Empty;

    [ObservableProperty]
    private string _totalsLine = string.Empty;

    [ObservableProperty]
    private string _countLine = string.Empty;

    [ObservableProperty]
    private string _annexILine = string.Empty;

    [ObservableProperty]
    private string? _notPostedLine;

    public void Open(CompanyData data, DateTime start, DateTime end)
    {
        var annex = FbrAnnexC.For(data, start, end);
        var month = start.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
        var ntn = FbrDigitalInvoicing.SellerNtn(data) ?? string.Empty;
        var dates = FbrDigitalInvoicing.ReturnDates(start);
        Title = "Annex-C, domestic sales invoices · {0}".TranslateFormat(month);
        Subtitle = "The invoices FBR has for NTN {0}. IRIS loads them into Annex-C; check them there and submit it by {1}.".TranslateFormat(
            ntn, DateFormatService.Format(dates.AnnexC));

        Rows.Clear();
        foreach (var row in annex.Rows)
        {
            Rows.Add(new FbrAnnexCRowView(
                row.Number.ToString(CultureInfo.InvariantCulture),
                row.BuyerName,
                string.IsNullOrWhiteSpace(row.BuyerId) ? "No NTN or CNIC".Translate() : row.BuyerId,
                row.BuyerType == FbrBuyerType.Registered ? "Registered".Translate() : "Unregistered".Translate(),
                row.BuyerType == FbrBuyerType.Unregistered,
                row.FromProvince == row.ToProvince
                    ? FbrDigitalInvoicing.ProvinceName(row.ToProvince)
                    : "{0} to {1}".TranslateFormat(FbrDigitalInvoicing.ProvinceName(row.FromProvince), FbrDigitalInvoicing.ProvinceName(row.ToProvince)),
                row.InvoiceNumber,
                DateFormatService.Format(row.Date),
                row.Description,
                "HS {0} · {1}%".TranslateFormat(row.HsCode, row.Rate.ToString("0.##", CultureInfo.InvariantCulture)),
                $"{row.Quantity.ToString("N0", Pk)} {row.Unit}",
                Amount(row.Value),
                Amount(row.SalesTax),
                row.FurtherTax == 0 ? "-" : Amount(row.FurtherTax),
                row.Withheld == 0 ? "-" : Amount(row.Withheld)));
        }

        TotalValue = Amount(annex.Value);
        TotalSalesTax = Amount(annex.SalesTax);
        TotalFurtherTax = Amount(annex.FurtherTax);
        TotalWithheld = annex.Withheld == 0 ? "-" : Amount(annex.Withheld);
        var invoices = annex.Rows.Select(r => r.InvoiceNumber).Distinct().Count();
        CountLine = "{0} lines from {1} invoices".TranslateFormat(annex.Rows.Count, invoices);
        TotalsLine = "The totals go to rows 9 and 15 (value and sales tax), 16 (withheld) and 23a (further tax) of your STR-7.".Translate();
        var notes = FbrAnnexI.For(data, start, end);
        AnnexILine = notes.Rows.Count switch
        {
            0 => "Annex-I, debit and credit notes: none dated in {0}.".TranslateFormat(month),
            1 => "Annex-I, debit and credit notes: 1 debit note, {0}, taking {1} of value and {2} of sales tax off.".TranslateFormat(
                notes.Rows[0].NoteNumber, Amount(notes.Value), Amount(notes.SalesTax + notes.FurtherTax)),
            var n => "Annex-I, debit and credit notes: {0} debit notes taking {1} of value and {2} of sales tax off.".TranslateFormat(
                n, Amount(notes.Value), Amount(notes.SalesTax + notes.FurtherTax))
        };
        NotPostedLine = annex.NotPosted switch
        {
            0 => null,
            1 => "1 invoice of {0} has no FBR number yet, so it isn't here. Post it before you submit Annex-C.".TranslateFormat(month),
            var n => "{0} invoices of {1} have no FBR number yet, so they aren't here. Post them before you submit Annex-C.".TranslateFormat(n, month)
        };
        IsOpen = true;
    }

    private static string Amount(decimal value) => CurrencyInfo.FormatAmount(value, "PKR");

    [RelayCommand]
    private void Close() => IsOpen = false;
}
