using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;

namespace ArgoBooks.ViewModels;

/// <summary>The tab's invoice numbers: the pattern invoices are numbered with, and an optional series of their own for corrective invoices.</summary>
public partial class EInvoicingSettingsViewModel
{
    private string _loadedInvoicePattern = string.Empty;
    private string _invoicePattern = string.Empty;
    private bool _loadedOwnSeries;
    private bool _ownSeries;
    private string _loadedCorrectivePattern = string.Empty;
    private string _correctivePattern = string.Empty;

    private void LoadNumbering(CompanyData data, EInvoiceCountry country)
    {
        var numbering = new DocumentNumbering(data, country);
        _loadedOwnSeries = _ownSeries = data.Settings.DocumentSeries?.Series.Any(s => s.Kind == DocumentKind.CorrectiveInvoice) == true;
        _loadedInvoicePattern = _invoicePattern = numbering.PatternOf(DocumentKind.Invoice);
        _loadedCorrectivePattern = _correctivePattern = _ownSeries
            ? numbering.PatternOf(DocumentKind.CorrectiveInvoice)
            : DocumentNumbering.DefaultPattern(country, DocumentKind.CorrectiveInvoice);
    }

    private string NumberingFingerprint() => $"{_invoicePattern}|{_ownSeries}|{(_ownSeries ? _correctivePattern : string.Empty)}";

    private void SaveNumbering(CompanyData data, EInvoiceCountry country)
    {
        var numbering = new DocumentNumbering(data, country);
        if (_ownSeries && !_loadedOwnSeries)
            numbering.KeepCorrectiveSeries(_correctivePattern.Trim());
        else if (_ownSeries && _correctivePattern != _loadedCorrectivePattern)
            numbering.SetPattern(DocumentKind.CorrectiveInvoice, _correctivePattern.Trim());
        if (_invoicePattern != _loadedInvoicePattern)
            numbering.SetPattern(DocumentKind.Invoice, _invoicePattern.Trim());
    }

    /// <summary>What the placeholders in a pattern mean.</summary>
    public string NumberingHint => IsBrazil
        ? "The invoice's number is its DPS number in series {0}, a running count that never starts again. The Sefin Nacional gives the NFS-e its own number.".TranslateFormat(BrazilDpsSeries ?? "00001")
        : IsCroatia
        ? "Numbers start again at 1 each year. {0} is the running number, {PREMISES} the premises mark and {DEVICE} the device mark.".Translate()
        : "Numbers start again at 1 each year. {YYYY} is the year, {MM} the month, and {0000} the running number with at least that many digits.".Translate();

    /// <summary>The pattern invoices are numbered with, such as FV/{YYYY}/{0000}.</summary>
    public string InvoicePattern
    {
        get => _invoicePattern;
        set => Edit(_invoicePattern, value ?? string.Empty, v => _invoicePattern = v);
    }

    /// <summary>True when corrective invoices and credit notes have a series of their own instead of taking the next invoice number.</summary>
    public bool OwnCorrectiveSeries
    {
        get => _ownSeries;
        set
        {
            if (!CanChangeOwnSeries)
                return;
            Edit(_ownSeries, value, v => _ownSeries = v);
        }
    }

    /// <summary>A corrective series that is saved stays, since documents may already carry its numbers.</summary>
    public bool CanChangeOwnSeries => !_loadedOwnSeries;

    public string CorrectivePattern
    {
        get => _correctivePattern;
        set => Edit(_correctivePattern, value ?? string.Empty, v => _correctivePattern = v);
    }

    public string InvoicePreview => Preview(_invoicePattern, DocumentKind.Invoice, seriesSaved: true);

    public string CorrectivePreview => _ownSeries ? Preview(_correctivePattern, DocumentKind.CorrectiveInvoice, _loadedOwnSeries) : string.Empty;

    /// <summary>What is wrong with a pattern on the tab, in plain words, or null when both are fine.</summary>
    public string? NumberingProblem => _draft == null
        ? null
        : PatternProblem(_invoicePattern) ?? (_ownSeries ? PatternProblem(_correctivePattern) : null);

    public bool HasNumberingProblem => NumberingProblem != null;

    private string Preview(string pattern, DocumentKind kind, bool seriesSaved)
    {
        if (_data == null || _country is not { } country || PatternProblem(pattern) != null)
            return string.Empty;
        var today = DateTime.Today;
        var place = Place();
        var next = seriesSaved ? new DocumentNumbering(_data, country).NextRunningNumber(kind, today, null, place) : 1;
        return "Next number: {0}".TranslateFormat(DocumentNumbering.Format(pattern.Trim(), today.Year, next, today, place));
    }

    private SeriesPlace? Place() =>
        Draft<CroatiaEInvoiceSettings>() is { CurrentPremises: { Length: > 0 } premises, CurrentDevice: { Length: > 0 } device }
            ? new SeriesPlace(premises, device)
            : null;

    private string? PatternProblem(string pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
            return "Enter a pattern for the numbers.".Translate();
        if (RunningNumber().Count(pattern) != 1)
            return "A pattern needs one running number, such as {0000}.".Translate();
        if (IsCroatia && !(Premises().IsMatch(pattern) && Device().IsMatch(pattern)))
            return "Croatian numbers need the premises and device marks, {PREMISES} and {DEVICE}.".Translate();
        if (!IsCroatia && !Year().IsMatch(pattern))
            return "A pattern needs the year, {YYYY}, because numbers start again each year.".Translate();
        return null;
    }

    [GeneratedRegex(@"\{0+\}")]
    private static partial Regex RunningNumber();

    [GeneratedRegex(@"\{YYYY\}", RegexOptions.IgnoreCase)]
    private static partial Regex Year();

    [GeneratedRegex(@"\{PREMISES\}", RegexOptions.IgnoreCase)]
    private static partial Regex Premises();

    [GeneratedRegex(@"\{DEVICE\}", RegexOptions.IgnoreCase)]
    private static partial Regex Device();
}
