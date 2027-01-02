using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The tab's Colombian parts: the company as DIAN knows it, the Dataico account and the numbering resolutions.</summary>
public partial class EInvoicingSettingsViewModel
{
    /// <summary>The check digit DIAN works out for the NIT, shown beside it.</summary>
    public string ColombiaCheckDigit => DianIds.CheckDigit(VatNumber) is { } dv ? dv.ToString(CultureInfo.InvariantCulture) : "-";

    public string? ColombiaLegalName
    {
        get => Draft<ColombiaEInvoiceSettings>()?.LegalName;
        set
        {
            if (Draft<ColombiaEInvoiceSettings>() is { } colombia)
                Edit(colombia.LegalName, N(value), v => colombia.LegalName = v);
        }
    }

    public IReadOnlyList<EInvoicingChoice<string>> ColombiaMunicipalityChoices { get; } =
    [
        new("05001", "05001 · Medellín, Antioquia"),
        new("05266", "05266 · Envigado, Antioquia"),
        new("05360", "05360 · Itagüí, Antioquia"),
        new("11001", "11001 · Bogotá, D.C."),
        new("76001", "76001 · Cali, Valle del Cauca"),
        new("08001", "08001 · Barranquilla, Atlántico"),
    ];

    public EInvoicingChoice<string>? SelectedColombiaMunicipality
    {
        get => ColombiaMunicipalityChoices.FirstOrDefault(c => c.Value == Draft<ColombiaEInvoiceSettings>()?.Municipality);
        set
        {
            if (value != null && Draft<ColombiaEInvoiceSettings>() is { } colombia)
                Edit(colombia.Municipality, value.Value, v => colombia.Municipality = v);
        }
    }

    /// <summary>The fiscal responsibilities from box 53 of the RUT, each ticked when the company has it.</summary>
    public IReadOnlyList<ColombiaResponsibilityItem> ColombiaResponsibilities => _colombiaResponsibilities ??= DianCodes.Responsibilities
        .Select(r => new ColombiaResponsibilityItem(r.Key, $"{r.Key} · {r.Value}", this)).ToList();

    private List<ColombiaResponsibilityItem>? _colombiaResponsibilities;

    internal bool HasResponsibility(string code) => Draft<ColombiaEInvoiceSettings>()?.Responsibilities.Contains(code) == true;

    internal void SetResponsibility(string code, bool on)
    {
        if (Draft<ColombiaEInvoiceSettings>() is not { } colombia || colombia.Responsibilities.Contains(code) == on)
            return;
        if (on)
            colombia.Responsibilities.Add(code);
        else
            colombia.Responsibilities.Remove(code);
        Refresh(nameof(ColombiaResponsibilities));
    }

    public string? DataicoAccountId
    {
        get => Draft<ColombiaEInvoiceSettings>()?.AccountId;
        set
        {
            if (Draft<ColombiaEInvoiceSettings>() is { } colombia)
                Edit(colombia.AccountId, N(value), v => colombia.AccountId = v);
        }
    }

    public string? DataicoToken
    {
        get => _credentials.DataicoToken;
        set => Edit(_credentials.DataicoToken, N(value), v => _credentials.DataicoToken = v);
    }

    public bool ColombiaSendsPayroll
    {
        get => Draft<ColombiaEInvoiceSettings>()?.SendsPayroll == true;
        set
        {
            if (Draft<ColombiaEInvoiceSettings>() is { } colombia)
                Edit(colombia.SendsPayroll, value, v => colombia.SendsPayroll = v);
        }
    }

    /// <summary>The numbering resolutions as the tab lists them.</summary>
    public ObservableCollection<DianResolutionRow> ColombiaResolutions { get; } = [];

    public bool HasColombiaResolutions => ColombiaResolutions.Count > 0;

    private void FillColombiaResolutions()
    {
        ColombiaResolutions.Clear();
        foreach (var resolution in Draft<ColombiaEInvoiceSettings>()?.Resolutions ?? [])
            ColombiaResolutions.Add(DianResolutionRow.From(resolution, DateTime.Today));
        OnPropertyChanged(nameof(HasColombiaResolutions));
    }

    /// <summary>Opens the window that adds a resolution, or fetches the ranges DIAN holds for the software through Dataico.</summary>
    public event Action<DianResolution?>? ResolutionRequested;

    [RelayCommand]
    private void AddResolution() => ResolutionRequested?.Invoke(null);

    [RelayCommand]
    private void EditResolution(DianResolutionRow? row) => ResolutionRequested?.Invoke(row?.Resolution);

    /// <summary>Puts a resolution the window saved in the draft, in place of the one it opened on and any with the same number.</summary>
    public void PutResolution(DianResolution? original, DianResolution resolution)
    {
        if (Draft<ColombiaEInvoiceSettings>() is not { } colombia)
            return;
        colombia.Resolutions.RemoveAll(r => ReferenceEquals(r, original)
                                            || (r.Document == resolution.Document && r.Prefix == resolution.Prefix && r.Number == resolution.Number));
        colombia.Resolutions.Add(resolution);
        FillColombiaResolutions();
        Refresh(nameof(ColombiaResolutions));
    }
}

/// <summary>A fiscal responsibility on the DIAN tab, ticked when the company's RUT lists it.</summary>
public sealed class ColombiaResponsibilityItem(string code, string label, EInvoicingSettingsViewModel owner)
{
    public string Label { get; } = label;

    public bool IsChecked
    {
        get => owner.HasResponsibility(code);
        set => owner.SetResponsibility(code, value);
    }
}

/// <summary>A numbering resolution as the DIAN tab lists it: what it numbers, its range and how long it lasts.</summary>
public sealed class DianResolutionRow
{
    public required DianResolution Resolution { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Range { get; init; } = string.Empty;
    public string Validity { get; init; } = string.Empty;
    public string Left { get; init; } = string.Empty;
    public bool IsRunningOut { get; init; }

    public static DianResolutionRow From(DianResolution r, DateTime today)
    {
        var daysLeft = (r.ValidTo.Date - today.Date).Days;
        return new DianResolutionRow
        {
            Resolution = r,
            Title = r.Document == DianResolutionKind.Invoice
                ? "Invoices, prefix {0}".TranslateFormat(r.Prefix)
                : "Support documents, prefix {0}".TranslateFormat(r.Prefix),
            Range = "Resolution {0} of {1}: {2}{3} to {2}{4}".TranslateFormat(r.Number, r.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                r.Prefix, r.From.ToString(CultureInfo.InvariantCulture), r.To.ToString(CultureInfo.InvariantCulture)),
            Validity = "Valid until {0}".TranslateFormat(r.ValidTo.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)),
            Left = !r.Confirmed || r.Next is not { } next
                ? "Check the next number before the first document".Translate()
                : "{0} numbers left, next {1}{2}".TranslateFormat(r.Left.ToString("N0", CultureInfo.InvariantCulture), r.Prefix, next.ToString(CultureInfo.InvariantCulture)),
            IsRunningOut = !r.Confirmed || daysLeft < 60 || r.Left < (r.To - r.From + 1) / 10,
        };
    }
}
