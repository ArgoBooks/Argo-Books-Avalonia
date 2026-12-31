using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// Create/edit form for one recurring schedule. Lives on the shell so its overlay covers the
/// window, and is shared by the Expenses and Revenue tabs rather than existing twice.
/// </summary>
public partial class RecurringScheduleEditorViewModel : ViewModelBase
{
    public RecurringScheduleEditorViewModel() : this(null)
    {
    }

    public RecurringScheduleEditorViewModel(SalesTaxRulesService? rules)
    {
        _taxRules = rules;
        TaxPicker = new TaxCodePickerViewModel(() => TaxRules, () => TaxDate);
        TaxPicker.CodeChosen += SelectTaxCode;
        TaxPicker.CodeRemoved += id =>
        {
            if (TaxCodeId != id) return;
            TaxCodeId = null;
            ChooseTaxCode();
        };
    }

    private readonly SalesTaxRulesService? _taxRules;

    private SalesTaxRulesService TaxRules => _taxRules ?? SalesTaxRulesService.Shared;

    /// <summary>The list of codes the generated sales or purchases carry, filled in from the customer or supplier and product as the transaction windows do.</summary>
    public TaxCodePickerViewModel TaxPicker { get; }

    /// <summary>The code each occurrence works its tax out with, or null for an older schedule saved without one.</summary>
    [ObservableProperty]
    private string? _taxCodeId;

    private bool _pricesIncludeTax;
    private SupplyPlace? _supplyPlace;
    private bool _loadingTax;

    private DateTime TaxDate => (StartDate ?? DateTimeOffset.Now).Date;

    partial void OnTaxCodeIdChanged(string? value) => TaxPicker.ShowCommon(value);

    partial void OnSelectedCounterpartyChanged(CounterpartyOption? value) => ChooseTaxCode();

    partial void OnSelectedProductChanged(ProductOption? value) => ChooseTaxCode();

    private TaxChoice? ChoiceForSchedule()
    {
        if (App.CompanyManager?.CompanyData is not { } data) return null;
        var product = SelectedProduct?.Id is { Length: > 0 } productId ? data.GetProduct(productId) : null;
        var counterpartyId = string.IsNullOrEmpty(SelectedCounterparty?.Id) ? null : SelectedCounterparty!.Id;
        var isService = product?.ItemType == "Service";
        var chooser = new TaxCodeChooser(data, new TaxCodeCatalog(data, TaxRules), TaxRules);
        return _side == CategoryType.Revenue
            ? chooser.ForSale(new SaleContext(TaxDate, counterpartyId, product?.Id, isService))
            : chooser.ForPurchase(new PurchaseContext(TaxDate, counterpartyId, product?.Id, product?.CategoryId, isService));
    }

    /// <summary>Chooses the code again after the customer, supplier or product changes, as the transaction windows do.</summary>
    private void ChooseTaxCode()
    {
        if (_loadingTax) return;
        // A new schedule has no box for it, so its prices follow the customer as a new invoice's do.
        if (_editingId == null)
            _pricesIncludeTax = DefaultPricesIncludeTax();
        if (ChoiceForSchedule() is not { } choice) return;
        _supplyPlace = choice.Place;
        TaxCodeId = choice.CodeId;
    }

    private void SelectTaxCode(string codeId)
    {
        var resolved = App.CompanyManager?.CompanyData is { } data ? new TaxCodeCatalog(data, TaxRules).Resolve(codeId, TaxDate) : null;
        _supplyPlace = TaxCodePickerViewModel.PlaceOfPickedCode(ChoiceForSchedule(), codeId, resolved);
        TaxCodeId = codeId;
    }

    [RelayCommand]
    private void AddTaxCode() => TaxPicker.OpenAddForm(code => SelectTaxCode(code.Id));

    private bool DefaultPricesIncludeTax()
    {
        var customerId = _side == CategoryType.Revenue && !string.IsNullOrEmpty(SelectedCounterparty?.Id) ? SelectedCounterparty.Id : null;
        return App.CompanyManager?.CompanyData is { } data
               && new TaxCodeChooser(data, new TaxCodeCatalog(data, TaxRules), TaxRules).PricesIncludeTaxByDefault(customerId);
    }

    private void StartTax(Transaction? template)
    {
        TaxPicker.ForPurchases = _side == CategoryType.Expense;
        TaxPicker.Refresh();
        if (template == null)
        {
            _pricesIncludeTax = DefaultPricesIncludeTax();
            _supplyPlace = null;
            TaxCodeId = null;
            _loadingTax = false;
            ChooseTaxCode();
            return;
        }

        _pricesIncludeTax = template.PricesIncludeTax;
        _supplyPlace = template.SupplyPlace is { } place ? new SupplyPlace { Country = place.Country, Region = place.Region } : null;
        TaxCodeId = template.TaxCodeId;
        TaxPicker.ShowCommon(TaxCodeId);
        _loadingTax = false;
    }

    /// <summary>Raised after a save so the list that opened it can reload.</summary>
    public event Action? Saved;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _amount = string.Empty;

    [ObservableProperty]
    private int _frequencyIndex = (int)Frequency.Monthly;

    [ObservableProperty]
    private DateTimeOffset? _startDate = DateTimeOffset.Now;

    [ObservableProperty]
    private DateTimeOffset? _endDate;

    /// <summary>Customers on the revenue side, suppliers on the expense side.</summary>
    public ObservableCollection<CounterpartyOption> CounterpartyOptions { get; } = [];

    [ObservableProperty]
    private CounterpartyOption? _selectedCounterparty;

    [ObservableProperty]
    private bool _hasCounterpartyError;

    [ObservableProperty]
    private string _counterpartyLabel = string.Empty;

    [ObservableProperty]
    private string _counterpartyPlaceholder = string.Empty;

    [ObservableProperty]
    private string _counterpartyAddNewText = string.Empty;

    /// <summary>Generated entries need a line item with a product, the same as one entered by hand.</summary>
    public ObservableCollection<ProductOption> ProductOptions { get; } = [];

    [ObservableProperty]
    private ProductOption? _selectedProduct;

    [ObservableProperty]
    private bool _hasProductError;

    [ObservableProperty]
    private string _productAddNewText = string.Empty;

    [ObservableProperty]
    private string? _amountError;

    [ObservableProperty]
    private string? _counterpartyError;

    [ObservableProperty]
    private string? _startDateError;

    [ObservableProperty]
    private string? _endDateError;

    partial void OnStartDateChanged(DateTimeOffset? value)
    {
        if (value != null)
            StartDateError = null;
        RefreshFiledLabel();
        if (IsOpen) TaxPicker.Refresh();
    }

    partial void OnEndDateChanged(DateTimeOffset? value) => RefreshFiledLabel();

    partial void OnFrequencyIndexChanged(int value) => RefreshFiledLabel();

    private string? _filedLabel;

    // The label that saving would give is shown as soon as the schedule's dates make it true, and cleared once they don't.
    private void RefreshFiledLabel()
    {
        if (!IsOpen) return;

        string? label = null;
        if (App.CompanyManager?.CompanyData is { } data && StartDate is { } start)
        {
            var existing = _editingId == null ? null : data.RecurringTransactions.FirstOrDefault(s => s.Id == _editingId);
            if (FirstLockedCatchUp(data, existing, start.DateTime.Date, EndDate?.DateTime.Date) is { } lockedDate)
                label = FiledPeriodText.FormError(data, new DateTimeOffset(lockedDate));
        }

        if (label != null)
            StartDateError = label;
        else if (_filedLabel != null && StartDateError == _filedLabel)
            StartDateError = null;
        _filedLabel = label;
    }

    private EventHandler? _counterpartySavedHandler;
    private EventHandler? _productSavedHandler;
    private CategoryType _side = CategoryType.Expense;
    private string? _editingId;
    private EditState? _originalSnapshot;

    public void ShowNew(CategoryType side)
    {
        _side = side;
        _editingId = null;
        _loadingTax = true;
        Title = (side == CategoryType.Revenue ? "New recurring revenue" : "New recurring expense").Translate();
        Amount = string.Empty;
        FrequencyIndex = (int)Frequency.Monthly;
        StartDate = DateTimeOffset.Now;
        EndDate = null;
        AmountError = null;
        CounterpartyError = null;
        StartDateError = null;
        EndDateError = null;
        LoadCounterparties(side);
        LoadProducts(side);
        SelectedCounterparty = null;
        SelectedProduct = null;
        HasCounterpartyError = false;
        HasProductError = false;
        StartTax(null);
        _originalSnapshot = Snapshot();
        IsOpen = true;
        _filedLabel = null;
        RefreshFiledLabel();
    }

    public void ShowEdit(RecurringTransaction schedule)
    {
        if (schedule.Template == null) return;

        _side = schedule.Type;
        _editingId = schedule.Id;
        _loadingTax = true;
        Title = "Edit recurring transaction".Translate();
        Amount = schedule.Template.Amount.ToString("0.##");
        FrequencyIndex = (int)schedule.Frequency;
        StartDate = new DateTimeOffset(schedule.StartDate);
        EndDate = schedule.EndDate == null ? null : new DateTimeOffset(schedule.EndDate.Value);
        AmountError = null;
        CounterpartyError = null;
        StartDateError = null;
        EndDateError = null;
        LoadCounterparties(schedule.Type);
        var currentId = schedule.Type == CategoryType.Revenue
            ? (schedule.RevenueTemplate?.CustomerId)
            : (schedule.ExpenseTemplate?.SupplierId);
        SelectedCounterparty = CounterpartyOptions.FirstOrDefault(o => o.Id == currentId);
        LoadProducts(schedule.Type);
        var productId = schedule.Template?.LineItems.FirstOrDefault()?.ProductId;
        SelectedProduct = ProductOptions.FirstOrDefault(o => o.Id == productId);
        HasCounterpartyError = false;
        HasProductError = false;
        StartTax(schedule.Template);
        _originalSnapshot = Snapshot();
        IsOpen = true;
        _filedLabel = null;
        RefreshFiledLabel();
    }

    private void LoadCounterparties(CategoryType side)
    {
        CounterpartyOptions.Clear();
        var data = App.CompanyManager?.CompanyData;
        if (data == null) return;

        CounterpartyLabel = (side == CategoryType.Revenue ? "Customer" : "Supplier").Translate();
        CounterpartyPlaceholder = (side == CategoryType.Revenue
            ? "Search for a customer..."
            : "Search for a supplier...").Translate();
        CounterpartyAddNewText = (side == CategoryType.Revenue
            ? "Create new customer"
            : "Create new supplier").Translate();
        ProductAddNewText = "Create new product".Translate();

        OptionLoader.Fill(CounterpartyOptions, side == CategoryType.Revenue
            ? OptionLoader.Customers(data).AsOptions<CounterpartyOption>()
            : OptionLoader.Suppliers(data).AsOptions<CounterpartyOption>());
    }

    /// <summary>
    /// Opens the create-product modal on top of this one, on the side this schedule belongs to,
    /// and selects whatever comes back.
    /// </summary>
    [RelayCommand]
    private void CreateProduct()
    {
        var products = App.ProductModalsViewModel;
        if (products == null) return;

        CreateModalSubscription.RearmOnce(ref _productSavedHandler,
            h => products.ProductSaved += h,
            h => products.ProductSaved -= h,
            () =>
            {
                LoadProducts(_side);
                SelectedProduct = ProductOptions.FirstOrDefault(o => o.Id == products.LastSavedProductId);
                HasProductError = false;
            });
        products.OpenAddModal(_side == CategoryType.Expense);
    }

    /// <summary>
    /// Opens the create-customer or create-supplier modal on top of this one and selects whatever
    /// comes back, matching how the transaction modals offer it.
    /// </summary>
    [RelayCommand]
    private void CreateCounterparty()
    {
        if (_side == CategoryType.Revenue)
        {
            var customers = App.CustomerModalsViewModel;
            if (customers == null) return;

            CreateModalSubscription.RearmOnce(ref _counterpartySavedHandler,
                h => customers.CustomerSaved += h,
                h => customers.CustomerSaved -= h,
                () =>
                {
                    LoadCounterparties(_side);
                    SelectedCounterparty = CounterpartyOptions
                        .FirstOrDefault(o => o.Id == customers.LastSavedCustomerId);
                    HasCounterpartyError = false;
                });
            customers.OpenAddModal();
        }
        else
        {
            var suppliers = App.SupplierModalsViewModel;
            if (suppliers == null) return;

            CreateModalSubscription.RearmOnce(ref _counterpartySavedHandler,
                h => suppliers.SupplierSaved += h,
                h => suppliers.SupplierSaved -= h,
                () =>
                {
                    LoadCounterparties(_side);
                    SelectedCounterparty = CounterpartyOptions
                        .FirstOrDefault(o => o.Id == suppliers.LastSavedSupplierId);
                    HasCounterpartyError = false;
                });
            suppliers.OpenAddModal();
        }
    }

    /// <summary>
    /// Mirrors how the transaction modals filter: a product whose category belongs to the other
    /// side is not offered.
    /// </summary>
    private void LoadProducts(CategoryType side)
    {
        ProductOptions.Clear();
        var data = App.CompanyManager?.CompanyData;
        if (data == null) return;

        foreach (var product in data.Products.OrderBy(p => p.Name))
        {
            var category = data.Categories.FirstOrDefault(c => c.Id == product.CategoryId);
            if (category != null && category.Type != side) continue;

            ProductOptions.Add(new ProductOption
            {
                Id = product.Id,
                Name = product.Name,
                Description = product.Description,
                UnitPrice = side == CategoryType.Expense ? product.CostPrice : product.UnitPrice,
                Unit = product.UnitOfMeasure,
                UnitCode = product.UnitCode
            });
        }
    }

    private sealed record EditState(
        string Amount, int FrequencyIndex, DateTime? StartDate, DateTime? EndDate, string? CounterpartyId, string? ProductId, string? TaxCodeId);

    private EditState Snapshot() =>
        new(Amount, FrequencyIndex, StartDate?.Date, EndDate?.Date, SelectedCounterparty?.Id, SelectedProduct?.Id, TaxCodeId);

    private bool IsDirty => Snapshot() != _originalSnapshot;

    /// <summary>Backdrop click and the X both route here, so neither loses typed data silently.</summary>
    [RelayCommand]
    private async Task RequestClose()
    {
        if (IsDirty && !await ConfirmDiscardNewAsync()) return;
        IsOpen = false;
    }

    [RelayCommand]
    private async Task Save()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null) return;

        if (_editingId != null && !IsDirty)
        {
            IsOpen = false;
            return;
        }

        AmountError = null;
        CounterpartyError = null;
        StartDateError = _filedLabel;
        EndDateError = null;

        if (!decimal.TryParse(Amount, out var amount) || amount <= 0)
        {
            AmountError = "Enter an amount greater than zero.".Translate();
            return;
        }

        if (StartDate == null)
        {
            StartDateError = "Choose a start date.".Translate();
            return;
        }

        if (SelectedCounterparty?.Id == null)
        {
            HasCounterpartyError = true;
            CounterpartyError = "Choose a {0}.".TranslateFormat(CounterpartyLabel.ToLowerInvariant());
            return;
        }

        HasCounterpartyError = false;

        var start = StartDate.Value.DateTime.Date;
        var end = EndDate?.DateTime.Date;

        if (end != null && end < start)
        {
            EndDateError = "The end date is before the start date.".Translate();
            return;
        }

        var existing = _editingId == null
            ? null
            : data.RecurringTransactions.FirstOrDefault(s => s.Id == _editingId);

        if (FirstLockedCatchUp(data, existing, start, end) is { } lockedDate)
        {
            StartDateError = FiledPeriodText.FormError(data, new DateTimeOffset(lockedDate));
            return;
        }

        if (existing == null)
        {
            var created = new RecurringTransaction
            {
                Id = new IdGenerator(data).NextRecurringTransactionId(),
                Type = _side,
                Frequency = (Frequency)FrequencyIndex,
                StartDate = start,
                NextDate = start,
                EndDate = end
            };
            await ApplyTemplateAsync(created, amount, start);
            data.RecurringTransactions.Add(created);

            var dateBefore = created.NextDate;
            var stock = new Dictionary<Transaction, List<StockChange>>();
            var generated = GenerateDueNow(data, created, stock, TaxRules);
            var dateAfter = created.NextDate;

            App.UndoRedoManager.RecordAction(new DelegateAction(
                $"Add recurring schedule {created.Id}",
                () =>
                {
                    RemoveGenerated(data, generated, stock);
                    created.NextDate = dateBefore;
                    data.RecurringTransactions.RemoveRecord(created);
                    Saved?.Invoke();
                },
                () =>
                {
                    data.RecurringTransactions.RestoreRecord(created);
                    RestoreGenerated(data, generated, stock);
                    created.NextDate = dateAfter;
                    Saved?.Invoke();
                }));

            IsOpen = false;
            App.CompanyManager?.MarkAsChanged();
            _ = App.TelemetryManager?.TrackFeatureAsync(
                FeatureName.RecurringScheduleCreated, $"{_side}:{(Frequency)FrequencyIndex}");
            Saved?.Invoke();
            return;
        }
        else
        {
            var before = Capture(existing);
            var history = HistoryFields.RecurringSchedule.Capture(existing);
            var statusBefore = existing.Status;
            var dateBefore = existing.NextDate;
            var lastGeneratedBefore = existing.LastGeneratedAt;
            var startChanged = existing.StartDate.Date != start;
            var frequencyChanged = existing.Frequency != (Frequency)FrequencyIndex;
            var oldAmount = existing.Template?.Amount ?? 0m;
            var amountChanged = existing.Template != null && oldAmount != amount;

            existing.Frequency = (Frequency)FrequencyIndex;
            existing.StartDate = start;
            existing.EndDate = end;
            await ApplyTemplateAsync(existing, amount, start);

            // The next date came from the old start and cadence. Until the schedule has run it is simply the start.
            if (startChanged || frequencyChanged)
            {
                var hasRun = existing.LastGeneratedAt != null || dateBefore.Date > before.Start.Date;
                existing.NextDate = hasRun
                    ? RecurrenceSchedule.NextAfterChange(before.Start, before.Freq, dateBefore, start, existing.Frequency)
                    : start;
            }

            // Generation only runs Active schedules, and resuming refuses a Completed one, so an end
            // date moved past the next occurrence would otherwise never produce it.
            if (existing.Status == RecurringTransactionStatus.Completed
                && (end == null || existing.NextDate.Date <= end.Value))
                existing.Status = RecurringTransactionStatus.Active;

            var after = Capture(existing);

            var stock = new Dictionary<Transaction, List<StockChange>>();
            var generated = GenerateDueNow(data, existing, stock, TaxRules);
            var dateAfter = existing.NextDate;
            var lastGeneratedAfter = existing.LastGeneratedAt;
            var statusAfter = existing.Status;

            HistoryFields.RecurringSchedule.Note(history, existing);
            App.UndoRedoManager.RecordAction(new DelegateAction(
                $"Edit recurring schedule {existing.Id}",
                () =>
                {
                    RemoveGenerated(data, generated, stock);
                    Restore(existing, before);
                    existing.NextDate = dateBefore;
                    existing.LastGeneratedAt = lastGeneratedBefore;
                    existing.Status = statusBefore;
                    Saved?.Invoke();
                },
                () =>
                {
                    Restore(existing, after);
                    RestoreGenerated(data, generated, stock);
                    existing.NextDate = dateAfter;
                    existing.LastGeneratedAt = lastGeneratedAfter;
                    existing.Status = statusAfter;
                    Saved?.Invoke();
                }));

            IsOpen = false;
            App.CompanyManager?.MarkAsChanged();
            Saved?.Invoke();

            if (amountChanged)
                await OfferRetroactiveCorrection(existing, oldAmount);
        }
    }

    private static bool AlreadyGenerated(CompanyData data, RecurringTransaction? schedule, DateTime occurrence)
    {
        if (schedule == null) return false;
        bool Matches(Transaction t) => t.RecurringScheduleId == schedule.Id && t.OccurrenceDate?.Date == occurrence;
        return schedule.Type == CategoryType.Revenue ? data.Revenues.Any(Matches) : data.Expenses.Any(Matches);
    }

    // Saving generates every occurrence up to today, so a start in a filed period would book sales or purchases there.
    private DateTime? FirstLockedCatchUp(CompanyData data, RecurringTransaction? existing, DateTime start, DateTime? end)
    {
        var frequency = (Frequency)FrequencyIndex;
        var next = start;
        if (existing != null)
        {
            // Saving reopens a completed schedule whose end date now reaches its next date, and only an active one generates.
            var reopens = existing.Status == RecurringTransactionStatus.Completed
                && (end == null || existing.NextDate.Date <= end.Value);
            if (existing.Status != RecurringTransactionStatus.Active && !reopens) return null;
            next = existing.NextDate;
            if (existing.StartDate.Date != start || existing.Frequency != frequency)
            {
                var hasRun = existing.LastGeneratedAt != null || existing.NextDate.Date > existing.StartDate.Date;
                next = hasRun
                    ? RecurrenceSchedule.NextAfterChange(existing.StartDate, existing.Frequency, existing.NextDate, start, frequency)
                    : start;
            }
        }

        for (var count = 0; count < RecurringTransactionService.MaxOccurrencesPerSchedulePerRun; count++)
        {
            if (next.Date > DateTime.Today || (end != null && next.Date > end.Value)) return null;
            var skipped = existing?.SkippedDates.Any(d => d.Date == next.Date) ?? false;
            if (!skipped && !AlreadyGenerated(data, existing, next.Date) && FiledPeriodLock.IsLocked(data, next))
                return next.Date;
            next = RecurrenceSchedule.AdvanceDate(next, frequency, start.Day);
        }

        return null;
    }

    /// <summary>
    /// Company open is the usual trigger, but a schedule starting today would otherwise show as
    /// due with nothing to show for it until the file was reopened.
    /// </summary>
    /// <returns>
    /// The entries the saved schedule produced. Generation runs every schedule that has come due,
    /// and undoing this save must not delete an entry another schedule legitimately produced.
    /// </returns>
    private static IReadOnlyList<Transaction> GenerateDueNow(
        CompanyData data, RecurringTransaction saved, Dictionary<Transaction, List<StockChange>> stock, SalesTaxRulesService rules)
    {
        // The saved schedule goes last. Undo puts stock back to what it was before these
        // entries, which is only right while nothing after them has moved the same stock.
        var others = RecurringTransactionService.GenerateDue(data, DateTime.Today, only: s => s != saved, rules: rules);
        var own = RecurringTransactionService.GenerateDue(data, DateTime.Today, stockChanges: stock, only: s => s == saved, rules: rules);

        var expenses = others.Concat(own).Count(t => t is Expense);
        var total = others.Count + own.Count;
        if (total > 0)
            RecurringTransactionService.RaiseGenerated(expenses, total - expenses);
        return own;
    }

    private static void RemoveGenerated(
        CompanyData data, IReadOnlyList<Transaction> generated,
        Dictionary<Transaction, List<StockChange>> stock)
    {
        // Newest first, so stock two entries both moved is put back in the order it was taken.
        foreach (var entry in generated.Reverse())
        {
            if (stock.TryGetValue(entry, out var moved))
                InventoryStockService.Revert(data, moved);

            if (entry is Expense expense) data.Expenses.RemoveRecord(expense);
            else if (entry is Revenue revenue) data.Revenues.RemoveRecord(revenue);
        }

        UsdConversion.Restore(data, generated.Select(UsdConversion.KeyOf), []);
    }

    /// <summary>An entry converted before the undo keeps its USD figure, so only one still waiting queues again.</summary>
    private static void RestoreGenerated(
        CompanyData data, IReadOnlyList<Transaction> generated,
        Dictionary<Transaction, List<StockChange>> stock)
    {
        foreach (var entry in generated)
        {
            if (entry is Expense expense) data.Expenses.RestoreRecord(expense);
            else if (entry is Revenue revenue) data.Revenues.RestoreRecord(revenue);
            UsdConversion.Requeue(data, entry);
            stock[entry] = InventoryStockService.Apply(data, entry.LineItems, entry, isPurchase: entry is Expense);
        }
    }

    /// <summary>
    /// The amount is entered in the schedule's own currency (the display currency for a new one),
    /// so it is converted to USD the same way a hand-entered transaction is. Without this the entry
    /// is stored as if it were already USD, which both misstates the books and leaves the Total
    /// column showing "Pending".
    /// </summary>
    private async Task ApplyTemplateAsync(RecurringTransaction schedule, decimal amount, DateTime date)
    {
        var currency = schedule.Template?.OriginalCurrency ?? CurrencyService.CurrentCurrencyCode;
        var rate = await UsdConversion.FetchRateAsync(currency, date);

        var description = SelectedProduct?.Name ?? string.Empty;
        var lineItems = new List<Core.Models.Common.LineItem>
        {
            new()
            {
                ProductId = SelectedProduct?.Id,
                Description = description,
                Quantity = 1,
                UnitPrice = amount
            }
        };

        // The template is priced on the start date, and each occurrence works its parts out again on its own date.
        var code = TaxCodeId != null && App.CompanyManager?.CompanyData is { } data
            ? new TaxCodeCatalog(data, TaxRules).Resolve(TaxCodeId, date)
            : null;
        var parts = code == null ? [] : TaxPartMath.Compute(code, TaxPartMath.Taxed(code, amount, [(1m, amount)]), _pricesIncludeTax);
        var tax = TaxPartMath.Tax(parts);
        var beforeTax = _pricesIncludeTax ? amount - tax : amount;
        var taxRate = beforeTax <= 0 ? 0m : Math.Round(tax / beforeTax * 100m, 3, MidpointRounding.AwayFromZero);
        var total = amount + (_pricesIncludeTax ? 0m : tax);

        if (schedule.Type == CategoryType.Revenue)
        {
            schedule.ExpenseTemplate = null;
            schedule.RevenueTemplate = new Revenue
            {
                Description = description,
                Amount = amount,
                Subtotal = amount,
                Total = total,
                Quantity = 1,
                UnitPrice = amount,
                CustomerId = SelectedCounterparty?.Id,
                LineItems = lineItems,
                OriginalCurrency = currency
            };
        }
        else
        {
            schedule.RevenueTemplate = null;
            schedule.ExpenseTemplate = new Expense
            {
                Description = description,
                Amount = amount,
                Total = total,
                Quantity = 1,
                UnitPrice = amount,
                SupplierId = SelectedCounterparty?.Id,
                LineItems = lineItems,
                OriginalCurrency = currency
            };
        }

        var template = schedule.Template!;
        template.TaxCodeId = code?.Id;
        template.TaxParts = parts;
        template.TaxAmount = tax;
        template.TaxRate = taxRate;
        template.PricesIncludeTax = _pricesIncludeTax;
        template.SupplyPlace = code != null && _supplyPlace is { } place ? new SupplyPlace { Country = place.Country, Region = place.Region } : null;

        UsdConversion.SetAmounts(template, rate);
    }

    private static (Frequency Freq, DateTime Start, DateTime? End, Expense? Exp, Revenue? Rev) Capture(
        RecurringTransaction s) => (s.Frequency, s.StartDate, s.EndDate, s.ExpenseTemplate, s.RevenueTemplate);

    private static void Restore(
        RecurringTransaction s, (Frequency Freq, DateTime Start, DateTime? End, Expense? Exp, Revenue? Rev) state)
    {
        s.Frequency = state.Freq;
        s.StartDate = state.Start;
        s.EndDate = state.End;
        s.ExpenseTemplate = state.Exp;
        s.RevenueTemplate = state.Rev;
    }

    /// <summary>
    /// A schedule edit changes future occurrences. Ones already generated are only touched when
    /// the user says so, and never when they have been matched against a bank line or changed by
    /// hand.
    /// </summary>
    private async Task OfferRetroactiveCorrection(RecurringTransaction schedule, decimal oldAmount)
    {
        var data = App.CompanyManager?.CompanyData;
        var dialog = App.ConfirmationDialog;
        if (data == null || dialog == null) return;

        var correctable = RecurringTransactionService.FindCorrectableOccurrences(data, schedule, oldAmount);
        if (correctable.Count == 0) return;

        var earliest = correctable.Min(t => t.Date);
        var latest = correctable.Max(t => t.Date);

        var result = await dialog.ShowAsync(new ConfirmationDialogOptions
        {
            Title = "Update past entries?".Translate(),
            Message = "{0} entries from {1} to {2} were generated at the old amount. Update them too? Entries matched to a bank line or changed by hand are left alone."
                .TranslateFormat(correctable.Count, earliest.ToString(Core.Data.DateFormats.Short), latest.ToString(Core.Data.DateFormats.Short)),
            PrimaryButtonText = "Update them".Translate(),
            CancelButtonText = "Leave them".Translate()
        });

        if (result != ConfirmationResult.Primary) return;

        var watched = correctable.Select(Watch).ToList();
        var correction = RecurringTransactionService.CorrectOccurrences(data, schedule, correctable, rules: TaxRules);

        HistoryFields.Note(HistoryFields.ForEach(correctable.Select((entry, i) => (entry.Id, watched[i]()))));
        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Update {correctable.Count} past entries for {schedule.Id}",
            () =>
            {
                correction.Revert(data);
                Saved?.Invoke();
            },
            () =>
            {
                correction.Reapply(data);
                Saved?.Invoke();
            }));

        App.CompanyManager?.MarkAsChanged();
        Saved?.Invoke();
    }

    /// <summary>Captures an expense or revenue entry, returning what reads differently on it when called later.</summary>
    private static Func<Dictionary<string, FieldChange>> Watch(Transaction entry)
    {
        switch (entry)
        {
            case Expense expense:
                var expenseBefore = HistoryFields.Expense.Capture(expense);
                return () => HistoryFields.Expense.Changes(expenseBefore, expense);
            case Revenue revenue:
                var revenueBefore = HistoryFields.Revenue.Capture(revenue);
                return () => HistoryFields.Revenue.Changes(revenueBefore, revenue);
            default:
                return () => new Dictionary<string, FieldChange>();
        }
    }
}
