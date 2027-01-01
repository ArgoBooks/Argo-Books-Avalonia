using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Services;
using ArgoBooks.Core.Services.Pakistan;
using ArgoBooks.Localization;

namespace ArgoBooks.ViewModels;

/// <summary>One sandbox scenario FBR asks the business to pass before it gets a production token.</summary>
public sealed record FbrScenarioRow(string Id, string Description, string State, bool Passed);

/// <summary>The FBR Digital Invoicing rows of the tab: the business as IRIS registers it, its PRAL connection and its sandbox scenarios.</summary>
public partial class EInvoicingSettingsViewModel
{
    public bool IsPakistan => _country == EInvoiceCountry.Pakistan;

    public string? PakistanRegisteredName
    {
        get => Draft<PakistanEInvoiceSettings>()?.RegisteredName;
        set
        {
            if (Draft<PakistanEInvoiceSettings>() is { } pakistan)
                Edit(pakistan.RegisteredName, N(value), v => pakistan.RegisteredName = v);
        }
    }

    public IReadOnlyList<EInvoicingChoice<string>> PakistanProvinceChoices { get; } =
        FbrDigitalInvoicing.Provinces.Select(p => new EInvoicingChoice<string>(p, FbrDigitalInvoicing.ProvinceName(p))).ToList();

    public EInvoicingChoice<string>? SelectedPakistanProvince
    {
        get => PakistanProvinceChoices.FirstOrDefault(c => c.Value == Draft<PakistanEInvoiceSettings>()?.Province);
        set
        {
            if (value != null && Draft<PakistanEInvoiceSettings>() is { } pakistan)
                Edit(pakistan.Province, value.Value, v => pakistan.Province = v);
        }
    }

    public IReadOnlyList<EInvoicingChoice<string>> PakistanActivityChoices { get; } =
        FbrDigitalInvoicing.Activities.Select(a => new EInvoicingChoice<string>(a, a.Translate())).ToList();

    public EInvoicingChoice<string>? SelectedPakistanActivity
    {
        get => PakistanActivityChoices.FirstOrDefault(c => c.Value == Draft<PakistanEInvoiceSettings>()?.Activity);
        set
        {
            if (value != null && Draft<PakistanEInvoiceSettings>() is { } pakistan)
                Edit(pakistan.Activity, value.Value, v => pakistan.Activity = v);
        }
    }

    public IReadOnlyList<EInvoicingChoice<string>> PakistanSectorChoices { get; } =
        FbrDigitalInvoicing.Sectors.Select(s => new EInvoicingChoice<string>(s, s.Translate())).ToList();

    public EInvoicingChoice<string>? SelectedPakistanSector
    {
        get => PakistanSectorChoices.FirstOrDefault(c => c.Value == Draft<PakistanEInvoiceSettings>()?.Sector);
        set
        {
            if (value != null && Draft<PakistanEInvoiceSettings>() is { } pakistan)
                Edit(pakistan.Sector, value.Value, v => pakistan.Sector = v);
        }
    }

    public string? PakistanWhitelistedIp
    {
        get => Draft<PakistanEInvoiceSettings>()?.WhitelistedIp;
        set
        {
            if (Draft<PakistanEInvoiceSettings>() is { } pakistan)
                Edit(pakistan.WhitelistedIp, N(value?.Trim()), v => pakistan.WhitelistedIp = v);
        }
    }

    public string? FbrSandboxToken
    {
        get => _credentials.FbrSandboxToken;
        set => Edit(_credentials.FbrSandboxToken, N(value), v => _credentials.FbrSandboxToken = v);
    }

    public string? FbrProductionToken
    {
        get => _credentials.FbrProductionToken;
        set => Edit(_credentials.FbrProductionToken, N(value), v => _credentials.FbrProductionToken = v);
    }

    public string FbrProductionTokenHint => Draft<PakistanEInvoiceSettings>()?.TokenValidTo is { } until
        ? "IRIS issues each token for five years. This one works until {0}.".TranslateFormat(DateFormatService.Format(until))
        : "IRIS shows the production token once every scenario below has passed.".Translate();

    /// <summary>The scenarios FBR set for the business's activity and sector, each with the day it passed.</summary>
    public IReadOnlyList<FbrScenarioRow> PakistanScenarios
    {
        get
        {
            if (Draft<PakistanEInvoiceSettings>() is not { } pakistan)
                return [];
            return FbrDigitalInvoicing.ScenariosFor(pakistan.Activity, pakistan.Sector).Select(s =>
                pakistan.ScenariosPassed.TryGetValue(s.Id, out var passed)
                    ? new FbrScenarioRow(s.Id, s.Description.Translate(), "Passed {0}".TranslateFormat(DateFormatService.Format(passed)), true)
                    : new FbrScenarioRow(s.Id, s.Description.Translate(), "Not posted yet".Translate(), false)).ToList();
        }
    }

    public string PakistanScenariosHint => Draft<PakistanEInvoiceSettings>() is { } pakistan
        ? "{0} and {1} decide which scenarios FBR sets. Argo posts one sandbox invoice for each when you press Test connection.".TranslateFormat(
            (pakistan.Activity ?? "Your activity").Translate(), (pakistan.Sector ?? "your sector").Translate())
        : string.Empty;
}
