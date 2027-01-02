using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Records a donor's Gift Aid declaration: how it was made, when, and whether it covers every gift or one.</summary>
public partial class GiftAidDeclarationModalViewModel(NonprofitChanges changes) : ViewModelBase
{
    public const int Written = 0;
    public const int Oral = 1;

    private string _snapshot = string.Empty;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    /// <summary>Raised with the declaration once it is recorded, so an oral one can have its confirmation sent straight away.</summary>
    public event EventHandler<GiftAidDeclaration>? Recorded;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private List<NamedOption> _donors = [];

    [ObservableProperty]
    private NamedOption? _donor;

    partial void OnDonorChanged(NamedOption? value) => FillDonor();

    [ObservableProperty]
    private string _donorError = string.Empty;

    public IReadOnlyList<string> Ways { get; } =
        ["In writing, on paper or online".Translate(), "Oral, by phone or in person".Translate()];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOral))]
    private int _wayIndex;

    public bool IsOral => WayIndex == Oral;

    [ObservableProperty]
    private DateTimeOffset? _madeOn;

    public IReadOnlyList<string> CoverChoices { get; } =
        ["Every gift: the last four years and all future gifts".Translate(), "One gift".Translate()];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOneGift))]
    private int _coverIndex;

    public bool IsOneGift => CoverIndex == 1;

    [ObservableProperty]
    private List<NamedOption> _gifts = [];

    [ObservableProperty]
    private NamedOption? _gift;

    [ObservableProperty]
    private string _giftError = string.Empty;

    /// <summary>The donor's declarations so far, newest first, so a second one isn't recorded by mistake.</summary>
    [ObservableProperty]
    private List<string> _history = [];

    [ObservableProperty]
    private bool _hasHistory;

    [ObservableProperty]
    private string _addressNote = string.Empty;

    public void Open(string? donorId = null)
    {
        if (Data is not { } data)
            return;
        var books = data.Nonprofit ?? new NonprofitBooks();
        var ledger = new NonprofitLedger(data);
        var givers = data.Revenues.Where(r => GiftAid.IsQualifying(r, ledger)).Select(r => r.CustomerId).Concat(books.GiftAidDeclarations.Select(d => d.DonorId)).Append(donorId)
            .ToHashSet();
        Donors = data.Customers.Where(c => givers.Contains(c.Id) || string.IsNullOrWhiteSpace(c.CompanyName))
            .OrderBy(c => c.Name).Select(c => new NamedOption { Id = c.Id, Name = c.Name }).ToList();
        Donor = Donors.FirstOrDefault(d => d.Id == donorId);
        WayIndex = Written;
        MadeOn = new DateTimeOffset(NonprofitPack.Today);
        CoverIndex = 0;
        DonorError = GiftError = string.Empty;
        FillDonor();
        _snapshot = Snapshot();
        IsOpen = true;
    }

    private void FillDonor()
    {
        if (Data is not { } data || Donor?.Id is not { } id || data.GetCustomer(id) is not { } donor)
        {
            Gifts = [];
            Gift = null;
            History = [];
            HasHistory = false;
            AddressNote = string.Empty;
            return;
        }
        var books = data.Nonprofit ?? new NonprofitBooks();
        var ledger = new NonprofitLedger(data);
        Gifts = data.Revenues.Where(r => r.CustomerId == id && GiftAid.IsQualifying(r, ledger)).OrderByDescending(r => r.Date)
            .Select(r => new NamedOption { Id = r.Id, Name = "{0}, {1}".TranslateFormat(DateFormatService.Format(r.Date), CurrencyService.Format(ledger.GiftAmount(r))) })
            .ToList();
        Gift = Gifts.FirstOrDefault();
        History = books.GiftAidDeclarations.Where(d => d.DonorId == id).OrderByDescending(d => d.MadeOn).Select(d =>
        {
            var line = "{0}: {1}, {2}".TranslateFormat(DateFormatService.Format(d.MadeOn), d.IsOral ? "oral".Translate() : "written".Translate(),
                d.CoversAll ? "every gift".Translate() : "one gift".Translate());
            return d.CancelledOn is { } cancelled ? line + "; " + "cancelled {0}".TranslateFormat(DateFormatService.Format(cancelled)) : line;
        }).ToList();
        HasHistory = History.Count > 0;
        AddressNote = GiftAidSchedule.HasScheduleAddress(donor)
            ? string.Empty
            : "{0} has no home address with a house number and postcode. HMRC's claim needs both, so add them to the customer before claiming.".TranslateFormat(donor.Name);
    }

    private string Snapshot() => string.Join("|", Donor?.Id, WayIndex, MadeOn, CoverIndex, Gift?.Id);

    [RelayCommand]
    private async Task RequestCloseAsync()
    {
        if (Snapshot() != _snapshot && !await ConfirmDiscardEditsAsync())
            return;
        IsOpen = false;
    }

    [RelayCommand]
    private void Save()
    {
        if (Data is not { } data)
            return;
        DonorError = Donor?.Id == null ? "Choose the donor.".Translate() : string.Empty;
        GiftError = IsOneGift && Gift?.Id == null ? "Choose the gift it is for.".Translate() : string.Empty;
        if (DonorError.Length > 0 || GiftError.Length > 0 || Donor?.Id is not { } donorId)
            return;

        var declaration = new GiftAidDeclaration
        {
            DonorId = donorId,
            MadeOn = MadeOn?.Date ?? NonprofitPack.Today,
            CoversAll = !IsOneGift,
            RevenueId = IsOneGift ? Gift?.Id : null,
            IsOral = IsOral
        };
        changes.Record($"Record Gift Aid declaration for '{Donor.Name}'", NonprofitPart.Declarations,
            () => NonprofitHubViewModel.BooksOf(data).GiftAidDeclarations.Add(declaration));
        IsOpen = false;
        Recorded?.Invoke(this, declaration);
    }
}
