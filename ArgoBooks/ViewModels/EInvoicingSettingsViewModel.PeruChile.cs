using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.EInvoicing.Peruvian;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One of the company's Nubefact series, with the number the next comprobante in it takes.</summary>
public sealed partial class PeruSeriesRow(PeruSeries series, Action changed) : ObservableObject
{
    public string Label => series.Type switch
    {
        PeruDocumentType.Factura => "Facturas".Translate(),
        PeruDocumentType.Boleta => "Boletas".Translate(),
        PeruDocumentType.DebitNote when series.Modifies == PeruDocumentType.Boleta => "Debit notes to boletas".Translate(),
        PeruDocumentType.DebitNote => "Debit notes to facturas".Translate(),
        _ when series.Modifies == PeruDocumentType.Boleta => "Notes to boletas".Translate(),
        _ => "Notes to facturas".Translate()
    };

    public string Serie
    {
        get => series.Serie;
        set
        {
            var text = (value ?? string.Empty).Trim().ToUpperInvariant();
            if (text == series.Serie)
                return;
            series.Serie = text;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Error));
            OnPropertyChanged(nameof(HasError));
            changed();
        }
    }

    /// <summary>Why SUNAT wouldn't take the series, or null: four letters or digits, starting with F for facturas and their notes, B for boletas and theirs.</summary>
    public string? Error
    {
        get
        {
            var letter = PeruDocuments.SeriesLetter(series.Type, series.Modifies);
            if (series.Serie.Length == 0)
                return null;
            if (series.Serie.Length != 4 || !series.Serie.All(char.IsAsciiLetterOrDigit))
                return "A series has four letters or digits, such as {0}001.".TranslateFormat(letter);
            return series.Serie[0] == letter ? null : "This series starts with {0}.".TranslateFormat(letter);
        }
    }

    public bool HasError => Error != null;

    public string NextNumber
    {
        get => series.NextNumber.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 1 || number == series.NextNumber)
                return;
            series.NextNumber = number;
            OnPropertyChanged();
            changed();
        }
    }
}

/// <summary>A DTE type's folios as the settings tab sums them up: the range loaded, the next one, what is left and when they expire.</summary>
public sealed record ChileFolioSummary(string Type, string Range, string Left, string? Expires, bool NeedsAttention)
{
    public bool HasExpires => Expires != null;
}

/// <summary>Peru's and Chile's fields on the tab.</summary>
public partial class EInvoicingSettingsViewModel
{
    public bool IsPeru => _country == EInvoiceCountry.Peru;
    public bool IsChile => _country == EInvoiceCountry.Chile;

    /// <summary>Colombia numbers by its DIAN resolution, and Peru and Chile by their own series and folios, so the general invoice numbering doesn't apply.</summary>
    public bool ShowsInvoiceNumbers => !IsPeru && !IsChile && !IsColombia;

    /// <summary>Opens the folios window; the shell sets it.</summary>
    public static Action? OpenChileFolios { get; set; }

    /// <summary>The day the folio summary counts expiry from; the screens tool fixes it.</summary>
    internal static Func<DateTime> Today { get; set; } = () => DateTime.Today;

    public ObservableCollection<PeruSeriesRow> PeruSeriesRows { get; } = [];

    public ObservableCollection<ChileFolioSummary> ChileFolios { get; } = [];

    private void LoadPeruChile()
    {
        PeruSeriesRows.Clear();
        if (Draft<PeruEInvoiceSettings>() is { } peru)
        {
            if (peru.Series.Count == 0)
            {
                peru.Series.Add(new PeruSeries { Type = PeruDocumentType.Factura, Serie = "F001" });
                peru.Series.Add(new PeruSeries { Type = PeruDocumentType.Boleta, Serie = "B001" });
                peru.Series.Add(new PeruSeries { Type = PeruDocumentType.CreditNote, Modifies = PeruDocumentType.Factura, Serie = "FC01" });
                peru.Series.Add(new PeruSeries { Type = PeruDocumentType.CreditNote, Modifies = PeruDocumentType.Boleta, Serie = "BC01" });
            }
            foreach (var series in peru.Series)
                PeruSeriesRows.Add(new PeruSeriesRow(series, () => Refresh()));
        }
        ChileCertificate = Slot(() => _credentials.ChileCertificate, v => _credentials.ChileCertificate = v,
            () => _credentials.ChileCertificatePassword, v => _credentials.ChileCertificatePassword = v,
            info =>
            {
                if (Draft<ChileEInvoiceSettings>() is not { } chile)
                    return;
                chile.CertificateName = info?.Name;
                chile.CertificateValidTo = info?.ValidTo;
            });
        LoadChileFolios();
    }

    /// <summary>Reads the folios again after the folios window changed them.</summary>
    public void LoadChileFolios()
    {
        ChileFolios.Clear();
        // Folios are saved straight from their own window, so the draft takes them over and saving the tab keeps them.
        if (Live is ChileEInvoiceSettings live && Draft<ChileEInvoiceSettings>() is { } draft)
            draft.Cafs = [.. live.Cafs];
        var chile = Draft<ChileEInvoiceSettings>() ?? Live as ChileEInvoiceSettings;
        if (chile == null)
            return;
        var today = Today();
        foreach (var caf in chile.Cafs.Where(c => c.Left > 0 && !c.IsExpired(today)).OrderBy(c => DteTypes.Issued.ToList().IndexOf(c.Type)))
        {
            var soon = caf.ExpiresOn is { } expires && (expires - today).TotalDays <= 30;
            ChileFolios.Add(new ChileFolioSummary(
                "{0} ({1})".TranslateFormat(DteTypes.Name(caf.Type), caf.Type),
                "Folios {0} to {1}, next {2}".TranslateFormat(caf.From, caf.To, caf.NextFolio),
                caf.Left == 1 ? "1 left".Translate() : "{0} left".TranslateFormat(caf.Left),
                caf.ExpiresOn is { } on ? "Expires {0}".TranslateFormat(DateFormatService.Format(on)) : null,
                soon || caf.Left <= chile.LowFolios));
        }
        OnPropertyChanged(nameof(HasChileFolios));
    }

    public bool HasChileFolios => ChileFolios.Count > 0;

    [RelayCommand]
    private void ManageFolios() => OpenChileFolios?.Invoke();

    #region Peru

    public IReadOnlyList<EInvoicingChoice<string>> PeruRegimeChoices { get; } =
        PeruDocuments.Regimes.Select(r => new EInvoicingChoice<string>(r.Code, r.Name)).ToList();

    public EInvoicingChoice<string>? SelectedPeruRegime
    {
        get => PeruRegimeChoices.FirstOrDefault(c => c.Value == Draft<PeruEInvoiceSettings>()?.Regime);
        set
        {
            if (value != null && Draft<PeruEInvoiceSettings>() is { } peru)
                Edit(peru.Regime, value.Value, v => peru.Regime = v);
        }
    }

    public string? PeruLegalName
    {
        get => Draft<PeruEInvoiceSettings>()?.LegalName;
        set
        {
            if (Draft<PeruEInvoiceSettings>() is { } peru)
                Edit(peru.LegalName, N(value), v => peru.LegalName = v);
        }
    }

    public bool PeruHospitalityRate
    {
        get => Draft<PeruEInvoiceSettings>()?.HospitalityRate == true;
        set
        {
            if (Draft<PeruEInvoiceSettings>() is { } peru)
                Edit(peru.HospitalityRate, value, v => peru.HospitalityRate = v);
        }
    }

    public string? NubefactRuta
    {
        get => Draft<PeruEInvoiceSettings>()?.Ruta;
        set
        {
            if (Draft<PeruEInvoiceSettings>() is { } peru)
                Edit(peru.Ruta, N(value?.Trim()), v => peru.Ruta = v);
        }
    }

    public string? NubefactToken
    {
        get => _credentials.NubefactToken;
        set => Edit(_credentials.NubefactToken, N(value?.Trim()), v => _credentials.NubefactToken = v);
    }

    public string? PeruLocalName
    {
        get => Draft<PeruEInvoiceSettings>()?.LocalName;
        set
        {
            if (Draft<PeruEInvoiceSettings>() is { } peru)
                Edit(peru.LocalName, N(value), v => peru.LocalName = v);
        }
    }

    public bool PeruEmailCustomer
    {
        get => Draft<PeruEInvoiceSettings>()?.EmailCustomer == true;
        set
        {
            if (Draft<PeruEInvoiceSettings>() is { } peru)
                Edit(peru.EmailCustomer, value, v => peru.EmailCustomer = v);
        }
    }

    public bool PeruBoletaTicket
    {
        get => Draft<PeruEInvoiceSettings>()?.BoletaTicket == true;
        set
        {
            if (Draft<PeruEInvoiceSettings>() is { } peru)
                Edit(peru.BoletaTicket, value, v => peru.BoletaTicket = v);
        }
    }

    public bool PeruOseRegistered
    {
        get => Draft<PeruEInvoiceSettings>()?.OseRegistered == true;
        set
        {
            if (Draft<PeruEInvoiceSettings>() is { } peru)
                Edit(peru.OseRegistered, value, v => peru.OseRegistered = v);
        }
    }

    #endregion

    #region Chile

    public string? ChileLegalName
    {
        get => Draft<ChileEInvoiceSettings>()?.LegalName;
        set
        {
            if (Draft<ChileEInvoiceSettings>() is { } chile)
                Edit(chile.LegalName, N(value), v => chile.LegalName = v);
        }
    }

    public string? ChileGiro
    {
        get => Draft<ChileEInvoiceSettings>()?.Giro;
        set
        {
            if (Draft<ChileEInvoiceSettings>() is { } chile)
                Edit(chile.Giro, N(value), v => chile.Giro = v);
        }
    }

    /// <summary>The activity codes as one line, such as "620200, 620100".</summary>
    public string? ChileActecos
    {
        get => Draft<ChileEInvoiceSettings>() is { } chile ? string.Join(", ", chile.Actecos) : null;
        set
        {
            if (Draft<ChileEInvoiceSettings>() is not { } chile)
                return;
            var codes = (value ?? string.Empty).Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries).Take(4).ToList();
            if (codes.SequenceEqual(chile.Actecos))
                return;
            chile.Actecos = codes;
            Refresh();
        }
    }

    public string? ChileComuna
    {
        get => Draft<ChileEInvoiceSettings>()?.Comuna;
        set
        {
            if (Draft<ChileEInvoiceSettings>() is { } chile)
                Edit(chile.Comuna, N(value), v => chile.Comuna = v);
        }
    }

    public string? ChileSiiUnit
    {
        get => Draft<ChileEInvoiceSettings>()?.SiiUnit;
        set
        {
            if (Draft<ChileEInvoiceSettings>() is { } chile)
                Edit(chile.SiiUnit, N(value?.Trim().ToUpperInvariant()), v => chile.SiiUnit = v);
        }
    }

    public string? ChileResolutionNumber
    {
        get => Draft<ChileEInvoiceSettings>()?.ResolutionNumber.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (Draft<ChileEInvoiceSettings>() is { } chile && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                Edit(chile.ResolutionNumber, number, v => chile.ResolutionNumber = v);
        }
    }

    public DateTimeOffset? ChileResolutionDate
    {
        get => Draft<ChileEInvoiceSettings>()?.ResolutionDate is { } date ? new DateTimeOffset(date.Date) : null;
        set
        {
            if (Draft<ChileEInvoiceSettings>() is { } chile)
                Edit(chile.ResolutionDate, value?.Date, v => chile.ResolutionDate = v);
        }
    }

    /// <summary>How the timbre's caption prints the resolution, such as "Res. 80 de 2014".</summary>
    public string ChileResolutionPreview => Draft<ChileEInvoiceSettings>() is { } chile
        ? "Printed under the timbre as Res. {0} de {1}.".TranslateFormat(chile.ResolutionNumber, chile.ResolutionDate?.Year ?? 0)
        : string.Empty;

    public string? SimpleApiKey
    {
        get => _credentials.SimpleApiKey;
        set => Edit(_credentials.SimpleApiKey, N(value?.Trim()), v => _credentials.SimpleApiKey = v);
    }

    public string? ChileSignerRut
    {
        get => Draft<ChileEInvoiceSettings>()?.SignerRut;
        set
        {
            if (Draft<ChileEInvoiceSettings>() is { } chile)
                Edit(chile.SignerRut, N(value), v => chile.SignerRut = v);
        }
    }

    public string? ChileSignerRutError => ChileSignerRut is { Length: > 0 } rut && !ChileRut.IsValid(rut)
        ? "This RUT's check digit doesn't match.".Translate()
        : null;

    public EInvoicingCertificateSlot? ChileCertificate { get; private set; }

    #endregion
}
