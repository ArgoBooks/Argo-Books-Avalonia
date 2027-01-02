using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>One code in the supplier window's ATC list, shown as its code, rate and what it is paid for.</summary>
public sealed record BirAtcChoice(BirAtc Atc)
{
    public string Label => $"{Atc.Code} · {BirWithholdingDocuments.Rate(Atc.Rate)} · {Converters.BirAtcText.Nature(Atc)}";

    public override string ToString() => Label;
}

/// <summary>The supplier window's BIR section for a Philippine company: the supplier's TIN and the expanded withholding tax kept back from what it is paid.</summary>
public partial class PhilippineSupplierFieldsViewModel : ObservableObject
{
    public const string TinMessage = "A TIN is 9 digits and a branch code, such as 002-318-774-00000.";
    public const string MissingTinMessage = "Enter the supplier's TIN. BIR Form 2307 and the alphalist need it.";
    public const string AtcMessage = "Choose the ATC for what you pay this supplier for.";
    public const string NamesMessage = "Enter the payee's last and first name, as BIR lists a person by name.";

    private SupplierPhilippines? _original;
    private string _originalTin = string.Empty;

    public IReadOnlyList<BirAtcChoice> Atcs { get; } = [.. BirAtcs.All.Select(a => new BirAtcChoice(a))];

    [ObservableProperty]
    private string _tin = string.Empty;

    [ObservableProperty]
    private string? _tinError;

    /// <summary>Whether the supplier is in the Philippines, where its tax number is a TIN; a supplier abroad keeps its number as typed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TinLabel), nameof(TinPlaceholder))]
    private bool _isPhilippineSupplier = true;

    public string TinLabel => IsPhilippineSupplier ? "TIN".Translate() : "Tax number".Translate();

    public string TinPlaceholder => IsPhilippineSupplier ? "Such as 002-318-774-00000".Translate() : string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNames))]
    private bool _withholds;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNames), nameof(AtcCondition))]
    private BirAtcChoice? _selectedAtc;

    [ObservableProperty]
    private string? _atcError;

    [ObservableProperty]
    private string _lastName = string.Empty;

    [ObservableProperty]
    private string _firstName = string.Empty;

    [ObservableProperty]
    private string _middleName = string.Empty;

    [ObservableProperty]
    private string? _namesError;

    /// <summary>Whether the payee's own name shows, which BIR needs for a person (the WI codes).</summary>
    public bool ShowNames => Withholds && SelectedAtc?.Atc.IsIndividual == true;

    /// <summary>When this code and not its pair applies, such as the payee's gross income for the year.</summary>
    public string? AtcCondition => SelectedAtc is { Atc.Condition.Length: > 0 } choice ? "Use this code when: {0}".TranslateFormat(Converters.BirAtcText.Condition(choice.Atc)) : null;

    partial void OnTinChanged(string value)
    {
        // A part-typed TIN isn't wrong yet, so the message waits for the save.
        TinError = null;
    }

    partial void OnIsPhilippineSupplierChanged(bool value)
    {
        Tin = value ? BirBooks.FormatTin(Tin) : Tin;
        TinError = null;
    }

    partial void OnSelectedAtcChanged(BirAtcChoice? value) => AtcError = null;

    partial void OnLastNameChanged(string value) => NamesError = null;

    partial void OnFirstNameChanged(string value) => NamesError = null;

    /// <summary>Fills the section from a saved supplier, or empties it for a new one.</summary>
    public void Load(Supplier? supplier)
    {
        Clear();
        IsPhilippineSupplier = IsInPhilippines(supplier?.Address.Country);
        Tin = IsPhilippineSupplier ? BirBooks.FormatTin(supplier?.TaxNumber) : supplier?.TaxNumber ?? string.Empty;
        if (supplier?.Philippines is { } ph)
        {
            SelectedAtc = Atcs.FirstOrDefault(a => a.Atc.Code == BirAtcs.Find(ph.Atc)?.Code);
            Withholds = ph.Withholds;
            LastName = ph.LastName ?? string.Empty;
            FirstName = ph.FirstName ?? string.Empty;
            MiddleName = ph.MiddleName ?? string.Empty;
        }
        TinError = null;
        _original = ToSave();
        _originalTin = TinToSave;
    }

    public void Clear()
    {
        IsPhilippineSupplier = true;
        Tin = string.Empty;
        Withholds = false;
        SelectedAtc = null;
        LastName = string.Empty;
        FirstName = string.Empty;
        MiddleName = string.Empty;
        TinError = null;
        AtcError = null;
        NamesError = null;
        _original = null;
        _originalTin = string.Empty;
    }

    /// <summary>Whether the section differs from how it opened.</summary>
    public bool HasChanges => ToSave() != _original || TinToSave != _originalTin;

    /// <summary>The TIN as the supplier stores it: its digits, the branch code included; a supplier abroad keeps its number as typed.</summary>
    public string TinToSave => IsPhilippineSupplier ? new(Tin.Where(char.IsAsciiDigit).ToArray()) : Tin.Trim();

    /// <summary>True for an address in the Philippines, or one with no country, which is the company's own.</summary>
    public static bool IsInPhilippines(string? country) => string.IsNullOrWhiteSpace(country) || BirPack.IsPhilippines(country);

    /// <summary>Shows every problem that stops the supplier saving, and returns false when there is one.</summary>
    public bool Validate()
    {
        int digits = TinToSave.Length;
        TinError = IsPhilippineSupplier && digits > 0 && digits is not (9 or 12 or 14) ? TinMessage.Translate()
            : Withholds && digits == 0 ? MissingTinMessage.Translate()
            : null;
        AtcError = Withholds && SelectedAtc == null ? AtcMessage.Translate() : null;
        NamesError = ShowNames && (string.IsNullOrWhiteSpace(LastName) || string.IsNullOrWhiteSpace(FirstName)) ? NamesMessage.Translate() : null;
        return TinError == null && AtcError == null && NamesError == null;
    }

    /// <summary>The first problem <see cref="Validate"/> found, for the window's footer.</summary>
    public string? FirstError => TinError ?? AtcError ?? NamesError;

    /// <summary>The withholding details to store on the supplier, or null when the business keeps no tax back from it.</summary>
    public SupplierPhilippines? ToSave()
    {
        if (!Withholds && SelectedAtc == null)
            return null;
        bool person = SelectedAtc?.Atc.IsIndividual == true;
        return new SupplierPhilippines
        {
            Withholds = Withholds,
            Atc = SelectedAtc?.Atc.Code,
            LastName = person && !string.IsNullOrWhiteSpace(LastName) ? LastName.Trim() : null,
            FirstName = person && !string.IsNullOrWhiteSpace(FirstName) ? FirstName.Trim() : null,
            MiddleName = person && !string.IsNullOrWhiteSpace(MiddleName) ? MiddleName.Trim() : null,
        };
    }
}
