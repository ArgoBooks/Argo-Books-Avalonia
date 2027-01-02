using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Moves money from one fund to another on the books, such as a restriction that has ended or a board decision, and lists the year's transfers.</summary>
public partial class FundTransferModalViewModel(NonprofitChanges changes) : ViewModelBase
{
    private int _year;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private List<NamedOption> _funds = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HoldsText))]
    private NamedOption? _fromFund;

    [ObservableProperty]
    private NamedOption? _toFund;

    [ObservableProperty]
    private string _amountText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HoldsText))]
    private DateTimeOffset? _date;

    [ObservableProperty]
    private string _reason = string.Empty;

    [ObservableProperty]
    private string _fundsError = string.Empty;

    [ObservableProperty]
    private string _amountError = string.Empty;

    [ObservableProperty]
    private string _transfersTitle = string.Empty;

    public ObservableCollection<FundTransferRow> Transfers { get; } = [];

    [ObservableProperty]
    private bool _hasTransfers;

    /// <summary>What the fund the money leaves holds on the day, so a transfer doesn't take out more than is there.</summary>
    public string HoldsText
    {
        get
        {
            if (Data is not { } data || FromFund == null || Date == null || new NonprofitLedger(data).Fund(FromFund.Id) is not { } fund)
                return string.Empty;
            return "{0} holds {1} on that day".TranslateFormat(fund.Name, CurrencyService.Format(new NonprofitLedger(data).BalanceOn(fund, Date.Value.Date)));
        }
    }

    /// <summary>Opens the window with a transfer out of a fund, such as a restricted fund whose purpose has been met, to the general fund.</summary>
    public void Open(int year, string? fromFundId = null)
    {
        if (Data is not { } data)
            return;
        _year = year;
        var ledger = new NonprofitLedger(data);
        Funds = ledger.Books.Funds.Where(f => !f.IsClosed).Select(f => new NamedOption { Id = f.Id, Name = f.Name }).ToList();
        FromFund = Funds.FirstOrDefault(f => f.Id == fromFundId)
                   ?? Funds.FirstOrDefault(f => ledger.Fund(f.Id)?.Kind == FundKind.Restricted)
                   ?? Funds.FirstOrDefault();
        ToFund = Funds.FirstOrDefault(f => f.Id == ledger.GeneralFund?.Id && f.Id != FromFund?.Id) ?? Funds.FirstOrDefault(f => f.Id != FromFund?.Id);
        var today = NonprofitPack.Today;
        Date = new DateTimeOffset(today.Year == year ? today : new DateTime(year, 12, 31));
        AmountText = string.Empty;
        Reason = string.Empty;
        FundsError = string.Empty;
        AmountError = string.Empty;
        LoadTransfers();
        IsOpen = true;
    }

    private void LoadTransfers()
    {
        Transfers.Clear();
        if (Data is not { } data)
            return;
        var ledger = new NonprofitLedger(data);
        foreach (var transfer in ledger.Books.Transfers.Where(t => t.Date.Year == _year).OrderByDescending(t => t.Date))
            Transfers.Add(new FundTransferRow(transfer, DateFormatService.Format(transfer.Date),
                "{0} to {1}".TranslateFormat(ledger.Fund(transfer.FromFundId)?.Name ?? "-", ledger.Fund(transfer.ToFundId)?.Name ?? "-"),
                CurrencyService.Format(transfer.Amount), transfer.Reason ?? string.Empty));
        HasTransfers = Transfers.Count > 0;
        TransfersTitle = "Transfers in {0}".TranslateFormat(_year);
    }

    [RelayCommand]
    private async Task RequestCloseAsync()
    {
        if (AmountText.Length > 0 && !await ConfirmDiscardEditsAsync())
            return;
        IsOpen = false;
    }

    [RelayCommand]
    private void Save()
    {
        if (Data is not { } data)
            return;
        var fromId = FromFund?.Id;
        var toId = ToFund?.Id;
        FundsError = fromId == null || toId == null ? "Choose both funds.".Translate()
            : fromId == toId ? "Choose two different funds.".Translate()
            : string.Empty;
        var amount = decimal.TryParse(AmountText, NumberStyles.Number, CultureInfo.CurrentCulture, out var parsed) ? Math.Round(parsed, 2) : 0;
        AmountError = amount <= 0 ? "Enter the amount to move.".Translate() : string.Empty;
        if (FundsError.Length == 0 && AmountError.Length == 0 && new NonprofitLedger(data).Fund(fromId) is { } from
            && new NonprofitLedger(data).BalanceOn(from, Date?.Date ?? NonprofitPack.Today) < amount)
            AmountError = "{0} doesn't hold that much on that day.".TranslateFormat(from.Name);
        if (FundsError.Length > 0 || AmountError.Length > 0 || fromId == null || toId == null)
            return;

        var transfer = new FundTransfer
        {
            Date = Date?.Date ?? NonprofitPack.Today,
            FromFundId = fromId,
            ToFundId = toId,
            Amount = amount,
            Reason = string.IsNullOrWhiteSpace(Reason) ? null : Reason.Trim()
        };
        changes.Record($"Move {amount.ToString("0.00", CultureInfo.InvariantCulture)} from '{FromFund?.Name}' to '{ToFund?.Name}'", NonprofitPart.Transfers,
            () => NonprofitHubViewModel.BooksOf(data).Transfers.Add(transfer));
        AmountText = string.Empty;
        Reason = string.Empty;
        IsOpen = false;
    }

    [RelayCommand]
    private void Remove(FundTransferRow? row)
    {
        if (row == null || Data is not { } data)
            return;
        changes.Record("Remove a transfer between funds", NonprofitPart.Transfers,
            () => NonprofitHubViewModel.BooksOf(data).Transfers.Remove(row.Transfer));
        LoadTransfers();
    }
}

public record FundTransferRow(FundTransfer Transfer, string DateText, string FundsText, string AmountText, string Reason)
{
    public bool HasReason => Reason.Length > 0;
}
