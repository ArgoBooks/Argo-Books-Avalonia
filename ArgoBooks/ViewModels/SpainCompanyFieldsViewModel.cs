using System.Globalization;
using ArgoBooks.Core.Models.Spain;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>Edit Company's Spain section: how the business pays income tax, whether its customers withhold IRPF, and the facts the AEAT returns ask for.</summary>
public partial class SpainCompanyFieldsViewModel : ObservableObject
{
    private CompanySpain? _loaded;

    // Errors on a box still being typed into wait until the owner saves.
    private bool _checked;

    public bool IsAutonomo { get => !IsCompany; set { if (value) IsCompany = false; } }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAutonomo), nameof(IsSimplified), nameof(IsNormal), nameof(ShowsProfessional), nameof(ShowsNewProfessional), nameof(HasChanges))]
    private bool _isCompany;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSimplified), nameof(HasChanges))]
    private bool _isNormal;

    public bool IsSimplified { get => !IsNormal; set { if (value) IsNormal = false; } }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsProfessional), nameof(ShowsNewProfessional), nameof(NewProfessionalText), nameof(HasChanges))]
    private bool _professional;

    public bool ShowsProfessional => !IsCompany;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewProfessionalText), nameof(HasChanges))]
    private DateTimeOffset? _activityStart;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges))]
    private bool _newProfessional;

    public bool ShowsNewProfessional => !IsCompany && Professional;

    public string NewProfessionalText => ActivityStart is { } start
        ? "I asked my customers to withhold 7 % as a new professional, which they can until {0}".TranslateFormat(
            DateFormatService.Format(new DateTime(start.Year + 2, 12, 31)))
        : "I asked my customers to withhold 7 % as a new professional".Translate();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges))]
    private bool _mostlyWithheld;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LastYearNetIncomeError), nameof(HasChanges))]
    private string _lastYearNetIncomeText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges))]
    private string _iaeHeading = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DebitIbanError), nameof(HasChanges))]
    private string _debitIban = "";

    public string? LastYearNetIncomeError => _checked && !string.IsNullOrWhiteSpace(LastYearNetIncomeText) && ParseAmount(LastYearNetIncomeText) == null
        ? "Enter an amount in euros, such as 18500.".Translate()
        : null;

    public string? DebitIbanError => _checked && !string.IsNullOrWhiteSpace(DebitIban) && !IsSpanishIban(DebitIban)
        ? "A Spanish IBAN starts with ES and has 24 characters.".Translate()
        : null;

    public bool HasErrors => LastYearNetIncomeError != null || DebitIbanError != null;

    public bool HasChanges => !Equals(ToSave(), _loaded);

    public void Load(CompanySpain? spain)
    {
        _checked = false;
        var shown = spain ?? new CompanySpain();
        IsCompany = shown.IncomeTax == SpainIncomeTax.Company;
        IsNormal = shown.IncomeTax == SpainIncomeTax.DirectNormal;
        Professional = shown.Professional;
        ActivityStart = shown.ActivityStart is { } start ? new DateTimeOffset(start) : null;
        NewProfessional = shown.NewProfessional;
        MostlyWithheld = shown.MostlyWithheld;
        LastYearNetIncomeText = shown.LastYearNetIncome?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";
        IaeHeading = shown.IaeHeading ?? "";
        DebitIban = shown.DebitIban ?? "";
        _loaded = spain == null ? ToSave() : spain;
        RaiseErrors();
    }

    public bool Validate()
    {
        _checked = true;
        RaiseErrors();
        return !HasErrors;
    }

    public CompanySpain ToSave() => new()
    {
        IncomeTax = IsCompany ? SpainIncomeTax.Company : IsNormal ? SpainIncomeTax.DirectNormal : SpainIncomeTax.DirectSimplified,
        Professional = !IsCompany && Professional,
        ActivityStart = ActivityStart?.Date,
        NewProfessional = !IsCompany && Professional && NewProfessional,
        MostlyWithheld = !IsCompany && MostlyWithheld,
        LastYearNetIncome = IsCompany ? null : ParseAmount(LastYearNetIncomeText),
        ActivityKey = IsCompany || !Professional ? "A03" : "A05",
        IaeHeading = string.IsNullOrWhiteSpace(IaeHeading) ? null : IaeHeading.Trim(),
        DebitIban = string.IsNullOrWhiteSpace(DebitIban) ? null : DebitIban.Replace(" ", "").ToUpperInvariant()
    };

    private static decimal? ParseAmount(string text) =>
        decimal.TryParse(text.Replace("€", "").Replace(" ", "").Replace(",", "."), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) && amount >= 0
            ? amount
            : null;

    private static bool IsSpanishIban(string text)
    {
        var iban = text.Replace(" ", "").ToUpperInvariant();
        return iban.Length == 24 && iban.StartsWith("ES", StringComparison.Ordinal) && iban[2..].All(char.IsAsciiDigit);
    }

    private void RaiseErrors()
    {
        OnPropertyChanged(nameof(LastYearNetIncomeError));
        OnPropertyChanged(nameof(DebitIbanError));
    }
}
