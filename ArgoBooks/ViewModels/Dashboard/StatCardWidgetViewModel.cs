using ArgoBooks.Controls;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Dashboard;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Core.Services.TaxSetAside;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels.Dashboard;

public enum StatCardKind
{
    Revenue,
    Expenses,
    OutstandingInvoices,
    ActiveRentals,
    NetProfit,
    TotalCustomers,
    InventoryValue,
    OverdueInvoices,
    PayrollRemittance,
    SetAsideForTaxes
}

public partial class StatCardWidgetViewModel : WidgetViewModelBase
{
    public StatCardKind Kind { get; }

    /// <summary>The US rates the payroll card reads; tests pass their own.</summary>
    internal UsPayrollRateService UsRates { get; init; } = UsPayrollRateService.Shared;

    /// <summary>The wait for the first read of the US rates, which ends once the payroll card is filled in.</summary>
    internal Task UsRatesLoaded { get; private set; } = Task.CompletedTask;

    /// <summary>The CRA editions the set-aside card reads; tests pass their own.</summary>
    internal PayrollRateService CanadaRates { get; init; } = SharedCanadaRates.Value;

    private static readonly Lazy<PayrollRateService> SharedCanadaRates = new(() => new PayrollRateService());

    public override WidgetType WidgetType => Kind switch
    {
        StatCardKind.Revenue => WidgetType.StatCardRevenue,
        StatCardKind.Expenses => WidgetType.StatCardExpenses,
        StatCardKind.OutstandingInvoices => WidgetType.StatCardOutstandingInvoices,
        StatCardKind.ActiveRentals => WidgetType.StatCardActiveRentals,
        StatCardKind.NetProfit => WidgetType.StatCardNetProfit,
        StatCardKind.TotalCustomers => WidgetType.StatCardTotalCustomers,
        StatCardKind.InventoryValue => WidgetType.StatCardInventoryValue,
        StatCardKind.OverdueInvoices => WidgetType.StatCardOverdueInvoices,
        StatCardKind.PayrollRemittance => WidgetType.StatCardPayrollRemittance,
        StatCardKind.SetAsideForTaxes => WidgetType.StatCardSetAsideForTaxes,
        _ => WidgetType.StatCardRevenue
    };

    [ObservableProperty]
    private string _label = "";

    [ObservableProperty]
    private string _value = "$0.00";

    [ObservableProperty]
    private Geometry? _iconGeometry;

    [ObservableProperty]
    private StatCardColor _iconColor = StatCardColor.Primary;

    [ObservableProperty]
    private double? _changeValue;

    [ObservableProperty]
    private string? _changeText;

    [ObservableProperty]
    private string _changeLabel = "";

    [ObservableProperty]
    private string? _secondaryText;

    [ObservableProperty]
    private string? _infoText;

    public StatCardWidgetViewModel(StatCardKind kind)
    {
        Kind = kind;
        SetStaticProperties();
    }

    private void SetStaticProperties()
    {
        switch (Kind)
        {
            case StatCardKind.Expenses:
                Label = "Total Expenses";
                IconGeometry = Geometry.Parse(Icons.Cash);
                IconColor = StatCardColor.Danger;
                break;
            case StatCardKind.Revenue:
                Label = "Total Revenue";
                IconGeometry = Geometry.Parse(Icons.DollarCircle);
                IconColor = StatCardColor.Success;
                break;
            case StatCardKind.OutstandingInvoices:
                Label = "Outstanding Invoices";
                IconGeometry = Geometry.Parse(Icons.Invoices);
                IconColor = StatCardColor.Warning;
                break;
            case StatCardKind.ActiveRentals:
                Label = "Active Rentals";
                IconGeometry = Geometry.Parse(Icons.Key);
                IconColor = StatCardColor.Info;
                break;
            case StatCardKind.NetProfit:
                Label = "Net Profit";
                IconGeometry = Geometry.Parse(Icons.TrendUp);
                IconColor = StatCardColor.Success;
                break;
            case StatCardKind.TotalCustomers:
                Label = "Total Customers";
                IconGeometry = Geometry.Parse(Icons.Customers);
                IconColor = StatCardColor.Info;
                break;
            case StatCardKind.InventoryValue:
                Label = "Inventory Value";
                IconGeometry = Geometry.Parse(Icons.Warehouse);
                IconColor = StatCardColor.Warning;
                break;
            case StatCardKind.OverdueInvoices:
                Label = "Overdue Invoices";
                IconGeometry = Geometry.Parse(Icons.WarningCircle);
                IconColor = StatCardColor.Danger;
                break;
            case StatCardKind.PayrollRemittance:
                Label = "Next Remittance Due";
                IconGeometry = Geometry.Parse(Icons.Bank);
                IconColor = StatCardColor.Warning;
                break;
            case StatCardKind.SetAsideForTaxes:
                Label = "Set aside for taxes".Translate();
                IconGeometry = Geometry.Parse(Icons.Percent);
                IconColor = StatCardColor.Primary;
                break;
        }
    }

    public override void LoadData()
    {
        var data = CompanyManager?.CompanyData;
        if (data == null) return;

        var chartSettings = ChartSettingsService.Instance;
        var startDate = chartSettings.StartDate;
        var endDate = chartSettings.EndDate;
        ChangeLabel = chartSettings.ComparisonPeriodLabel;

        switch (Kind)
        {
            case StatCardKind.Revenue:
                LoadRevenue(data, startDate, endDate);
                break;
            case StatCardKind.Expenses:
                LoadExpenses(data, startDate, endDate);
                break;
            case StatCardKind.OutstandingInvoices:
                LoadOutstandingInvoices(data);
                break;
            case StatCardKind.ActiveRentals:
                LoadActiveRentals(data);
                break;
            case StatCardKind.NetProfit:
                LoadNetProfit(data, startDate, endDate);
                break;
            case StatCardKind.TotalCustomers:
                LoadTotalCustomers(data);
                break;
            case StatCardKind.InventoryValue:
                LoadInventoryValue(data);
                break;
            case StatCardKind.OverdueInvoices:
                LoadOverdueInvoices(data);
                break;
            case StatCardKind.PayrollRemittance:
                LoadPayrollRemittance(data);
                break;
            case StatCardKind.SetAsideForTaxes:
                LoadSetAside(data);
                break;
        }
    }

    private void LoadRevenue(CompanyData data, DateTime startDate, DateTime endDate)
    {
        // Total Revenue display uses gross-of-tax USD per docs/Calculations.md
        // §2 Rule 1, paid-only per Rule 2, full refund subtraction per §8.
        Value = DashboardCalculations.FormatRevenue(data, startDate, endDate);

        var (prevStart, prevEnd) = DashboardCalculations.GetComparisonPeriod();
        ChangeValue = DashboardFigures.RevenueChange(data, startDate, endDate, prevStart, prevEnd);
        ChangeText = DashboardCalculations.FormatPercentageChange(ChangeValue);
    }

    private void LoadExpenses(CompanyData data, DateTime startDate, DateTime endDate)
    {
        Value = DashboardCalculations.FormatExpenses(data, startDate, endDate);

        var (prevStart, prevEnd) = DashboardCalculations.GetComparisonPeriod();
        ChangeValue = DashboardFigures.ExpensesChange(data, startDate, endDate, prevStart, prevEnd);
        ChangeText = DashboardCalculations.FormatPercentageChange(ChangeValue);
    }

    private void LoadOutstandingInvoices(CompanyData data)
    {
        var unpaid = DashboardFigures.OutstandingInvoices(data);
        // Convert each invoice balance at its OWN issue date before summing (Calculations.md Rule 4).
        Value = CurrencyService.FormatSumDisplayFromUSD(
            unpaid, i => i.Balance, i => i.OriginalCurrency, i => i.BalanceUSD, i => i.IssueDate);
        SecondaryText = $"{unpaid.Count} invoices pending";
    }

    private void LoadActiveRentals(CompanyData data)
    {
        var active = data.Rentals
            .Where(r => r.Status == RentalStatus.Active || r.Status == RentalStatus.Overdue)
            .ToList();
        Value = active.Count.ToString();
        var overdue = active.Count(r => r.Status == RentalStatus.Overdue);
        SecondaryText = overdue > 0 ? $"{overdue} overdue" : null;
    }

    private void LoadNetProfit(CompanyData data, DateTime startDate, DateTime endDate)
    {
        // ProfitCalculator owns the formula (pre-tax revenue − expenses −
        // pre-tax refunds); see docs/Calculations.md §2 and §8.
        // Convert each contributing transaction at its OWN date before summing (Calculations.md Rule 4).
        Value = CurrencyService.FormatNetProfitOrPending(data, startDate, endDate);

        var (prevStart, prevEnd) = DashboardCalculations.GetComparisonPeriod();
        ChangeValue = DashboardFigures.NetProfitChange(data, startDate, endDate, prevStart, prevEnd);
        ChangeText = DashboardCalculations.FormatPercentageChange(ChangeValue);
    }

    private void LoadTotalCustomers(CompanyData data)
    {
        Value = data.Customers.Count.ToString();
    }

    private void LoadInventoryValue(CompanyData data)
    {
        Value = CurrencyService.FormatStockValue(data.Inventory);
        var lowStock = DashboardFigures.LowStockCount(data.Inventory);
        SecondaryText = lowStock > 0 ? $"{lowStock} low stock" : $"{data.Inventory.Count} items";
    }

    private void LoadPayrollRemittance(CompanyData data)
    {
        bool waiting = PayrollCountry.IsUnitedStates(data) && !UsRates.IsLoaded;
        (Value, SecondaryText) = PayrollRemittanceCard(data, DateTime.Today, UsRates);
        if (waiting && UsRatesLoaded.IsCompleted)
        {
            UsRatesLoaded = LoadPayrollRemittanceAfterRatesAsync();
        }
    }

    /// <summary>Fills in the payroll card once the first read of the US rates finishes.</summary>
    private async Task LoadPayrollRemittanceAfterRatesAsync()
    {
        try
        {
            await UsRates.LoadAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Dashboard.LoadUsRates");
            return;
        }

        if (UsRates.IsLoaded && CompanyManager?.CompanyData is { } data)
        {
            LoadPayrollRemittance(data);
        }
    }

    /// <summary>
    /// What is owed to CRA next, and the date it is due: the Pay runs page's own figure from the
    /// same call, so the two cannot disagree. It follows the company's remitter type because an
    /// accelerated remitter's deadline comes before the 15th and a quarterly one owes three
    /// months at once. Once the deadline passes the card rolls on by itself.
    ///
    /// Quebec income tax, QPP and QPIP are a separate payment to Revenu Quebec, so they are named
    /// beside the CRA figure rather than added to it.
    /// </summary>
    internal static (string Value, string SecondaryText) PayrollRemittanceCard(CompanyData data, DateTime today, UsPayrollRateService? usRates = null)
    {
        if (PayrollCountry.IsUnitedStates(data))
        {
            // The first read checks cached rate files, which can take a second, so the card says so rather than hold up the dashboard.
            var rates = usRates ?? UsPayrollRateService.Shared;
            if (!rates.IsLoaded)
            {
                return (string.Empty, "Loading...".Translate());
            }

            var owed = UsRemittances.Owed(data, today, rates);
            return (CurrencyService.Format(UsRemittanceModalViewModel.NextDueAmount(owed)), UsRemittanceModalViewModel.NextDueText(owed));
        }

        if (PayrollCountry.For(data) == PayrollRegion.Colombia)
        {
            decimal pila = Core.Services.Payroll.Co.CoPayrollService.PilaOwed(data, today);
            return (CurrencyService.Format(pila), pila > 0 ? "PILA due".Translate() : "Nothing owing");
        }

        if (PayrollCountry.For(data) is PayrollRegion.India or PayrollRegion.SouthAfrica or PayrollRegion.Singapore or PayrollRegion.Ireland)
        {
            decimal owing = PayrollBooks.OwingAsOf(data, today).Sum(o => o.Amount);
            return (CurrencyService.Format(owing), owing > 0 ? "Owed to government".Translate() : "Nothing owing");
        }

        (decimal cra, decimal quebec, DateTime due) = PayrollService.NextRemittanceByAgency(
            data.PayRuns, today, data.Settings.Company.RemitterType, data.Expenses);

        string secondary = cra <= 0 && quebec <= 0
            ? "Nothing owing"
            : quebec <= 0
                ? $"Due {due:d MMM}"
                : $"Due {due:d MMM}, plus {CurrencyService.Format(quebec)} to Revenu Quebec";

        return (CurrencyService.Format(cra), secondary);
    }

    private void LoadSetAside(CompanyData data)
    {
        var (availability, country, _) = SetAsideForTaxes.Availability(data.Settings.Company);
        IsWidgetVisible = availability != SetAsideAvailability.NotOffered;
        bool waiting = availability == SetAsideAvailability.Offered && country == "US" && !UsRates.IsLoaded;
        (Value, SecondaryText, InfoText) = SetAsideCard(data, DateTime.Today, CanadaRates, UsRates);
        if (waiting && UsRatesLoaded.IsCompleted)
        {
            UsRatesLoaded = LoadSetAsideAfterRatesAsync();
        }
    }

    /// <summary>Fills in the set-aside card once the first read of the US rates finishes.</summary>
    private async Task LoadSetAsideAfterRatesAsync()
    {
        try
        {
            await UsRates.LoadAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Dashboard.LoadUsRates");
            return;
        }

        if (UsRates.IsLoaded && CompanyManager?.CompanyData is { } data)
        {
            LoadSetAside(data);
        }
    }

    /// <summary>The set-aside card's amount, the line under it, and the breakdown its info button shows.</summary>
    internal static (string Value, string? SecondaryText, string? InfoText) SetAsideCard(
        CompanyData data, DateTime today, PayrollRateService canadaRates, UsPayrollRateService usRates)
    {
        var (availability, country, _) = SetAsideForTaxes.Availability(data.Settings.Company);
        if (availability == SetAsideAvailability.NotOffered)
        {
            return (string.Empty, null, null);
        }

        if (availability == SetAsideAvailability.NeedsRegion)
        {
            return (string.Empty, country == "CA"
                ? "Set your province in company settings to see this.".Translate()
                : "Set your state in company settings to see this.".Translate(), null);
        }

        if (country == "US" && !usRates.IsLoaded)
        {
            return (string.Empty, "Loading...".Translate(), null);
        }

        var result = SetAsideForTaxes.For(data, today, canadaRates, usRates);
        if (result.Status != SetAsideStatus.Ready || result.Breakdown is not { } breakdown)
        {
            return (CurrencyService.PendingMarker.Translate(), "Tax on your profit so far this year".Translate(), null);
        }

        string Money(decimal amount) => Core.Models.Common.CurrencyInfo.GetByCode(breakdown.Currency)
            .Format(amount, !string.Equals(breakdown.Currency, CurrencyService.CurrentCurrencyCode, StringComparison.OrdinalIgnoreCase));

        var lines = new List<string> { $"{SetAsideLabels.ProfitSoFar.Translate()}: {Money(breakdown.Profit)}" };
        lines.AddRange(breakdown.Lines.Select(l => $"{l.Label.Translate()}: {Money(l.Amount)}"));
        lines.Add(string.Empty);
        lines.Add(country == "CA"
            ? "Other income, RRSP and credits can change your final bill.".Translate()
            : "Other income, retirement savings and credits can change your final bill.".Translate());

        return (Money(breakdown.Total), "Tax on your profit so far this year".Translate(), string.Join(Environment.NewLine, lines));
    }

    private void LoadOverdueInvoices(CompanyData data)
    {
        var overdue = DashboardFigures.OverdueInvoices(data);
        // Convert each invoice balance at its OWN issue date before summing (Calculations.md Rule 4).
        Value = CurrencyService.FormatSumDisplayFromUSD(
            overdue, i => i.Balance, i => i.OriginalCurrency, i => i.BalanceUSD, i => i.IssueDate);
        SecondaryText = $"{overdue.Count} overdue";
    }

}
