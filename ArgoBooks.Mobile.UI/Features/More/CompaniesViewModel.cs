using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.More;

/// <summary>One paired company with how fresh its books are and what waits to send.</summary>
public sealed record CompanyRow(IBooks Books, string Name, string Subtitle, bool IsCurrent, string? Detail, bool NeedsALook)
{
    public bool ShowDivider { get; init; }

    public string Uid => Books.CompanyUid;
}

/// <summary>Every company paired with this phone: switch between them, add one, or remove one.</summary>
public sealed partial class CompaniesViewModel : BooksViewModel
{
    private readonly IClock _clock;

    public CompaniesViewModel(IBooksHub? hub = null, IClock? clock = null) : base(hub)
    {
        _clock = clock ?? MobileApp.Clock;
        if (Hub is { } h)
            h.Changed += OnHubChanged;
        Build();
    }

    [ObservableProperty]
    public partial IReadOnlyList<CompanyRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial bool HasCompanies { get; private set; }

    [ObservableProperty]
    public partial bool IsSwitching { get; private set; }

    public override void OnClosed()
    {
        if (Hub is { } h)
            h.Changed -= OnHubChanged;
        base.OnClosed();
    }

    protected override void OnBooksChanged() => Build();

    /// <summary>Makes the company current and opens its Home tab.</summary>
    [RelayCommand]
    private async Task SelectAsync(CompanyRow row)
    {
        if (Hub is not { } hub || IsSwitching)
            return;
        if (!row.IsCurrent)
        {
            IsSwitching = true;
            try
            {
                await hub.SwitchToAsync(row.Uid);
            }
            finally
            {
                IsSwitching = false;
            }
        }
        if (MobileApp.HasRoot)
            MobileApp.Navigator.Open(Routes.Home);
    }

    [RelayCommand]
    private async Task ShowActionsAsync(CompanyRow row)
    {
        var actions = new List<SheetAction>();
        if (!row.IsCurrent)
            actions.Add(new SheetAction("Switch to this company".Translate(), Icons.SwapVert));
        actions.Add(new SheetAction("Remove from this phone".Translate(), Icons.Logout, "Your computer keeps everything".Translate()));
        var picked = await ActionSheet.ShowAsync(row.Name, actions);
        if (picked is not { } index)
            return;
        if (!row.IsCurrent && index == 0)
            await SelectAsync(row);
        else
            await RemoveAsync(row);
    }

    [RelayCommand]
    private async Task RemoveAsync(CompanyRow row)
    {
        if (Hub is { } hub)
            await CompanyRemoval.ConfirmAndRemoveAsync(hub, row.Books);
    }

    [RelayCommand]
    private void Add() => MobileApp.Navigator.Open(MoreRoutes.Pair);

    private void OnHubChanged(object? sender, EventArgs e) => UiThread.Post(Build);

    private void Build()
    {
        Rows = BuildRows(Hub, _clock.Now);
        HasCompanies = Rows.Count > 0;
    }

    /// <summary>The paired companies in pairing order, the current one marked.</summary>
    public static IReadOnlyList<CompanyRow> BuildRows(IBooksHub? hub, DateTimeOffset now)
    {
        if (hub is null)
            return [];
        var current = hub.Current?.CompanyUid;
        return hub.Companies.Select((books, i) =>
        {
            var status = books.Status;
            var waiting = books.Pending.Count(p => p.State is PendingState.Ready or PendingState.Sending or PendingState.Sent);
            var needALook = books.Pending.Count(p => p.NeedsAttention);
            var detail = needALook > 0 ? (needALook == 1 ? "1 needs a look".Translate() : "{0} need a look".TranslateFormat(needALook))
                : waiting > 0 ? "{0} waiting to send".TranslateFormat(waiting)
                : null;
            return new CompanyRow(books, books.CompanyName, MoreViewModel.Freshness(status, now), books.CompanyUid == current, detail, needALook > 0)
            {
                ShowDivider = i > 0
            };
        }).ToList();
    }
}
