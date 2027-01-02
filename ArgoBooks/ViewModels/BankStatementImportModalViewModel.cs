using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.AI;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the self-contained bank statement import modal.
/// Parses a bank statement file, categorizes each line (learned rules first, then a single
/// batched AI pass that matches existing products/suppliers/customers or proposes new ones),
/// lets the user review, then creates plain Expense/Revenue transactions. Each transaction is
/// attached to a product, which carries its category. A line is an expense or revenue by the
/// sign of its amount, unless it is switched to owner money. Entry point: <see cref="OpenAsync"/>.
/// </summary>
public partial class BankStatementImportModalViewModel : ViewModelBase
{
    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private int _includedCount;

    /// <summary>Name of the file being imported, shown under the modal title.</summary>
    [ObservableProperty] private string? _fileName;

    /// <summary>The bank and file format the statement was read as, when Argo knows the bank's own layout.</summary>
    [ObservableProperty] private string? _recognizedFormat;

    [ObservableProperty] private string? _recognizedDetail;

    /// <summary>True while parsing and AI categorization run, before the row table is revealed.</summary>
    [ObservableProperty] private bool _isLoading;

    /// <summary>Progress percent (0-100) for the AI categorization phase.</summary>
    [ObservableProperty] private double _categorizeProgress;

    /// <summary>Shows the determinate progress bar during the AI categorization call.</summary>
    [ObservableProperty] private bool _showCategorizeProgress;

    /// <summary>Message shown in the modal's loading state (PDF read phase vs categorize phase).</summary>
    [ObservableProperty] private string _loadingMessage = "Categorizing your statement...";

    // The bar % where the categorize phase begins. For a PDF import the read phase fills 0..this and categorize fills this..100, so the whole import is ONE continuous bar.
    private double _categorizeProgressFloor;

    // True while the review holds the sample company's own statement rather than a file.
    private bool _isSample;

    // True once a PDF import has charged its single "bank" AI import at extraction, so the follow-up categorization pass neither re-checks the limit nor charges again.
    private bool _pdfExtractionCharged;

    /// <summary>True when the AI categorization pass was skipped, so the rows were left for the user.</summary>
    [ObservableProperty] private bool _aiUnavailable;

    /// <summary>Specific reason the AI pass was skipped (limit reached, offline, etc.), shown in the footer.</summary>
    [ObservableProperty] private string? _aiUnavailableMessage;

    /// <summary>Footer summary: selected out of total, e.g. "4 of 6 lines to import".</summary>
    public string IncludedCountText => "{0} of {1} lines to import".TranslateFormat(IncludedCount, Rows.Count);

    partial void OnIncludedCountChanged(int value) => OnPropertyChanged(nameof(IncludedCountText));
    [ObservableProperty] private bool _hasValidationMessage;

    // Set to true the first time the user clicks Import, so error highlights appear.
    private bool _validationAttempted;

    public ObservableCollection<ImportLineRow> Rows { get; } = [];
    public ObservableCollection<Product> AvailableProducts { get; } = [];
    public ObservableCollection<Supplier> AvailableSuppliers { get; } = [];
    public ObservableCollection<Customer> AvailableCustomers { get; } = [];

    /// <summary>The categories a new product can go under, kept apart because a line only takes one of its own kind.</summary>
    public ObservableCollection<Category> ExpenseCategories { get; } = [];
    public ObservableCollection<Category> RevenueCategories { get; } = [];

    /// <summary>The codes a money-in line can take, and those a money-out line can take, on the statement's dates.</summary>
    public ObservableCollection<TaxCodeOption> SaleTaxCodes { get; } = [];
    public ObservableCollection<TaxCodeOption> PurchaseTaxCodes { get; } = [];

    /// <summary>True when the company is registered for sales tax, the only case where a line's tax code is shown and can be changed.</summary>
    [ObservableProperty] private bool _showTaxCodes;

    private readonly SalesTaxRulesService? _taxRules;

    // The catalog and chooser the review shares across its lines, or null when the lines carry no tax.
    private ImportTaxContext? _tax;

    public BankStatementImportModalViewModel() : this(null)
    {
    }

    public BankStatementImportModalViewModel(SalesTaxRulesService? taxRules)
    {
        _taxRules = taxRules;
    }

    // --- Entry point ---

    /// <summary>
    /// Parses <paramref name="filePath"/> and opens the modal for user review. Returns once the
    /// modal is shown; the AI categorization pass then fills in the rest in the background.
    /// </summary>
    public async Task OpenAsync(string filePath)
    {
        FileName = Path.GetFileName(filePath);
        RecognizedFormat = null;
        AiUnavailable = false;
        AiUnavailableMessage = null;
        _categorizeProgressFloor = 0;
        _pdfExtractionCharged = false;
        _isSample = false;

        List<BankStatementLine> lines;
        var ext = Path.GetExtension(filePath).ToLowerInvariant();

        if (ext == ".pdf" || StatementImages.IsImage(filePath))
        {
            lines = await ImportPdfStatementAsync(filePath);
            // The PDF path shows its own messaging (usage limit, cancel, extraction failure)
            // and reports which of them it was, so just bail quietly when it returns nothing.
            if (lines.Count == 0)
                return;
        }
        else
        {

            // The modal only opens once the rows are read, so the overlay covers the read for a large or converted file.
            App.MainWindowViewModel?.ShowLoading("Scanning bank statement...".Translate());
            try
            {
                var recognized = CzechPack.IsOn(App.CompanyManager?.CompanyData)
                    ? (Action<CzechStatement>)(s => (RecognizedFormat, RecognizedDetail) = (Banner(s), CzechDetail))
                    : null;
                if (await App.ReadStatementFileAsync(filePath, recognized, s => (RecognizedFormat, RecognizedDetail) = (Banner(s), Norma43Detail)) is not { } read) return;
                lines = read;
            }
            catch (UnreadableStatementFileException ex)
            {
                App.MainWindowViewModel?.HideLoading();
                _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, $"bank:unreadable:{ext.TrimStart('.')}");
                await App.ShowInfoDialogAsync(
                    "Import Bank Statement".Translate(),
                    ImportRescueMessages.UnreadableStatement(ex));
                _ = ImportDiagnosticOffer.SendAsync(filePath, $"bank:unreadable:{ext.TrimStart('.')}");
                return;
            }
            finally
            {
                App.MainWindowViewModel?.HideLoading();
            }

            // Don't fail silently when the file isn't a recognizable bank statement (e.g. the user
            // picked the wrong spreadsheet): tell them what's expected instead of doing nothing.
            if (lines.Count == 0)
            {
                _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, $"bank:no-rows:{ext.TrimStart('.')}");
                await App.ShowInfoDialogAsync(
                    "Import Bank Statement".Translate(),
                    "No transactions were found in this file. Make sure it's a bank statement with Date, Description and Amount (or Debit/Credit) columns.".Translate());
                _ = ImportDiagnosticOffer.SendAsync(filePath, $"bank:no-rows:{ext.TrimStart('.')}");
                return;
            }
        }

        await ShowRowsAsync(lines);
    }

    private static string CzechDetail => "Dates, amounts and the other account are read straight from the bank's layout. In Bank Matching, a payment whose variable symbol is the number of an invoice is matched to that invoice.".Translate();

    private static string Norma43Detail => "Dates, amounts and concepts are read straight from the Norma 43 file. In Bank Matching, a transfer whose reference is the number of an invoice is matched to that invoice.".Translate();

    /// <summary>The banner line naming the bank, the format and the account a Czech statement was read as.</summary>
    internal static string Banner(CzechStatement statement) => (statement.BankName, statement.Account) switch
    {
        ({ } bank, { } account) => "{0} statement ({1}), account {2}".TranslateFormat(bank, statement.FormatName, account),
        (null, { } account) => "Bank statement ({0}), account {1}".TranslateFormat(statement.FormatName, account),
        ({ } bank, null) => "{0} statement ({1})".TranslateFormat(bank, statement.FormatName),
        _ => "Bank statement ({0})".TranslateFormat(statement.FormatName)
    };

    /// <summary>The banner line for a Norma 43 statement: the account, the dates it covers and whether its balances agree.</summary>
    internal static string Banner(Core.Services.Spain.Norma43Statement statement) =>
        (statement.Balances
            ? "Norma 43 statement, account {0}, {1} to {2}. The balances at both ends match the movements."
            : "Norma 43 statement, account {0}, {1} to {2}. The closing balance doesn't match the movements, so a line may be missing.")
        .TranslateFormat(statement.AccountText, DateFormatService.Format(statement.From), DateFormatService.Format(statement.To));

    /// <summary>Opens the review with the sample's statement of purchases and sales it doesn't have yet, whose lines name its own products, suppliers and customers so the AI is never asked.</summary>
    public async Task OpenSampleAsync(List<BankStatementLine> lines)
    {
        FileName = "Sample statement".Translate();
        RecognizedFormat = null;
        AiUnavailable = false;
        AiUnavailableMessage = null;
        _categorizeProgressFloor = 0;
        _pdfExtractionCharged = false;
        _isSample = true;
        await ShowRowsAsync(lines);
    }

    private async Task ShowRowsAsync(List<BankStatementLine> lines)
    {
        _validationAttempted = false;

        // Show the modal in its loading state, run deterministic + AI categorization, then reveal the table.
        LoadingMessage = "Categorizing your statement...".Translate();
        CategorizeProgress = _categorizeProgressFloor;
        ShowCategorizeProgress = _categorizeProgressFloor > 0;
        IsLoading = true;
        IsOpen = true;

        PopulateRows(lines);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ImportPreviewShown, $"bank:{lines.Count}");
        await CategorizeWithAiAsync();

        IsLoading = false;
    }

    // --- Commands ---

    [RelayCommand]
    private async Task Import()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null) return;

        var toImport = Rows.Where(r => r.IsIncluded).ToList();
        if (toImport.Count == 0) return;

        // Gate: show required-field errors if any included row is incomplete.
        if (!_validationAttempted || toImport.Any(r => !r.IsComplete))
        {
            _validationAttempted = true;
            RefreshState();
            if (toImport.Any(r => !r.IsComplete)) return;
        }

        // Confirm before re-importing rows that already exist, so the user knowingly creates
        // duplicate transactions (or backs out and unchecks them).
        var duplicateCount = toImport.Count(r => r.AlreadyImported);
        if (duplicateCount > 0 && App.ConfirmationDialog is { } confirm)
        {
            var result = await confirm.ShowAsync(new ConfirmationDialogOptions
            {
                Title = "Import duplicates?".Translate(),
                Message = "{0} of these transactions already exist in your books. Importing will create duplicate copies. Import them again anyway?".TranslateFormat(duplicateCount),
                PrimaryButtonText = "Import anyway".Translate(),
                CancelButtonText = "Cancel".Translate(),
                IsPrimaryDestructive = true
            });
            if (result != ConfirmationResult.Primary)
            {
                _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, $"bank:duplicates:{duplicateCount}");
                return;
            }
        }

        // A sale or purchase dated in a filed sales tax return can't be added, so those lines are left out or the import is called off.
        var filedLines = toImport.Where(r => !r.IsOwnerMoney && FiledPeriodLock.IsLocked(data, r.Date.DateTime)).ToList();
        if (filedLines.Count > 0)
        {
            var skipFiled = App.ConfirmationDialog is not { } filedConfirm
                || await filedConfirm.ShowAsync(new ConfirmationDialogOptions
                {
                    Title = "Filed sales tax return".Translate(),
                    Message = filedLines.Count == 1
                        ? "1 row is dated in a filed sales tax return.".Translate()
                        : "{0} rows are dated in a filed sales tax return.".TranslateFormat(filedLines.Count),
                    PrimaryButtonText = "Skip them".Translate(),
                    CancelButtonText = "Cancel import".Translate()
                }) == ConfirmationResult.Primary;
            if (!skipFiled)
            {
                _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, $"bank:filed:{filedLines.Count}");
                return;
            }

            toImport.RemoveAll(filedLines.Contains);
            if (toImport.Count == 0)
            {
                await App.ShowInfoDialogAsync("Filed sales tax return".Translate(),
                    "Every line is dated in a filed sales tax return, so nothing was imported.".Translate());
                return;
            }
        }

        // Every transaction stores a USD equivalent, so rows go in pending unless the rate for their own date is already cached, and a statement is mostly dates the cache has never seen. Owner money is converted when it is reported, so its dates need no rate now.
        var companyCurrency = data.Settings.Localization.Currency;
        if (!UsdConversion.IsUsd(companyCurrency)
            && !await App.EnsureImportRatesAsync(toImport.Where(r => !r.IsOwnerMoney).Select(r => r.Date.Date).Distinct().ToList(), "bank"))
        {
            return;
        }

        // Past every gate, so this is the last moment the books look the way they did before.
        await App.BackUpBeforeRiskyChangeAsync();

        var resolutions = toImport.Select(ResolutionFor).ToList();

        // Snapshot id counters before CreateFromLines bumps them.
        var preCounters = data.IdCounters.Clone();

        // linkToBankLine: false -> plain transactions, no bank-match flag.
        var importSource = ImportTracking.ForStatementFile(FileName);
        var creation = new BankLineImportService(rules: _taxRules).CreateFromLines(data, resolutions, linkToBankLine: false, importSource);

        // Learn a rule per line (merchant -> product + counterparty) so the next import is pre-filled.
        var ruleCaptures = LearnRules(data, resolutions, toImport);

        var postCounters = data.IdCounters.Clone();

        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Import bank statement".Translate(),
            () => UndoImport(data, creation, ruleCaptures, preCounters, postCounters),
            () => RedoImport(data, creation, ruleCaptures, postCounters)));

        App.CompanyManager?.MarkAsChanged();
        // Duplicates are the rows imported again anyway, and skipped the ones flagged as already imported and left out.
        var skippedDuplicates = Rows.Count(r => r.AlreadyImported && !r.IsIncluded);
        IsOpen = false;

        // The sample statement is counted apart from real imports, and doesn't tick off the user's own import step.
        if (_isSample)
        {
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.DataImported, $"bank-sample:{toImport.Count}");
            return;
        }

        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.DataImported,
            $"bank:{toImport.Count}:duplicates:{duplicateCount}:skipped:{skippedDuplicates}");
        // Rows the user left out themselves, apart from the duplicates the preview left out for them, are usually rows that were read wrong.
        var unticked = Rows.Count(r => !r.IsIncluded && !r.AlreadyImported);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ImportRowsUnticked, $"{importSource}:{unticked}/{Rows.Count}");
        TutorialService.Instance.CompleteChecklistItem(TutorialService.ChecklistItems.ImportData);
    }

    /// <summary>Turns every line's money in into money out and back, for a card statement that lists purchases as positive amounts.</summary>
    [RelayCommand]
    private void SwapMoneyInAndOut()
    {
        var data = App.CompanyManager?.CompanyData;
        foreach (var row in Rows)
        {
            row.Amount = -row.Amount;
            // The product, category and supplier or customer were chosen for the other direction, so they are chosen again, from your rules and names, for this one.
            row.ClearPicks();
            if (data != null)
                ApplyDeterministicPrefill(data, row);
            SuggestTaxCode(row);
        }

        // Whether a line is already in the books depends on whether it is money in or out, so it is checked again.
        if (data != null)
            RecheckAlreadyImported(data);

        RefreshState();
    }

    [RelayCommand]
    private async Task Cancel()
    {
        // Discard is confirmed whenever an import is in flight, whether rows are already parsed or a file is still loading with none yet.
        if ((Rows.Count > 0 || IsLoading) && !await ConfirmDiscardNewAsync())
            return;
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ImportAbandoned, $"bank:preview:{Rows.Count}");
        IsOpen = false;
    }

    private static BankLineResolution ResolutionFor(ImportLineRow r)
    {
        var line = new BankStatementLine
        {
            Id = string.IsNullOrEmpty(r.SourceLine.Id) ? Guid.NewGuid().ToString("N") : r.SourceLine.Id,
            Date = r.Date.DateTime,
            Description = r.Description,
            Amount = r.CreateAsRevenue ? Math.Abs(r.Amount) : -Math.Abs(r.Amount)
        };

        // An owner row still holds its earlier picks so switching it back restores them, but none of them are created.
        return r.IsOwnerMoney
            ? new BankLineResolution { Line = line, Type = BookRecordType.OwnerMoney }
            : new BankLineResolution
            {
                Line = line,
                Type = r.CreateAsRevenue ? BookRecordType.Revenue : BookRecordType.Expense,
                ProductId = r.ResolvedProductId,
                NewProductName = r.ResolvedProductId == null ? r.NewProductName : null,
                ProductCategoryId = r.NewProductCategoryId,
                NewProductCategoryName = r.NewProductCategoryId == null ? r.NewProductCategoryName : null,
                CounterpartyId = r.ResolvedCounterpartyId,
                NewCounterpartyName = r.ResolvedCounterpartyId == null ? r.NewCounterpartyName : null,
                TaxCodeId = r.TaxCodeId
            };
    }

    private List<RuleLearningCapture> LearnRules(CompanyData data, List<BankLineResolution> resolutions, List<ImportLineRow> rows)
    {
        var ruleCaptures = new List<RuleLearningCapture>();

        foreach (var (res, row) in resolutions.Zip(rows))
        {
            // Owner money has no category, so it gives a rule nothing to assign.
            if (res.Type == BookRecordType.OwnerMoney) continue;

            // Resolve the final product id (existing, or the one just created by name+type).
            var type = res.Type == BookRecordType.Revenue ? CategoryType.Revenue : CategoryType.Expense;
            var productId = res.ProductId;
            if (productId == null && !string.IsNullOrWhiteSpace(res.NewProductName))
                productId = data.Products.FirstOrDefault(p =>
                    p.Type == type && string.Equals(p.Name, res.NewProductName!.Trim(), StringComparison.OrdinalIgnoreCase))?.Id;

            if (productId == null) continue; // nothing meaningful to remember

            var counterpartyId = res.CounterpartyId;
            if (counterpartyId == null && !string.IsNullOrWhiteSpace(res.NewCounterpartyName))
            {
                counterpartyId = res.Type == BookRecordType.Revenue
                    ? data.Customers.FirstOrDefault(c => string.Equals(c.Name, res.NewCounterpartyName!.Trim(), StringComparison.OrdinalIgnoreCase))?.Id
                    : data.Suppliers.FirstOrDefault(s => string.Equals(s.Name, res.NewCounterpartyName!.Trim(), StringComparison.OrdinalIgnoreCase))?.Id;
            }

            var categoryId = data.GetProduct(productId)?.CategoryId ?? string.Empty;

            // A bank import rule exists to assign a category, so a resolved product without one gives the rule nothing to assign.
            if (string.IsNullOrEmpty(categoryId)) continue;

            var token = MerchantNormalizer.Normalize(res.Line.Description);
            var existing = data.Settings.BankCategoryRules.FirstOrDefault(r =>
                r.Pattern == token && r.MatchType == RuleMatchType.Contains);

            RulePriorState? prior = existing == null ? null : new RulePriorState(
                existing.CategoryId, existing.ProductId, existing.TransactionType, existing.CounterpartyId,
                existing.TaxCodeId, existing.Source, existing.UpdatedAt);

            // Only a code picked by hand or kept from the rule is remembered, so one the supplier or product gives follows them if they change.
            var rule = CategoryRuleService.Learn(data, res.Line.Description, categoryId, res.Type, counterpartyId, productId,
                row.TaxCodePicked ? row.TaxCodeId : null);

            var post = new RulePostState(rule.CategoryId, rule.ProductId, rule.TransactionType, rule.CounterpartyId,
                rule.TaxCodeId, rule.Source, rule.UpdatedAt);

            ruleCaptures.Add(new RuleLearningCapture(rule, prior, post));
        }

        return ruleCaptures;
    }

    // --- AI categorization (batched, runs after the modal opens) ---

    private async Task CategorizeWithAiAsync()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null) return;

        // The sample never spends an AI import, and its lines are all filled in from their names.
        var pending = RowsToCategorize();
        if (pending.Count == 0 || _isSample) return;

        try
        {
            using var usage = new UsageLimitService(UsageLimit.AiImports("bank"), App.LicenseService, App.ErrorLogger);
            // PDF imports already paid their single bank-import credit at extraction, so they neither re-check the limit nor charge again here.
            if (!_pdfExtractionCharged)
            {
                var check = await usage.CheckUsageAsync();
                // No AI imports available (or offline): leave blanks for the user. The import still works.
                if (!check.Allowed)
                {
                    SetAiUnavailable(!string.IsNullOrEmpty(check.ErrorMessage)
                        ? ConnectivityMessage.IsConnectivityMessage(check.ErrorMessage)
                            ? "AI categorization is unavailable: couldn't reach the server.".Translate()
                            : "AI categorization is unavailable: {0}".TranslateFormat(check.ErrorMessage.Translate())
                        : check.MonthlyLimit > 0
                            ? "AI categorization is off: you've used all {0} AI imports this month.".TranslateFormat(check.MonthlyLimit)
                            : "AI categorization needs a registered company.".Translate());
                    return;
                }
            }

            using var gemini = new GeminiService(App.ErrorLogger);
            if (!gemini.IsConfigured)
            {
                SetAiUnavailable("AI categorization needs a registered company.".Translate());
                return;
            }

            // Build the request and call the model off the UI thread.
            ShowCategorizeProgress = true;
            // Continue the one bar from where the read phase left off (0 for CSV/Excel, 60 for PDF).
            var floor = _categorizeProgressFloor;
            CategorizeProgress = floor;
            using var ticker = new EstimatedProgressTicker(
                OperationKind.BankCategorize, pct => CategorizeProgress = floor + pct * (100 - floor) / 100, sizeFeature: pending.Count);
            ticker.Start();
            var suggestions = await Task.Run(() =>
            {
                var request = BuildCategorizationRequest(data, pending);
                return gemini.GetBankLineSuggestionsAsync(request);
            });
            ticker.Complete();

            if (suggestions == null || suggestions.Count == 0)
            {
                SetAiUnavailable("AI couldn't categorize this statement. Select products manually.".Translate());
                return;
            }

            // The Gemini call already ran and cost a credit, so record usage even if the user has since closed the modal.
            if (!_pdfExtractionCharged)
                await usage.IncrementUsageAsync();

            // Closed during the call: the credit is counted, but don't bother writing suggestions back
            // to rows nobody is viewing.
            if (!IsOpen)
                return;

            ApplySuggestions(data, pending, suggestions);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.Api, "Bank statement AI categorization failed");
        }
    }

    private void SetAiUnavailable(string message)
    {
        AiUnavailable = true;
        AiUnavailableMessage = message;
    }

    /// <summary>The rows the AI pass fills in: those still missing a product or a supplier or customer, apart from owner money, which needs neither.</summary>
    internal List<ImportLineRow> RowsToCategorize() =>
        Rows.Where(r => !r.IsOwnerMoney && (!r.HasProduct || !r.HasCounterparty)).ToList();

    internal static BankLineCategorizationRequest BuildCategorizationRequest(CompanyData data, List<ImportLineRow> rows)
    {
        var req = new BankLineCategorizationRequest();

        foreach (var p in data.Products)
            req.ExistingProducts.Add(new ExistingProductInfo
            {
                Id = p.Id,
                Name = p.Name,
                CategoryName = string.IsNullOrEmpty(p.CategoryId) ? null : data.GetCategory(p.CategoryId)?.Name,
                IsRevenue = p.Type == CategoryType.Revenue
            });

        foreach (var c in data.Categories.Where(c => c.Type == CategoryType.Expense))
            req.ExistingExpenseCategories.Add(new ExistingCategoryInfo { Id = c.Id, Name = c.Name, Description = c.Description });
        foreach (var c in data.Categories.Where(c => c.Type == CategoryType.Revenue))
            req.ExistingRevenueCategories.Add(new ExistingCategoryInfo { Id = c.Id, Name = c.Name, Description = c.Description });

        foreach (var s in data.Suppliers)
            req.ExistingSuppliers.Add(new ExistingSupplierInfo { Id = s.Id, Name = s.Name });
        foreach (var c in data.Customers)
            req.ExistingCustomers.Add(new ExistingSupplierInfo { Id = c.Id, Name = c.Name });

        foreach (var r in rows)
            req.Lines.Add(new BankLineToCategorize { Index = r.Index, Description = r.Description, Amount = r.Amount, IsRevenue = r.CreateAsRevenue });

        return req;
    }

    private void ApplySuggestions(CompanyData data, List<ImportLineRow> pending, List<BankLineSuggestion> suggestions)
    {
        var byIndex = suggestions.Where(s => s.Index >= 0)
            .GroupBy(s => s.Index)
            .ToDictionary(g => g.Key, g => g.First());

        for (var i = 0; i < pending.Count; i++)
        {
            var row = pending[i];

            // Match strictly by the AI's explicit line index (the prompt requires the model to echo it for every line).
            if (!byIndex.TryGetValue(row.Index, out var s))
                continue;

            // Product (only fill if the user / rules didn't already set one).
            if (!row.HasProduct)
            {
                if (s.ProductId != null)
                {
                    var prod = AvailableProducts.FirstOrDefault(p => p.Id == s.ProductId);
                    if (prod != null) row.SetExistingProduct(prod, CategoryNameFor(data, prod));
                }
                if (!row.HasProduct && !string.IsNullOrWhiteSpace(s.NewProductName))
                {
                    // Only trust a categoryId that resolves to a real category.
                    var existingCat = string.IsNullOrEmpty(s.ProductCategoryId) ? null : data.GetCategory(s.ProductCategoryId);
                    var categoryId = existingCat?.Id;
                    var newCatName = existingCat != null
                        ? null
                        : (!string.IsNullOrWhiteSpace(s.NewProductCategoryName) ? s.NewProductCategoryName : s.ProductCategoryId);
                    row.SetNewProduct(s.NewProductName!, categoryId, newCatName, existingCat?.Name ?? newCatName);
                }
            }

            // Counterparty (only fill if still empty).
            if (!row.HasCounterparty)
            {
                if (s.CounterpartyId != null)
                {
                    if (row.CreateAsRevenue)
                    {
                        var c = AvailableCustomers.FirstOrDefault(x => x.Id == s.CounterpartyId);
                        if (c != null) row.SetExistingCustomer(c);
                    }
                    else
                    {
                        var sup = AvailableSuppliers.FirstOrDefault(x => x.Id == s.CounterpartyId);
                        if (sup != null) row.SetExistingSupplier(sup);
                    }
                }
                if (!row.HasCounterparty && !string.IsNullOrWhiteSpace(s.NewCounterpartyName))
                    row.SetNewCounterparty(s.NewCounterpartyName!);
            }
        }

        RefreshState();
    }

    private static string? CategoryNameFor(CompanyData data, Product product) =>
        string.IsNullOrEmpty(product.CategoryId) ? null : data.GetCategory(product.CategoryId)?.Name;

    // --- Undo / Redo ---

    private void UndoImport(CompanyData data, BankImportCreation creation,
        List<RuleLearningCapture> ruleCaptures, IdCounters preCounters, IdCounters postCounters)
    {
        creation.Undo(data);

        // Newest first: when two lines updated the same rule, each capture's Prior is the state the
        // line before it left, so only a reverse walk ends on the rule as it was before the import.
        for (var i = ruleCaptures.Count - 1; i >= 0; i--)
        {
            var cap = ruleCaptures[i];
            if (cap.Prior == null)
            {
                data.Settings.BankCategoryRules.RemoveRecord(cap.Rule);
            }
            else
            {
                cap.Rule.CategoryId = cap.Prior.CategoryId;
                cap.Rule.ProductId = cap.Prior.ProductId;
                cap.Rule.TransactionType = cap.Prior.TransactionType;
                cap.Rule.CounterpartyId = cap.Prior.CounterpartyId;
                cap.Rule.TaxCodeId = cap.Prior.TaxCodeId;
                cap.Rule.Source = cap.Prior.Source;
                cap.Rule.UpdatedAt = cap.Prior.UpdatedAt;
            }
        }

        data.IdCounters.RewindTo(preCounters, postCounters);
        data.MarkAsModified();
        App.CompanyManager?.MarkAsChanged();
    }

    private void RedoImport(CompanyData data, BankImportCreation creation,
        List<RuleLearningCapture> ruleCaptures, IdCounters postCounters)
    {
        creation.Redo(data);

        foreach (var cap in ruleCaptures)
        {
            if (cap.Prior == null)
            {
                data.Settings.BankCategoryRules.RestoreRecord(cap.Rule);
            }
            else
            {
                cap.Rule.CategoryId = cap.Post.CategoryId;
                cap.Rule.ProductId = cap.Post.ProductId;
                cap.Rule.TransactionType = cap.Post.TransactionType;
                cap.Rule.CounterpartyId = cap.Post.CounterpartyId;
                cap.Rule.TaxCodeId = cap.Post.TaxCodeId;
                cap.Rule.Source = cap.Post.Source;
                cap.Rule.UpdatedAt = cap.Post.UpdatedAt;
            }
        }

        data.IdCounters.RaiseTo(postCounters);
        data.MarkAsModified();
        App.CompanyManager?.MarkAsChanged();
    }

    // --- Populate / deterministic pre-fill ---

    private void PopulateRows(List<BankStatementLine> lines)
    {
        var data = App.CompanyManager?.CompanyData;

        ReloadProducts();
        ReloadCategories();
        ReloadSuppliers();
        ReloadCustomers();
        ReloadTaxCodes(data, lines);

        Rows.Clear();

        var index = 0;
        foreach (var line in lines)
        {
            var row = new ImportLineRow(line) { Index = index++ };
            row.OpenCreateCounterparty = () => OpenCreateCounterpartyForRow(row);
            row.CategoriesFor = isRevenue => isRevenue ? RevenueCategories : ExpenseCategories;
            row.TaxCodesFor = isRevenue => isRevenue ? SaleTaxCodes : PurchaseTaxCodes;
            row.ProductCategoryNameLookup = p => data != null ? CategoryNameFor(data, p) : null;

            if (data != null)
                ApplyDeterministicPrefill(data, row);
            SuggestTaxCode(row);

            row.PropertyChanged += (_, e) =>
            {
                RefreshState();
                if (e.PropertyName is nameof(ImportLineRow.NewCounterpartyName)
                    or nameof(ImportLineRow.CreateAsRevenue))
                {
                    SyncTypedCounterparties();
                }

                // The code a line starts with comes from its supplier or customer, product and category, so it is chosen again when one of them changes.
                if (e.PropertyName is nameof(ImportLineRow.ResolvedProductId) or nameof(ImportLineRow.ResolvedCounterpartyId)
                    or nameof(ImportLineRow.IsNewCategory) or nameof(ImportLineRow.CreateAsRevenue) or nameof(ImportLineRow.IsOwnerMoney))
                {
                    SuggestTaxCode(row);
                }

                // Owner money is looked for among the owner money entries, not the sales and purchases, so the line is checked again.
                if (e.PropertyName == nameof(ImportLineRow.IsOwnerMoney) && data != null)
                    RecheckAlreadyImported(data);
            };
            Rows.Add(row);
        }

        if (data != null)
            FlagAlreadyImported(data);

        RefreshState();
    }

    /// <summary>
    /// Flags rows that already exist as a transaction or owner money entry (matched on kind + date +
    /// amount + description). They stay included and show an "Already imported" note; the import asks
    /// the user to confirm before creating duplicates from them.
    /// </summary>
    private void FlagAlreadyImported(CompanyData data)
    {
        // Counted, not just looked up, so two identical purchases with one already in the books flag only one of them.
        var existing = new Dictionary<string, int>(StringComparer.Ordinal);
        void Hold(string key) => existing[key] = existing.GetValueOrDefault(key) + 1;
        foreach (var e in data.Expenses)
            Hold(TxKey("E", e.Date, e.Total, e.Description));
        foreach (var r in data.Revenues)
            Hold(TxKey("R", r.Date, r.Total, r.Description));
        foreach (var o in data.OwnerMoney)
            Hold(TxKey(o.Direction == OwnerMoneyDirection.In ? "OI" : "OO", o.Date, o.Amount, o.Description));

        foreach (var row in Rows)
        {
            var kind = row.IsOwnerMoney
                ? row.CreateAsRevenue ? "OI" : "OO"
                : row.CreateAsRevenue ? "R" : "E";
            var key = TxKey(kind, row.Date.DateTime, row.Amount, row.Description);
            if (existing.TryGetValue(key, out var count) && count > 0)
            {
                existing[key] = count - 1;
                row.AlreadyImported = true;
            }
        }
    }

    private void RecheckAlreadyImported(CompanyData data)
    {
        foreach (var row in Rows)
            row.AlreadyImported = false;
        FlagAlreadyImported(data);
    }

    /// <summary>Stable key for duplicate detection: kind + date (day) + absolute amount + description.</summary>
    private static string TxKey(string kind, DateTime date, decimal amount, string? description) =>
        string.Join("|",
            kind,
            date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            Math.Abs(amount).ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
            (description ?? string.Empty).Trim().ToLowerInvariant());

    /// <summary>Free, instant pre-fill: learned rules first, then an obvious name match against existing entities.</summary>
    private void ApplyDeterministicPrefill(CompanyData data, ImportLineRow row)
    {
        // The owner money switch wins over a learned rule or a name match.
        if (row.IsOwnerMoney) return;

        // 1. Learned rule (remembers product + counterparty for this merchant). The sign of the amount decides
        // the kind of line, so a rule learned from the other kind, such as a purchase when this is its refund, is left out.
        var rule = CategoryRuleService.Match(data.Settings.BankCategoryRules, row.Description);
        var kind = row.CreateAsRevenue ? BookRecordType.Revenue : BookRecordType.Expense;
        if (rule != null && (rule.TransactionType == null || rule.TransactionType == kind))
        {
            if (rule.ProductId != null)
            {
                var prod = AvailableProducts.FirstOrDefault(p => p.Id == rule.ProductId);
                if (prod != null) row.SetExistingProduct(prod, CategoryNameFor(data, prod));
            }

            if (rule.CounterpartyId != null)
                ApplyCounterpartyId(row, rule.CounterpartyId);

            if (rule.TaxCodeId != null && _tax?.Catalog.Resolve(rule.TaxCodeId, row.Date.Date) is { } ruleCode)
                row.PickTaxCode(AddTaxCode(row.CreateAsRevenue ? SaleTaxCodes : PurchaseTaxCodes, ruleCode));
        }

        // 2. Obvious text match for a product (merchant name already in your product list).
        if (!row.HasProduct)
        {
            var prod = MatchByName(row.Description, AvailableProducts.Where(p =>
                p.Type == (row.CreateAsRevenue ? CategoryType.Revenue : CategoryType.Expense)), p => p.Name, p => p);
            if (prod != null) row.SetExistingProduct(prod, CategoryNameFor(data, prod));
        }

        // 3. Obvious text match for the counterparty.
        if (!row.HasCounterparty)
        {
            if (row.CreateAsRevenue)
            {
                var c = MatchByName(row.Description, AvailableCustomers, x => x.Name, x => x);
                if (c != null) row.SetExistingCustomer(c);
            }
            else
            {
                var s = MatchByName(row.Description, AvailableSuppliers, x => x.Name, x => x);
                if (s != null) row.SetExistingSupplier(s);
            }
        }

        // 4. The name the bank gives the other account, as a supplier or customer to create.
        if (!row.HasCounterparty && !string.IsNullOrWhiteSpace(row.SourceLine.CounterpartyName))
            row.SetNewCounterparty(row.SourceLine.CounterpartyName);
    }

    private void ApplyCounterpartyId(ImportLineRow row, string counterpartyId)
    {
        if (row.CreateAsRevenue)
        {
            var c = AvailableCustomers.FirstOrDefault(x => x.Id == counterpartyId);
            if (c != null) row.SetExistingCustomer(c);
        }
        else
        {
            var s = AvailableSuppliers.FirstOrDefault(x => x.Id == counterpartyId);
            if (s != null) row.SetExistingSupplier(s);
        }
    }

    /// <summary>Returns the first entity whose normalized name appears in the normalized description.</summary>
    private static TResult? MatchByName<TItem, TResult>(string description, IEnumerable<TItem> items,
        Func<TItem, string> nameSelector, Func<TItem, TResult> resultSelector) where TResult : class
    {
        var token = MerchantNormalizer.Normalize(description);
        if (token.Length == 0) return null;

        foreach (var item in items)
        {
            var name = MerchantNormalizer.Normalize(nameSelector(item));
            if (name.Length >= 3 && token.Contains(name, StringComparison.Ordinal))
                return resultSelector(item);
        }
        return null;
    }

    // --- "Create one" — open standard create modals and select the new entity on the row ---

    /// <summary>
    /// Opens the standard Supplier modal (expense rows) or Customer modal (revenue rows).
    /// When saved, reloads counterparties and selects the new entity on <paramref name="row"/>.
    /// </summary>
    private void OpenCreateCounterpartyForRow(ImportLineRow row)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null) return;

        if (!row.CreateAsRevenue)
        {
            var supplierModals = App.SupplierModalsViewModel;
            if (supplierModals == null) return;

            var knownIds = data.Suppliers.Select(s => s.Id).ToHashSet();

            void OnSaved(object? s, EventArgs e)
            {
                supplierModals.SupplierSaved -= OnSaved;
                ReloadSuppliers();
                var newSupplier = data.Suppliers.FirstOrDefault(s => !knownIds.Contains(s.Id));
                if (newSupplier != null) row.SetExistingSupplier(newSupplier);
            }

            supplierModals.SupplierSaved += OnSaved;
            supplierModals.OpenAddModal();
        }
        else
        {
            var customerModals = App.CustomerModalsViewModel;
            if (customerModals == null) return;

            var knownIds = data.Customers.Select(c => c.Id).ToHashSet();

            void OnSaved(object? s, EventArgs e)
            {
                customerModals.CustomerSaved -= OnSaved;
                ReloadCustomers();
                var newCustomer = data.Customers.FirstOrDefault(c => !knownIds.Contains(c.Id));
                if (newCustomer != null) row.SetExistingCustomer(newCustomer);
            }

            customerModals.CustomerSaved += OnSaved;
            customerModals.OpenAddModal();
        }
    }

    private void ReloadProducts()
    {
        var data = App.CompanyManager?.CompanyData;
        AvailableProducts.Clear();
        if (data != null)
            foreach (var p in data.Products.OrderBy(p => p.Name))
                AvailableProducts.Add(p);
    }

    private void ReloadCategories()
    {
        var data = App.CompanyManager?.CompanyData;
        ExpenseCategories.Clear();
        RevenueCategories.Clear();
        if (data == null) return;
        foreach (var c in data.Categories.OrderBy(c => c.Name))
            (c.Type == CategoryType.Revenue ? RevenueCategories : ExpenseCategories).Add(c);
    }

    private void ReloadTaxCodes(CompanyData? data, List<BankStatementLine> lines)
    {
        SaleTaxCodes.Clear();
        PurchaseTaxCodes.Clear();
        ShowTaxCodes = data != null && SalesTaxRegistrations.Of(data).Count > 0;
        _tax = ShowTaxCodes ? new ImportTaxContext(data!, _taxRules) : null;
        if (_tax == null) return;

        // Every code any of the statement's dates offers is listed, newest date first, since a rate can change partway through.
        foreach (var date in lines.Select(DateOf).Distinct().OrderByDescending(d => d))
        {
            foreach (var code in _tax.Catalog.ForSales(date)) AddTaxCode(SaleTaxCodes, code);
            foreach (var code in _tax.Catalog.ForPurchases(date)) AddTaxCode(PurchaseTaxCodes, code);
        }
    }

    // A line with no date is shown as today, so its codes are today's.
    private static DateTime DateOf(BankStatementLine line) => line.Date == default ? DateTime.Today : line.Date.Date;

    private static TaxCodeOption AddTaxCode(ObservableCollection<TaxCodeOption> list, ResolvedTaxCode code)
    {
        if (list.FirstOrDefault(o => o.Id == code.Id) is { } listed) return listed;
        var option = new TaxCodeOption(code.Id, code.Name, TaxCodePickerViewModel.TreatmentText(code.Treatment));
        list.Add(option);
        return option;
    }

    /// <summary>Shows the code the line's supplier or customer, product and category give, unless a code was picked for it.</summary>
    private void SuggestTaxCode(ImportLineRow row)
    {
        if (_tax == null || row.IsOwnerMoney) return;
        var resolution = ResolutionFor(row);
        var codeId = BankLineImportService.StartingTaxCode(_tax, resolution);
        // A code the chooser makes for one sale, such as a kind code with the owner's local rate, is listed once a line holds it.
        if (codeId != null && _tax.Catalog.Resolve(codeId, resolution.Line.Date.Date) is { } code)
            AddTaxCode(row.CreateAsRevenue ? SaleTaxCodes : PurchaseTaxCodes, code);
        row.SuggestTaxCode(codeId);
    }

    private void ReloadSuppliers()
    {
        OptionLoader.Fill(AvailableSuppliers, OptionLoader.Suppliers(App.CompanyManager?.CompanyData));
        SyncTypedCounterparties();
    }

    private void ReloadCustomers()
    {
        OptionLoader.Fill(AvailableCustomers, OptionLoader.Customers(App.CompanyManager?.CompanyData));
        SyncTypedCounterparties();
    }

    /// <summary>
    /// Offers a name typed on one row in every other row's picker, so a statement with ten lines
    /// from one supplier is assigned by picking rather than by typing the name ten times. Typing
    /// it again is safe, since the import finds a supplier by name before creating one, but a
    /// second spelling makes a second record, and nothing else here helps you stay consistent.
    ///
    /// The entries stand for a name, not a record, so they carry no id. Picking one therefore
    /// means the same as typing it, which is what UseTypedCounterparty relies on.
    /// </summary>
    private void SyncTypedCounterparties()
    {
        var data = App.CompanyManager?.CompanyData;

        var suppliers = TypedNames(r => !r.CreateAsRevenue)
            .Where(n => data?.Suppliers.Any(x => NameIs(x.Name, n)) != true)
            .ToList();
        SyncOffered(AvailableSuppliers, suppliers, x => x.Name, x => string.IsNullOrEmpty(x.Id),
            n => new Supplier { Name = n });

        var customers = TypedNames(r => r.CreateAsRevenue)
            .Where(n => data?.Customers.Any(x => NameIs(x.Name, n)) != true)
            .ToList();
        SyncOffered(AvailableCustomers, customers, x => x.Name, x => string.IsNullOrEmpty(x.Id),
            n => new Customer { Name = n });
    }

    private static bool NameIs(string? a, string b) => string.Equals(a?.Trim(), b, StringComparison.OrdinalIgnoreCase);

    private List<string> TypedNames(Func<ImportLineRow, bool> forKind) =>
        Rows.Where(r => forKind(r) && !string.IsNullOrWhiteSpace(r.NewCounterpartyName))
            .Select(r => r.NewCounterpartyName!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static void SyncOffered<T>(
        ObservableCollection<T> list,
        List<string> names,
        Func<T, string?> nameOf,
        Func<T, bool> isOffered,
        Func<string, T> make) where T : class
    {
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (isOffered(list[i]) && !names.Any(n => NameIs(nameOf(list[i]), n)))
                list.RemoveAt(i);
        }

        foreach (var name in names)
        {
            if (!list.Any(x => NameIs(nameOf(x), name)))
                list.Add(make(name));
        }
    }

    private void RefreshState()
    {
        IncludedCount = Rows.Count(r => r.IsIncluded);
        OnPropertyChanged(nameof(IncludedCountText)); // total (Rows.Count) may have changed too

        var includedRows = Rows.Where(r => r.IsIncluded).ToList();

        if (_validationAttempted)
        {
            var allComplete = includedRows.Count > 0 && includedRows.All(r => r.IsComplete);
            HasValidationMessage = includedRows.Count > 0 && !allComplete;

            foreach (var row in includedRows)
            {
                row.HasProductError = !row.IsOwnerMoney && !row.HasProduct;
                row.HasCounterpartyError = !row.IsOwnerMoney && !row.HasCounterparty;
                row.HasAmountError = row.IsOwnerMoney && row.Amount == 0;
            }
        }
        else
        {
            HasValidationMessage = false;
        }

        foreach (var row in Rows.Where(r => !r.IsIncluded))
        {
            row.HasProductError = false;
            row.HasCounterpartyError = false;
            row.HasAmountError = false;
        }
    }

    /// <summary>
    /// PDF bank statement import through <see cref="App.ReadBankPdfStatementAsync"/>. The usage check
    /// runs first (as a dialog); on success the import modal opens and the PDF is read INSIDE it,
    /// driving the modal's progress bar, so the whole import uses one consistent UI.
    /// </summary>
    private async Task<List<BankStatementLine>> ImportPdfStatementAsync(string filePath)
    {
        EstimatedProgressTicker? ticker = null;
        var extracted = await App.ReadBankPdfStatementAsync(filePath, new App.BankPdfReadProgress(
            Begin: size =>
            {
                LoadingMessage = StatementImages.IsImage(filePath) ? "Reading statement photo...".Translate() : "Reading PDF statement...".Translate();
                CategorizeProgress = 0;
                ShowCategorizeProgress = true;
                IsLoading = true;
                IsOpen = true;
                // Reading fills the first 60% of the bar; the categorize phase fills the rest, so the
                // whole import reads as one continuous bar.
                ticker = new EstimatedProgressTicker(
                    OperationKind.BankPdfExtract, pct => CategorizeProgress = pct * 0.6, uploadBytes: size);
                ticker.Start();
            },
            End: succeeded =>
            {
                if (succeeded)
                {
                    ticker?.Complete();
                    _categorizeProgressFloor = 60;
                }
                ticker?.Dispose();
                if (!succeeded && IsOpen)
                {
                    IsOpen = false;
                    IsLoading = false;
                }
            },
            StillWanted: () => IsOpen));

        if (extracted.Count == 0)
            return [];

        // This PDF import has now paid its single bank-import credit, so the AI categorization pass
        // that runs next must not charge again.
        _pdfExtractionCharged = true;

        // Closed during the read: the credit is counted, but don't hand rows to a modal nobody's
        // viewing. Reported so walking away mid-read is not read as the extractor finding nothing.
        if (!IsOpen)
        {
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ImportFailed, "bank-pdf:cancelled");
            return [];
        }
        return extracted;
    }

    // --- Nested helper types (rule capture) ---

    private sealed record RulePriorState(
        string CategoryId,
        string? ProductId,
        BookRecordType? TransactionType,
        string? CounterpartyId,
        string? TaxCodeId,
        RuleSource Source,
        DateTime UpdatedAt);

    private sealed record RulePostState(
        string CategoryId,
        string? ProductId,
        BookRecordType? TransactionType,
        string? CounterpartyId,
        string? TaxCodeId,
        RuleSource Source,
        DateTime UpdatedAt);

    private sealed record RuleLearningCapture(
        BankCategoryRule Rule,
        RulePriorState? Prior,
        RulePostState Post);
}

/// <summary>
/// Display and resolution wrapper for a single bank statement line in the import modal.
/// </summary>
public partial class ImportLineRow : ObservableObject
{
    public BankStatementLine SourceLine { get; }

    /// <summary>Position in the parent Rows collection, used to map AI suggestions back to the row.</summary>
    public int Index { get; set; }

    public ImportLineRow(BankStatementLine line)
    {
        SourceLine = line;
        _isIncluded = true;
        _date = line.Date == default ? DateTimeOffset.Now : new DateTimeOffset(line.Date);
        _amount = line.Amount;
        CreateAsRevenue = line.Amount > 0;
    }

    [ObservableProperty] private bool _isIncluded;

    /// <summary>True when an identical transaction or owner money entry (kind + date + amount + description)
    /// already exists. The row stays included; importing shows a confirmation before creating duplicates.</summary>
    [ObservableProperty] private bool _alreadyImported;

    /// <summary>True when the line is money the owner put in or took out, which needs no product, category or supplier or customer.</summary>
    [ObservableProperty] private bool _isOwnerMoney;

    [RelayCommand]
    private void ToggleOwnerMoney() => IsOwnerMoney = !IsOwnerMoney;

    [ObservableProperty] private DateTimeOffset _date;
    [ObservableProperty] private decimal _amount;

    /// <summary>True when an owner money row is left at zero, since an owner entry's amount is above zero.</summary>
    [ObservableProperty] private bool _hasAmountError;

    /// <summary>True = Revenue, False = Expense. It follows the sign of the amount, which is the only place it is set.</summary>
    public bool CreateAsRevenue { get; private set; }

    // An amount of zero is a box being retyped, so the line keeps the kind it had until a sign is given.
    partial void OnAmountChanged(decimal value)
    {
        if (value == 0 || value > 0 == CreateAsRevenue)
            return;

        CreateAsRevenue = value > 0;
        // A sale takes a sales code and a purchase a purchase code, so a code picked for the other kind no longer fits.
        TaxCodePicked = false;
        OnPropertyChanged(nameof(TaxCodeOptions));
        OnPropertyChanged(nameof(CreateAsRevenue));
        OnPropertyChanged(nameof(CategoryOptions));
        // A supplier is not a customer and an expense category is not a revenue one, so both go by what their boxes say.
        UseTypedCounterparty();
        UseTypedCategory();
    }

    /// <summary>Transaction description (always the raw bank text).</summary>
    public string Description => SourceLine.Description;

    // --- Product (carries the category) ---

    [ObservableProperty] private string? _resolvedProductId;

    /// <summary>Pending new product name (AI-proposed or typed) when no existing product is selected.</summary>
    [ObservableProperty] private string? _newProductName;

    /// <summary>Search text bound TwoWay to the product SearchableDropdown. With nothing picked, it names a product to create.</summary>
    [ObservableProperty] private string? _productSearchText;

    /// <summary>True when this row is creating a new product, which is when its category can be chosen.</summary>
    [ObservableProperty] private bool _isNewProduct;

    /// <summary>The category box. For a picked product it shows that product's category and cannot be changed here.</summary>
    [ObservableProperty] private string? _categorySearchText;

    /// <summary>A picked product brings its own category, so the box is only open for a product still to be created.</summary>
    public bool IsCategoryEditable => ResolvedProductId == null;

    /// <summary>Existing category id for a pending new product, when matched to an existing category.</summary>
    public string? NewProductCategoryId { get; private set; }

    /// <summary>New category name for a pending new product, when none matched.</summary>
    public string? NewProductCategoryName { get; private set; }

    /// <summary>True when the category named in the box does not exist yet and is created on import.</summary>
    public bool IsNewCategory => IsCategoryEditable && !string.IsNullOrWhiteSpace(NewProductCategoryName);

    /// <summary>Set by the parent VM: the categories for a revenue line (true) or an expense line (false).</summary>
    public Func<bool, IEnumerable<Category>>? CategoriesFor { get; set; }

    /// <summary>The categories this line can take, which change with the sign of its amount.</summary>
    public IEnumerable<Category> CategoryOptions => CategoriesFor?.Invoke(CreateAsRevenue) ?? [];

    // True while the row is being filled in by code, when the text a box reports back is not something the user typed.
    private bool _settingFromCode;

    [ObservableProperty] private bool _hasProductError;

    // --- Counterparty ---

    [ObservableProperty] private string? _resolvedCounterpartyId;
    [ObservableProperty] private string? _newCounterpartyName;
    [ObservableProperty] private string? _counterpartySearchText;
    [ObservableProperty] private bool _hasCounterpartyError;

    public bool HasProduct => ResolvedProductId != null || !string.IsNullOrWhiteSpace(NewProductName);
    public bool HasCounterparty => ResolvedCounterpartyId != null || !string.IsNullOrWhiteSpace(NewCounterpartyName);
    public bool IsComplete => IsOwnerMoney ? Amount != 0 : HasProduct && HasCounterparty;

    public string DateFormatted => Date.ToString(Core.Data.DateFormats.Short);

    // --- Apply helpers (called by the parent VM after deterministic / AI resolution) ---

    public void SetExistingProduct(Product product, string? categoryName)
    {
        _settingFromCode = true;
        try
        {
            _resolvedProductObject = product;
            ApplyPickedProduct(product, categoryName);
            ProductSearchText = product.Name;
            OnPropertyChanged(nameof(ResolvedProductObject));
        }
        finally
        {
            _settingFromCode = false;
        }
        RaiseProductStateChanged();
    }

    public void SetNewProduct(string name, string? categoryId, string? newCategoryName, string? categoryDisplay)
    {
        _settingFromCode = true;
        try
        {
            // Null goes to the pickers first, because a picker empties its text when its pick is taken away.
            _resolvedProductObject = null;
            _resolvedCategoryObject = null;
            OnPropertyChanged(nameof(ResolvedProductObject));
            OnPropertyChanged(nameof(ResolvedCategoryObject));
            ResolvedProductId = null;
            IsNewProduct = true;
            NewProductName = name;
            NewProductCategoryId = categoryId;
            NewProductCategoryName = newCategoryName;
            HasProductError = false;
            ProductSearchText = name;
            CategorySearchText = categoryDisplay ?? newCategoryName;
        }
        finally
        {
            _settingFromCode = false;
        }
        RaiseProductStateChanged();
    }

    private void ApplyPickedProduct(Product product, string? categoryName)
    {
        ResolvedProductId = product.Id;
        IsNewProduct = false;
        NewProductName = null;
        NewProductCategoryId = null;
        NewProductCategoryName = null;
        HasProductError = false;
        _resolvedCategoryObject = null;
        OnPropertyChanged(nameof(ResolvedCategoryObject));
        CategorySearchText = categoryName;
    }

    private void RaiseProductStateChanged()
    {
        OnPropertyChanged(nameof(HasProduct));
        OnPropertyChanged(nameof(IsCategoryEditable));
        OnPropertyChanged(nameof(IsNewCategory));
    }

    partial void OnProductSearchTextChanged(string? value) => UseTypedProduct();

    /// <summary>
    /// With nothing picked, the name in the box stands for a product to be found or created by
    /// that name on import, as it does for the supplier and customer boxes.
    /// </summary>
    private void UseTypedProduct()
    {
        if (_settingFromCode)
            return;

        var name = ProductSearchText?.Trim() ?? string.Empty;

        // A pick counts only while the box still shows it.
        if (_resolvedProductObject is { } picked && picked.Name?.Trim() == name)
            return;

        ResolvedProductId = null;
        NewProductName = name.Length == 0 ? null : name;
        IsNewProduct = name.Length > 0;
        if (HasProduct)
            HasProductError = false;
        OnPropertyChanged(nameof(HasProduct));
        OnPropertyChanged(nameof(IsCategoryEditable));
        UseTypedCategory();
    }

    partial void OnCategorySearchTextChanged(string? value) => UseTypedCategory();

    /// <summary>
    /// Reads the category box for a product being created: a category of this line's kind by that
    /// name if there is one, otherwise a new category to create on import.
    /// </summary>
    private void UseTypedCategory()
    {
        if (_settingFromCode)
            return;

        if (!IsCategoryEditable)
        {
            NewProductCategoryId = null;
            NewProductCategoryName = null;
        }
        else
        {
            var name = CategorySearchText?.Trim() ?? string.Empty;
            var options = CategoryOptions;
            // The pick wins while the box still shows it, so two categories with one name stay apart.
            var match = _resolvedCategoryObject is { } picked && NameIs(picked.Name, name) && options.Contains(picked)
                ? picked
                : name.Length == 0 ? null : options.FirstOrDefault(c => NameIs(c.Name, name));

            NewProductCategoryId = match?.Id;
            NewProductCategoryName = match == null && name.Length > 0 ? name : null;
        }

        OnPropertyChanged(nameof(IsNewCategory));
    }

    private static bool NameIs(string? a, string b) => string.Equals(a?.Trim(), b, StringComparison.OrdinalIgnoreCase);

    public void SetExistingSupplier(Supplier supplier)
    {
        _resolvedSupplierObject = supplier;
        ResolvedCounterpartyId = supplier.Id;
        NewCounterpartyName = null;
        CounterpartySearchText = supplier.Name;
        HasCounterpartyError = false;
        OnPropertyChanged(nameof(ResolvedSupplierObject));
        OnPropertyChanged(nameof(HasCounterparty));
    }

    public void SetExistingCustomer(Customer customer)
    {
        _resolvedCustomerObject = customer;
        ResolvedCounterpartyId = customer.Id;
        NewCounterpartyName = null;
        CounterpartySearchText = customer.Name;
        HasCounterpartyError = false;
        OnPropertyChanged(nameof(ResolvedCustomerObject));
        OnPropertyChanged(nameof(HasCounterparty));
    }

    /// <summary>Empties the product, category and supplier or customer, for a line whose direction changed after they were chosen for the other one.</summary>
    public void ClearPicks()
    {
        _settingFromCode = true;
        try
        {
            _resolvedProductObject = null;
            _resolvedCategoryObject = null;
            _resolvedSupplierObject = null;
            _resolvedCustomerObject = null;
            OnPropertyChanged(nameof(ResolvedProductObject));
            OnPropertyChanged(nameof(ResolvedCategoryObject));
            OnPropertyChanged(nameof(ResolvedSupplierObject));
            OnPropertyChanged(nameof(ResolvedCustomerObject));
            ResolvedProductId = null;
            IsNewProduct = false;
            NewProductName = null;
            NewProductCategoryId = null;
            NewProductCategoryName = null;
            ProductSearchText = null;
            CategorySearchText = null;
            ResolvedCounterpartyId = null;
            NewCounterpartyName = null;
            CounterpartySearchText = null;
            TaxCodePicked = false;
        }
        finally
        {
            _settingFromCode = false;
        }
        RaiseProductStateChanged();
        OnPropertyChanged(nameof(HasCounterparty));
    }

    public void SetNewCounterparty(string name)
    {
        // Push null to the pickers first (they clear their text), as SetNewProduct does.
        _resolvedSupplierObject = null;
        _resolvedCustomerObject = null;
        OnPropertyChanged(nameof(ResolvedSupplierObject));
        OnPropertyChanged(nameof(ResolvedCustomerObject));
        ResolvedCounterpartyId = null;
        NewCounterpartyName = name;
        HasCounterpartyError = false;
        OnPropertyChanged(nameof(HasCounterparty));
        CounterpartySearchText = name;
    }

    partial void OnCounterpartySearchTextChanged(string? value) => UseTypedCounterparty();

    /// <summary>
    /// With nothing picked for the kind of row this is, the name in the box stands for a supplier
    /// or customer to be found or created by that name on import, as typing one does on the other
    /// forms.
    /// </summary>
    private void UseTypedCounterparty()
    {
        var name = CounterpartySearchText?.Trim() ?? string.Empty;
        var (pickedId, pickedName) = CreateAsRevenue
            ? (_resolvedCustomerObject?.Id, _resolvedCustomerObject?.Name)
            : (_resolvedSupplierObject?.Id, _resolvedSupplierObject?.Name);

        // A pick counts only while the box still shows it. The two boxes share their text, so
        // one can be typed over through the other without its own pick being cleared.
        if (pickedName?.Trim() != name)
            pickedId = null;

        // A name typed on another row is offered here with no id behind it, so picking it means
        // what typing it means: the import finds or creates that supplier or customer by name.
        if (string.IsNullOrEmpty(pickedId))
            pickedId = null;

        ResolvedCounterpartyId = pickedId;
        NewCounterpartyName = pickedId != null || name.Length == 0 ? null : name;
        if (HasCounterparty)
            HasCounterpartyError = false;
        OnPropertyChanged(nameof(HasCounterparty));
    }

    // --- Tax code ---

    /// <summary>Set by the parent VM: the codes for a money-in line (true) or a money-out line (false).</summary>
    public Func<bool, IEnumerable<TaxCodeOption>>? TaxCodesFor { get; set; }

    /// <summary>The codes this line can take, which change with the sign of its amount.</summary>
    public IEnumerable<TaxCodeOption> TaxCodeOptions => TaxCodesFor?.Invoke(CreateAsRevenue) ?? [];

    /// <summary>The code the line is imported with, its tax worked out from inside the amount.</summary>
    public string? TaxCodeId { get; private set; }

    /// <summary>True once the code was picked here or came from a rule, so a change of product, category or supplier leaves it alone.</summary>
    public bool TaxCodePicked { get; private set; }

    // True while the row shows a code itself, when the box reporting it back is not the user picking it.
    private bool _showingTaxCode;

    private TaxCodeOption? _selectedTaxCode;
    public TaxCodeOption? SelectedTaxCode
    {
        get => _selectedTaxCode;
        set
        {
            // Typing over the box drops its pick but keeps the code, as the sale and purchase windows do.
            if (!SetProperty(ref _selectedTaxCode, value) || _showingTaxCode || value == null)
                return;

            TaxCodeId = value.Id;
            TaxCodePicked = true;
        }
    }

    /// <summary>Shows the code the line's picks give, unless one was picked for it.</summary>
    public void SuggestTaxCode(string? codeId)
    {
        if (!TaxCodePicked)
            ShowTaxCode(codeId);
    }

    /// <summary>Gives the line the code a rule remembers, which then stays when its product or supplier changes.</summary>
    public void PickTaxCode(TaxCodeOption option)
    {
        ShowTaxCode(option.Id);
        TaxCodePicked = true;
    }

    private void ShowTaxCode(string? codeId)
    {
        _showingTaxCode = true;
        try
        {
            TaxCodeId = codeId;
            SelectedTaxCode = codeId == null ? null : TaxCodeOptions.FirstOrDefault(o => o.Id == codeId);
        }
        finally
        {
            _showingTaxCode = false;
        }
    }

    // --- Delegate callbacks — set by BankStatementImportModalViewModel after construction ---

    public Action? OpenCreateCounterparty { get; set; }

    [RelayCommand]
    private void CreateNewCounterparty(string? typedName) => OpenCreateCounterparty?.Invoke();

    // Object-typed wrappers for SearchableDropdown (which binds SelectedItem).

    private Product? _resolvedProductObject;
    public Product? ResolvedProductObject
    {
        get => _resolvedProductObject;
        set
        {
            if (!SetProperty(ref _resolvedProductObject, value) || _settingFromCode)
                return;

            // Null is the box dropping its pick because it was typed over or emptied, so the text takes its place.
            if (value == null)
            {
                UseTypedProduct();
                return;
            }

            _settingFromCode = true;
            try
            {
                ApplyPickedProduct(value, ProductCategoryNameLookup?.Invoke(value));
            }
            finally
            {
                _settingFromCode = false;
            }
            RaiseProductStateChanged();
        }
    }

    /// <summary>Set by the parent VM so the row can show a picked product's category.</summary>
    public Func<Product, string?>? ProductCategoryNameLookup { get; set; }

    private Category? _resolvedCategoryObject;
    public Category? ResolvedCategoryObject
    {
        get => _resolvedCategoryObject;
        set
        {
            if (SetProperty(ref _resolvedCategoryObject, value))
                UseTypedCategory();
        }
    }

    private Supplier? _resolvedSupplierObject;
    public Supplier? ResolvedSupplierObject
    {
        get => _resolvedSupplierObject;
        set
        {
            // Typing over a pick clears it here, and what was typed takes its place.
            if (SetProperty(ref _resolvedSupplierObject, value))
                UseTypedCounterparty();
        }
    }

    private Customer? _resolvedCustomerObject;
    public Customer? ResolvedCustomerObject
    {
        get => _resolvedCustomerObject;
        set
        {
            if (SetProperty(ref _resolvedCustomerObject, value))
                UseTypedCounterparty();
        }
    }
}
