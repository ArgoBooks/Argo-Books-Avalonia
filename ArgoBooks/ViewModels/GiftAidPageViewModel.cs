using System.Globalization;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Utilities;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The UK Gift Aid page: each donor's declaration, the gifts a claim can include, and the claim to HMRC.</summary>
public partial class GiftAidPageViewModel : SortablePageViewModelBase
{
    private readonly NonprofitHubViewModel? _hub;
    private readonly List<GiftAidDisplayItem> _all = [];

    public GiftAidPageViewModel(NonprofitHubViewModel? hub = null)
    {
        _hub = hub;
        if (_hub != null)
        {
            _hub.Changed += OnChanged;
            _hub.Declaration.Recorded += OnDeclarationRecorded;
        }
    }

    public override void Cleanup()
    {
        base.Cleanup();
        Plan.Dispose();
        if (_hub != null)
        {
            _hub.Changed -= OnChanged;
            _hub.Declaration.Recorded -= OnDeclarationRecorded;
        }
    }

    private void OnChanged(object? sender, EventArgs e) => Load();

    protected override void OnLanguageChanged(object? sender, LanguageChangedEventArgs e) => Load();

    public NonprofitPlan Plan { get; } = new();

    public GiftAidTableColumnWidths ColumnWidths => App.GiftAidColumnWidths;

    public IReadOnlyList<string> StatusChoices { get; } =
        ["All donors".Translate(), "Ready to claim".Translate(), "Needs a declaration".Translate(), "Confirmation to send".Translate(), "Needs an address".Translate()];

    [ObservableProperty]
    private int _statusIndex;

    partial void OnStatusIndexChanged(int value)
    {
        CurrentPage = 1;
        Filter();
    }

    [ObservableProperty]
    private string? _searchQuery;

    partial void OnSearchQueryChanged(string? value) => DebounceSearch(() =>
    {
        CurrentPage = 1;
        Filter();
    });

    [ObservableProperty]
    private string _readyText = string.Empty;

    [ObservableProperty]
    private string _readyDetail = string.Empty;

    [ObservableProperty]
    private string _waitingText = string.Empty;

    [ObservableProperty]
    private string _waitingDetail = string.Empty;

    [ObservableProperty]
    private string _confirmText = string.Empty;

    [ObservableProperty]
    private string _confirmDetail = string.Empty;

    [ObservableProperty]
    private string _claimedText = string.Empty;

    [ObservableProperty]
    private string _claimedDetail = string.Empty;

    public BatchObservableCollection<GiftAidDisplayItem> Donors { get; } = [];

    protected override void OnSortOrPageChanged() => Filter();

    public void Load()
    {
        _all.Clear();
        if (App.CompanyManager?.CompanyData is not { } data)
        {
            Donors.Clear();
            return;
        }
        var today = NonprofitPack.Today;
        var books = data.Nonprofit ?? new NonprofitBooks();
        var rows = GiftAid.Donors(data, today);
        _all.AddRange(rows
            .OrderBy(r => r.Block switch { GiftAidBlock.AwaitingConfirmation => 0, GiftAidBlock.NeedsAddress => 1, GiftAidBlock.NoDeclaration => 2, GiftAidBlock.Cancelled => 4, _ => 3 })
            .ThenBy(r => r.Donor.Name)
            .Select(r => new GiftAidDisplayItem(r, today)));

        var ready = rows.Where(r => r.IsClaimable).ToList();
        ReadyText = CurrencyService.Format(GiftAid.TaxOn(ready.Sum(r => r.Donations)));
        ReadyDetail = "On {0} donations from {1} donors".TranslateFormat(ready.Sum(r => r.Gifts.Count).ToString("N0", CultureInfo.CurrentCulture),
            ready.Count.ToString("N0", CultureInfo.CurrentCulture));
        var waiting = rows.Where(r => r.Block == GiftAidBlock.NoDeclaration && r.Gifts.Count > 0).ToList();
        WaitingText = CurrencyService.Format(GiftAid.TaxOn(waiting.Sum(r => r.Donations)));
        WaitingDetail = "{0} donors without a declaration".TranslateFormat(waiting.Count.ToString("N0", CultureInfo.CurrentCulture));
        var confirm = rows.Count(r => r.Block == GiftAidBlock.AwaitingConfirmation);
        ConfirmText = confirm.ToString("N0", CultureInfo.CurrentCulture);
        ConfirmDetail = confirm == 0 ? "Nothing waiting".Translate() : "They count once confirmed in writing".Translate();
        var start = GiftAid.TaxYearStart(today);
        var claims = books.GiftAidClaims.Where(c => c.MadeOn.Date >= start).ToList();
        ClaimedText = CurrencyService.Format(claims.Sum(c => GiftAid.TaxOn(c.Donations)));
        ClaimedDetail = books.GiftAidClaims.OrderByDescending(c => c.MadeOn).FirstOrDefault() is { } last
            ? "Last claim {0}".TranslateFormat(DateFormatService.Format(last.MadeOn))
            : "No claims yet".Translate();
        Filter();
    }

    private void Filter()
    {
        IEnumerable<GiftAidDisplayItem> list = StatusIndex switch
        {
            1 => _all.Where(r => r.Row.IsClaimable),
            2 => _all.Where(r => r.Row.Block == GiftAidBlock.NoDeclaration),
            3 => _all.Where(r => r.Row.Block == GiftAidBlock.AwaitingConfirmation),
            4 => _all.Where(r => r.Row.Block == GiftAidBlock.NeedsAddress),
            _ => _all
        };
        var items = list.ToList();
        if (!string.IsNullOrWhiteSpace(SearchQuery))
            items = items.RankBySearch(SearchQuery, r => [r.DonorName]).ToList();
        Donors.ReplaceAll(Paginate(items, "donor", "donors"));
    }

    [RelayCommand]
    private void MakeClaim()
    {
        if (NonprofitPlan.Allows())
            _hub?.Claim.Open();
    }

    [RelayCommand]
    private void OpenSetup()
    {
        if (NonprofitPlan.Allows())
            _hub?.Setup.Open();
    }

    [RelayCommand]
    private void RecordDeclaration(GiftAidDisplayItem? item)
    {
        if (NonprofitPlan.Allows())
            _hub?.Declaration.Open(item?.Row.Donor.Id);
    }

    /// <summary>Saves HMRC's model declaration form filled in for the donor, to sign and return.</summary>
    [RelayCommand]
    private async Task PrintFormAsync(GiftAidDisplayItem? item)
    {
        if (item == null || App.CompanyManager?.CompanyData is not { } data || !NonprofitPlan.Allows())
            return;
        await SavePdfAsync("Save the declaration form".Translate(), GiftAidDeclarationPdf.FileName(item.Row.Donor.Name),
            () => GiftAidDeclarationPdf.Render(ReceiptIssuer.From(data.Settings, null), item.Row.Donor, null));
    }

    [RelayCommand]
    private async Task SendConfirmationAsync(GiftAidDisplayItem? item)
    {
        if (item?.Row.Declaration is { IsOral: true } declaration && NonprofitPlan.Allows())
            await SendConfirmationAsync(item.Row.Donor, declaration);
    }

    /// <summary>Cancels the donor's declaration from today; gifts from today on are no longer claimed.</summary>
    [RelayCommand]
    private async Task CancelDeclarationAsync(GiftAidDisplayItem? item)
    {
        if (item?.Row.Declaration is not { CancelledOn: null } declaration || _hub == null || !NonprofitPlan.Allows())
            return;
        var today = NonprofitPack.Today;
        var asIfNever = declaration is { IsOral: true, ConfirmationSentOn: { } sent } && today <= sent.Date.AddDays(GiftAid.CoolingOffDays);
        if (!await App.ConfirmDialogAsync("Cancel {0}'s declaration?".TranslateFormat(item.Row.Donor.Name),
                asIfNever
                    ? "It was confirmed less than 30 days ago, so it is treated as never made: none of the gifts it covered can be claimed.".Translate()
                    : "Gifts from today on are no longer claimed. Gifts before today stay covered.".Translate(),
                "Cancel declaration".Translate(), "Keep it".Translate()))
            return;
        var donorId = declaration.DonorId;
        var madeOn = declaration.MadeOn;
        _hub.Changes.Record($"Cancel Gift Aid declaration for '{item.Row.Donor.Name}'", NonprofitPart.Declarations, () =>
        {
            if (App.CompanyManager?.CompanyData?.Nonprofit?.GiftAidDeclarations.FirstOrDefault(d => d.DonorId == donorId && d.MadeOn == madeOn && d.CancelledOn == null)
                is { } stored)
                stored.CancelledOn = today;
        });
    }

    private async void OnDeclarationRecorded(object? sender, GiftAidDeclaration declaration)
    {
        try
        {
            if (!declaration.IsOral || App.CompanyManager?.CompanyData?.GetCustomer(declaration.DonorId) is not { } donor)
                return;
            if (await App.ConfirmDialogAsync("Send the written confirmation now?".Translate(),
                    "An oral declaration counts once its confirmation is sent. The donor can cancel within 30 days of it.".Translate(),
                    "Send it now".Translate(), "Later".Translate()))
                await SendConfirmationAsync(donor, declaration);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Nonprofit.GiftAidConfirmation");
        }
    }

    /// <summary>Emails the written confirmation of an oral declaration, or saves it to post when the donor has no email, and records the day it went.</summary>
    private async Task SendConfirmationAsync(Customer donor, GiftAidDeclaration declaration)
    {
        if (App.CompanyManager?.CompanyData is not { } data || _hub == null)
            return;
        var today = NonprofitPack.Today;
        var sentOn = declaration.ConfirmationSentOn ?? today;
        (DateTime, decimal)? gift = declaration.RevenueId != null && data.Revenues.FirstOrDefault(r => r.Id == declaration.RevenueId) is { } one
            ? (one.Date, new NonprofitLedger(data).GiftAmount(one))
            : null;
        var issuer = ReceiptIssuer.From(data.Settings, NonprofitSignature.Load(data));
        var fileName = GiftAidConfirmationPdf.FileName(donor.Name);
        bool sent;
        if (!string.IsNullOrWhiteSpace(donor.Email))
        {
            try
            {
                var pdf = await Task.Run(() => GiftAidConfirmationPdf.Render(issuer, donor, declaration, gift, sentOn));
                using var client = NonprofitReceiptFiles.NewClient();
                var request = NonprofitEmail.Request(data, donor, "gift-aid-" + donor.Id, GiftAidConfirmationPdf.Title,
                    "Thank you for your Gift Aid declaration. Our written record of it is attached: please check the details and let us know if anything is wrong.\n\n{0}"
                        .TranslateFormat(issuer.Name), pdf, fileName);
                var response = await NonprofitEmail.SendAsync(client, request);
                if (!response.Success)
                {
                    await App.ShowErrorDialogAsync("Not sent".Translate(), "The confirmation was not emailed: {0}".TranslateFormat(response.Message.Translate()));
                    return;
                }
                sent = true;
            }
            catch (Exception ex)
            {
                App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Nonprofit.GiftAidConfirmation");
                await App.ShowErrorDialogAsync("Error".Translate(), "Could not send the confirmation: {0}".TranslateFormat(ErrorText.For(ex)));
                return;
            }
        }
        else
            sent = await SavePdfAsync("Save the confirmation to post".Translate(), fileName,
                () => GiftAidConfirmationPdf.Render(issuer, donor, declaration, gift, sentOn));
        if (!sent || declaration.ConfirmationSentOn != null)
            return;

        // A letter that has gone out can't be taken back, so the day it went is kept outside undo.
        if (data.Nonprofit?.GiftAidDeclarations.FirstOrDefault(d => d.DonorId == declaration.DonorId && d.MadeOn == declaration.MadeOn && d.ConfirmationSentOn == null)
            is { } stored)
        {
            stored.ConfirmationSentOn = sentOn;
            _hub.Changes.KeepConfirmation(stored);
            App.CompanyManager?.MarkChangedWithoutUndo();
            _hub.RaiseChanged();
        }
        App.AddNotification("Success".Translate(), "The confirmation went to {0}.".TranslateFormat(donor.Name), NotificationType.Success);
    }

    private static async Task<bool> SavePdfAsync(string title, string fileName, Func<byte[]> make)
    {
        if (App.DesktopMainWindow?.StorageProvider is not { } storage)
            return false;
        try
        {
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = fileName,
                DefaultExtension = "pdf",
                FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }],
            });
            if (file == null)
                return false;
            var bytes = await Task.Run(make);
            await File.WriteAllBytesAsync(file.Path.LocalPath, bytes);
            App.AddNotification("Success".Translate(), "Saved {0}.".TranslateFormat(file.Name), NotificationType.Success);
            return true;
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Nonprofit.GiftAidPdf");
            await App.ShowErrorDialogAsync("Error".Translate(), "Could not save the PDF: {0}".TranslateFormat(ErrorText.For(ex)));
            return false;
        }
    }
}

/// <summary>One donor in the Gift Aid table.</summary>
public class GiftAidDisplayItem(GiftAidDonorRow row, DateTime today)
{
    public GiftAidDonorRow Row => row;

    public string DonorName => row.Donor.Name;

    public string DonorDetail => GiftAidSchedule.HasScheduleAddress(row.Donor)
        ? string.Join(", ", new[] { row.Donor.Address.Street, row.Donor.Address.ZipCode }.Where(s => !string.IsNullOrWhiteSpace(s)))
        : "No home address".Translate();

    public string DeclarationText => row.Declaration switch
    {
        null => "None".Translate(),
        { CancelledOn: { } cancelled } when cancelled.Date <= today.Date => "Cancelled {0}".TranslateFormat(DateFormatService.Format(cancelled)),
        { IsOral: true, ConfirmationSentOn: null } d => "Oral, {0}".TranslateFormat(DateFormatService.Format(d.MadeOn)),
        { IsOral: true } d => "Oral, confirmed {0}".TranslateFormat(DateFormatService.Format(d.ConfirmationSentOn!.Value)),
        var d => "Written, {0}".TranslateFormat(DateFormatService.Format(d.MadeOn))
    };

    public string CoversText => row.Declaration == null ? string.Empty : row.Declaration.CoversAll ? "All gifts".Translate() : "One gift".Translate();

    public string GiftsText => row.Gifts.Count.ToString(CultureInfo.CurrentCulture);

    public string DonationsText => row.Gifts.Count == 0 ? "-" : CurrencyService.Format(row.Donations);

    public string TaxText => row.Gifts.Count == 0 ? "-" : CurrencyService.Format(row.Tax);

    public string StatusText => row.Block switch
    {
        GiftAidBlock.NoDeclaration => "Needs a declaration".Translate(),
        GiftAidBlock.AwaitingConfirmation => "Confirmation to send".Translate(),
        GiftAidBlock.NeedsAddress => "Needs an address".Translate(),
        GiftAidBlock.Cancelled when row.Gifts.Count > 0 => "Cancelled, earlier gifts still covered".Translate(),
        GiftAidBlock.Cancelled => "Cancelled".Translate(),
        _ when row.Gifts.Count == 0 => "Nothing to claim".Translate(),
        _ => "Ready to claim".Translate()
    };

    public bool IsReady => row.IsClaimable;

    public bool IsWarning => row.Block is GiftAidBlock.AwaitingConfirmation or GiftAidBlock.NeedsAddress;

    public bool IsInfo => row.Block == GiftAidBlock.NoDeclaration || row.Block == GiftAidBlock.Cancelled && row.Gifts.Count == 0;

    public bool CanConfirm => row.Declaration is { IsOral: true, CancelledOn: null };

    public bool CanCancel => row.Declaration is { CancelledOn: null };
}
