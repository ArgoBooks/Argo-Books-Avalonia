using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Brazil;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Brazil;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One month on the Simples Nacional page: its revenue, the band its twelve months fall in, and the DAS it comes to.</summary>
public sealed class SimplesMonthRowItem
{
    public SimplesMonthRowItem(SimplesMonth month, DasPayment? paid, DateTime today, string currency)
    {
        Month = month;
        Period = SimplesNacionalPageViewModel.MonthName(month.Period);
        Detail = month.Invoices == 1 ? "1 NFS-e".Translate() : "{0} NFS-e".TranslateFormat(month.Invoices);
        Revenue = SimplesNacionalPageViewModel.Money(month.Revenue, currency);
        Rbt12 = SimplesNacionalPageViewModel.Money(month.Rbt12, currency);
        Band = "Anexo {0} · faixa {1}".TranslateFormat(month.Annex, month.Band.Number);
        Rate = SimplesNacionalPageViewModel.Percent(month.EffectiveRate);
        Das = SimplesNacionalPageViewModel.Money(paid?.Amount ?? month.Total, currency);
        Due = DateFormatService.Format(month.Due);
        var ended = month.Period.AddMonths(1) <= today;
        (Status, Tone) = paid != null ? ("Paid".Translate(), IndiaTone.Good)
            : !ended ? ("Month open".Translate(), IndiaTone.Neutral)
            : today > month.Due ? ("Overdue".Translate(), IndiaTone.Danger)
            : ("To pay".Translate(), IndiaTone.Warning);
        Note = paid != null ? "Paid on {0}".TranslateFormat(DateFormatService.Format(paid.PaidOn))
            : ended ? "Estimate".Translate()
            : "So far this month".Translate();
        CanMarkPaid = paid == null && ended;
        CanUndoPaid = paid != null;
    }

    public SimplesMonth Month { get; }

    public string Period { get; }

    public string Detail { get; }

    public string Revenue { get; }

    public string Rbt12 { get; }

    public string Band { get; }

    public string Rate { get; }

    public string Das { get; }

    public string Due { get; }

    public string Status { get; }

    public IndiaTone Tone { get; }

    public string Note { get; }

    public bool CanMarkPaid { get; }

    public bool CanUndoPaid { get; }
}

/// <summary>The Simples Nacional page, in the Sales Tax page's place for a Brazilian company in the Simples: each month's DAS estimated from the books, with the twelve months behind it.</summary>
public partial class SimplesNacionalPageViewModel : SortablePageViewModelBase
{
    private readonly Func<CompanyData?> _data;
    private readonly Func<DateTime> _today;

    /// <summary>The page's name in the sidebar, which the sidebar translates when it shows it.</summary>
    public const string SidebarLabel = "Simples Nacional";

    public const string PortalUrl = "https://www8.receita.fazenda.gov.br/SimplesNacional/";

    public SimplesNacionalPageViewModel() : this(() => App.CompanyManager?.CompanyData, () => DateTime.Today)
    {
        // Months move on with the date and with invoices changed on other pages, so it reloads each time it is opened.
        EnableDeferredUndoRefresh(p => p == PageNames.SalesTax, Reload, onNavigatedHere: Reload);
        CurrencyService.CurrencyChanged += OnChanged;
        DateFormatService.DateFormatChanged += OnChanged;
    }

    public SimplesNacionalPageViewModel(Func<CompanyData?> data, Func<DateTime> today)
    {
        _data = data;
        _today = today;
        PaymentsChanged += OnChanged;
        Reload();
    }

    /// <summary>Raised when a DAS is marked paid or the figures before Argo change, so the page reads its months again.</summary>
    public static event EventHandler? PaymentsChanged;

    public static void RaisePaymentsChanged() => PaymentsChanged?.Invoke(null, EventArgs.Empty);

    /// <summary>Records a month's DAS as paid, or takes the payment back, as one step the user can undo.</summary>
    public static void ChangePayment(CompanyData data, DasPayment payment, bool add)
    {
        var payments = (data.Settings.Company.Brazil ??= new CompanyBrazil()).DasPayments;
        void Add()
        {
            payments.Add(payment);
            App.CompanyManager?.MarkAsChanged();
            RaisePaymentsChanged();
        }
        void Remove()
        {
            payments.Remove(payment);
            App.CompanyManager?.MarkAsChanged();
            RaisePaymentsChanged();
        }
        if (add)
            Add();
        else
            Remove();
        App.UndoRedoManager.RecordAction(new DelegateAction(add ? "Mark DAS as paid".Translate() : "Undo DAS payment".Translate(),
            add ? Remove : Add, add ? Add : Remove));
    }

    public override void Cleanup()
    {
        base.Cleanup();
        PaymentsChanged -= OnChanged;
        CurrencyService.CurrencyChanged -= OnChanged;
        DateFormatService.DateFormatChanged -= OnChanged;
    }

    private void OnChanged(object? sender, EventArgs e) => Reload();

    protected override void OnSortOrPageChanged() => Reload();

    /// <summary>True for a company whose Sales Tax page is the Simples Nacional page: a Brazilian one in the Simples, as ME or EPP.</summary>
    public static bool AppliesTo(CompanyData? data) =>
        Core.EInvoicing.EInvoicingRelease.Brazil && BrazilCompany.Is(data)
        && data!.Settings.EInvoicing?.Brazil?.Simples == Core.EInvoicing.Settings.BrazilSimplesOption.MeEpp;

    public ObservableCollection<SimplesMonthRowItem> Rows { get; } = [];

    [ObservableProperty]
    private string _dasCardLabel = "";

    [ObservableProperty]
    private string _dasCardValue = "";

    [ObservableProperty]
    private string _dasCardDetail = "";

    [ObservableProperty]
    private string _rbt12CardValue = "";

    [ObservableProperty]
    private string _rbt12CardDetail = "";

    [ObservableProperty]
    private string _fatorRCardValue = "";

    [ObservableProperty]
    private string _fatorRCardDetail = "";

    [ObservableProperty]
    private string _issCardValue = "";

    [ObservableProperty]
    private string _issCardDetail = "";

    [ObservableProperty]
    private string _reformNote = "";

    /// <summary>True while the twelve months behind this month's DAS reach before the books in Argo start.</summary>
    [ObservableProperty]
    private bool _showBeforeArgo;

    [ObservableProperty]
    private bool _missingBeforeArgo;

    [ObservableProperty]
    private string _beforeArgoText = "";

    [ObservableProperty]
    private string _revenueBeforeArgo = "";

    [ObservableProperty]
    private string _payrollBeforeArgo = "";

    [ObservableProperty]
    private string _beforeArgoRevenueLabel = "";

    [ObservableProperty]
    private string? _beforeArgoError;

    /// <summary>Reads the months again, newest first, from the first whose twelve months the books cover.</summary>
    public void Reload()
    {
        Rows.Clear();
        var data = _data();
        var today = _today().Date;
        if (data == null)
            return;

        var currency = data.Settings.Localization.Currency;
        var first = SimplesNacional.FirstEstimable(data);
        var current = new DateTime(today.Year, today.Month, 1);
        var months = new List<SimplesMonth>();
        for (var month = current; month >= first; month = month.AddMonths(-1))
            months.Add(SimplesNacional.For(data, month.Year, month.Month));
        foreach (var month in months)
            Rows.Add(new SimplesMonthRowItem(month, SimplesNacional.Paid(data, month.Year, month.Month), today, currency));

        FillCards(data, months, today, currency);
        FillBeforeArgo(data, current);
    }

    private void FillBeforeArgo(CompanyData data, DateTime current)
    {
        var start = MonthName(SimplesNacional.BooksStart(data));
        var company = data.Settings.Company.Brazil;
        ShowBeforeArgo = SimplesNacional.MonthsBeforeBooks(data, current.Year, current.Month) > 0;
        MissingBeforeArgo = SimplesNacional.MissesFiguresBeforeArgo(data, current.Year, current.Month);
        BeforeArgoText = MissingBeforeArgo
            ? "Your books in Argo start in {0}, so the twelve months behind each DAS reach before them. Enter your revenue and payroll of the twelve months before {0}, or the band, the Fator R and the ISS rate customers withhold at leave those months out.".TranslateFormat(start)
            : "Your revenue and payroll of the twelve months before {0} fill in the months your books don't cover yet.".TranslateFormat(start);
        BeforeArgoRevenueLabel = "Revenue of the twelve months before {0}".TranslateFormat(start);
        RevenueBeforeArgo = company?.RevenueBeforeArgo is { } revenue ? AmountText(revenue) : string.Empty;
        PayrollBeforeArgo = company?.PayrollBeforeArgo is { } payroll ? AmountText(payroll) : string.Empty;
        BeforeArgoError = null;
    }

    private static string AmountText(decimal amount) => amount.ToString("N2", CultureInfo.CurrentCulture);

    private static bool TryAmount(string text, out decimal? amount)
    {
        amount = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        if (!decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out var value) || value < 0)
            return false;
        amount = value;
        return true;
    }

    /// <summary>Keeps the revenue and payroll before Argo as one step the user can undo.</summary>
    [RelayCommand]
    private void SaveBeforeArgo()
    {
        if (_data() is not { } data)
            return;
        if (!TryAmount(RevenueBeforeArgo, out var revenue) || !TryAmount(PayrollBeforeArgo, out var payroll))
        {
            BeforeArgoError = "Enter each amount as a number.".Translate();
            return;
        }
        var company = data.Settings.Company.Brazil ??= new CompanyBrazil();
        var (oldRevenue, oldPayroll) = (company.RevenueBeforeArgo, company.PayrollBeforeArgo);
        if (oldRevenue == revenue && oldPayroll == payroll)
            return;
        void Set(decimal? r, decimal? p)
        {
            company.RevenueBeforeArgo = r;
            company.PayrollBeforeArgo = p;
            App.CompanyManager?.MarkAsChanged();
            RaisePaymentsChanged();
        }
        Set(revenue, payroll);
        App.UndoRedoManager.RecordAction(new DelegateAction("Change revenue before Argo".Translate(),
            () => Set(oldRevenue, oldPayroll), () => Set(revenue, payroll)));
    }

    private void FillCards(CompanyData data, List<SimplesMonth> months, DateTime today, string currency)
    {
        var toPay = months.Where(m => m.Period.AddMonths(1) <= today && SimplesNacional.Paid(data, m.Year, m.Month) == null)
            .OrderBy(m => m.Period).FirstOrDefault();
        var shown = toPay ?? months.FirstOrDefault();
        if (shown == null)
        {
            DasCardLabel = "DAS".Translate();
            DasCardValue = "—";
            DasCardDetail = "Needs twelve months of books, or your revenue before Argo".Translate();
            return;
        }

        DasCardLabel = "DAS for {0}".TranslateFormat(MonthName(shown.Period));
        DasCardValue = Money(shown.Total, currency);
        var days = (shown.Due - today).Days;
        DasCardDetail = toPay == null
            ? "So far, due {0}".TranslateFormat(DateFormatService.Format(shown.Due))
            : days switch
            {
                < 0 => "Overdue since {0}".TranslateFormat(DateFormatService.Format(shown.Due)),
                0 => "Due today".Translate(),
                _ => "Due {0}, in {1} days".TranslateFormat(DateFormatService.Format(shown.Due), days)
            };

        // The month now open takes its band from the same twelve months the card's figures use.
        var open = months[0];
        Rbt12CardValue = Money(open.Rbt12, currency);
        Rbt12CardDetail = "{0} to {1} · Anexo {2}, faixa {3}".TranslateFormat(
            MonthName(open.WindowFrom, abbreviated: true), MonthName(open.WindowTo, abbreviated: true), open.Annex, open.Band.Number);
        FatorRCardValue = Percent(open.FatorR);
        FatorRCardDetail = open.FatorR >= SimplesNacional.FatorRThreshold
            ? "28% or more, so Anexo III".Translate()
            : "Below 28%, so Anexo V".Translate();
        IssCardValue = Percent(open.IssRate);
        IssCardDetail = "Your rate when a customer withholds ISS in {0}".TranslateFormat(MonthName(open.Period.AddMonths(1)));
        ReformNote = open.ReformShares
            ? "From March 2027 CBS and IBS take the place of PIS and Cofins in the DAS, and the twelve months end a month earlier.".Translate()
            : string.Empty;
    }

    public static string MonthName(DateTime month, bool abbreviated = false) =>
        month.ToString(abbreviated ? "MMM yyyy" : "MMMM yyyy", CultureInfo.CurrentCulture);

    public static string Money(decimal amount, string currency) =>
        MoneyFormat.Format(amount, currency, CurrencyInfo.GetByCode(currency).Symbol, 2);

    public static string Percent(decimal rate) => (rate * 100m).ToString("0.00", CultureInfo.CurrentCulture) + "%";

    [RelayCommand]
    private void SeeDas(SimplesMonthRowItem? row)
    {
        if (row != null)
            App.SimplesDasModalViewModel?.Open(row.Month.Year, row.Month.Month);
    }

    [RelayCommand]
    private void MarkPaid(SimplesMonthRowItem? row)
    {
        if (row == null || _data() is not { } data)
            return;
        ChangePayment(data, new DasPayment { Year = row.Month.Year, Month = row.Month.Month, PaidOn = _today().Date, Amount = row.Month.Total }, add: true);
    }

    [RelayCommand]
    private void UndoPaid(SimplesMonthRowItem? row)
    {
        if (row == null || _data() is not { } data || SimplesNacional.Paid(data, row.Month.Year, row.Month.Month) is not { } paid)
            return;
        ChangePayment(data, paid, add: false);
    }

    [RelayCommand]
    private static void OpenPortal() => UrlHelper.SafeOpenUrl(PortalUrl);
}
