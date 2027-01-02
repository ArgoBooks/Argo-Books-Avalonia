using System.Reflection;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.ViewModels.Dashboard;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the application shell, managing sidebar and header.
/// </summary>
public partial class AppShellViewModel : ViewModelBase
{
    private readonly INavigationService? _navigationService;

    // Lazy modal VM backing fields
    private CustomerModalsViewModel? _customerModalsViewModel;
    private ProductModalsViewModel? _productModalsViewModel;
    private CategoryModalsViewModel? _categoryModalsViewModel;
    private SupplierModalsViewModel? _supplierModalsViewModel;
    private RentalInventoryModalsViewModel? _rentalInventoryModalsViewModel;
    private RentalAvailabilityModalViewModel? _rentalAvailabilityModalViewModel;
    private RentalRecordsModalsViewModel? _rentalRecordsModalsViewModel;
    private PaymentModalsViewModel? _paymentModalsViewModel;
    private InvoiceModalsViewModel? _invoiceModalsViewModel;
    private QuotesModalsViewModel? _quotesModalsViewModel;
    private RefundModalsViewModel? _refundModalsViewModel;
    private GstNoteModalViewModel? _gstNoteModalViewModel;
    private EInvoiceDetailsModalViewModel? _eInvoiceDetailsModalViewModel;
    private DianResolutionModalViewModel? _dianResolutionModalViewModel;
    private EInvoiceCorrectionModalViewModel? _eInvoiceCorrectionModalViewModel;
    private InvoiceTemplateDesignerViewModel? _invoiceTemplateDesignerViewModel;
    private ExpenseModalsViewModel? _expenseModalsViewModel;
    private RevenueModalsViewModel? _revenueModalsViewModel;
    private StockLevelsModalsViewModel? _stockLevelsModalsViewModel;
    private LocationsModalsViewModel? _locationsModalsViewModel;
    private AssetModalsViewModel? _assetModalsViewModel;
    private OwnerMoneyModalsViewModel? _ownerMoneyModalsViewModel;
    private LoanModalsViewModel? _loanModalsViewModel;
    private MileageModalsViewModel? _mileageModalsViewModel;
    private CarModalsViewModel? _carModalsViewModel;
    private MileagePayBackViewModel? _mileagePayBackViewModel;
    private SalesTaxModalsViewModel? _salesTaxModalsViewModel;
    private PayrollModalsViewModel? _payrollModalsViewModel;
    private UsEmployeeModalViewModel? _usEmployeeModalViewModel;
    private IndiaEmployeeModalViewModel? _indiaEmployeeModalViewModel;
    private IndiaPayrollSetupModalViewModel? _indiaPayrollSetupModalViewModel;
    private IndiaSalaryComponentsModalViewModel? _indiaSalaryComponentsModalViewModel;
    private IndiaPayRunModalViewModel? _indiaPayRunModalViewModel;
    private IndiaPayrollFilingsModalViewModel? _indiaPayrollFilingsModalViewModel;
    private IndiaRemittanceModalViewModel? _indiaRemittanceModalViewModel;
    private IndiaFinalSettlementModalViewModel? _indiaFinalSettlementModalViewModel;
    private IndiaBonusGratuityModalViewModel? _indiaBonusGratuityModalViewModel;
    private ZaPayrollHubViewModel? _zaPayrollHub;
    private SgPayrollHubViewModel? _sgPayrollHub;
    private IePayrollHubViewModel? _iePayrollHub;
    private CoPayrollHubViewModel? _coPayrollHub;
    private FranchiseHubViewModel? _franchiseHub;
    private NonprofitHubViewModel? _nonprofitHub;
    private UsPayrollSetupModalViewModel? _usPayrollSetupModalViewModel;
    private UsRemittanceModalViewModel? _usRemittanceModalViewModel;
    private UsYearEndModalViewModel? _usYearEndModalViewModel;
    private PayRunModalsViewModel? _payRunModalsViewModel;
    private YearEndModalViewModel? _yearEndModalViewModel;
    private ContractorSlipsModalViewModel? _contractorSlipsModalViewModel;
    private TaxSummaryModalViewModel? _taxSummaryModalViewModel;
    private IndiaTaxSummaryModalViewModel? _indiaTaxSummaryModalViewModel;
    private SupplierTdsModalViewModel? _supplierTdsModalViewModel;
    private DueDatesModalViewModel? _dueDatesModalViewModel;
    private DocumentNumbersModalViewModel? _documentNumbersModalViewModel;
    private EwayBillsModalViewModel? _ewayBillsModalViewModel;
    private GstFileModalViewModel? _gstFileModalViewModel;
    private NilReturnSmsModalViewModel? _nilReturnSmsModalViewModel;
    private ImportGstr2bModalViewModel? _importGstr2bModalViewModel;
    private CompositionReturnModalViewModel? _compositionReturnModalViewModel;
    private Gstr1ModalViewModel? _gstr1ModalViewModel;
    private Gstr1ChangesModalViewModel? _gstr1ChangesModalViewModel;
    private Gstr3bModalViewModel? _gstr3bModalViewModel;
    private SpainReturnModalViewModel? _spainReturnModalViewModel;
    private VerifactuRecordsModalViewModel? _verifactuRecordsModalViewModel;
    private VerifactuDeclarationModalViewModel? _verifactuDeclarationModalViewModel;
    private Gstr9ModalViewModel? _gstr9ModalViewModel;
    private ShareOnWhatsAppViewModel? _shareOnWhatsAppViewModel;
    private ReferFriendModalViewModel? _referFriendModalViewModel;
    private SendToAccountantModalViewModel? _sendToAccountantModalViewModel;
    private GifiExportModalViewModel? _gifiExportModalViewModel;
    private DatevExportModalViewModel? _datevExportModalViewModel;
    private DominioExportModalViewModel? _dominioExportModalViewModel;
    private SimplesDasModalViewModel? _simplesDasModalViewModel;
    private PohodaExportModalViewModel? _pohodaExportModalViewModel;
    private CzechFlatTaxModalViewModel? _czechFlatTaxModalViewModel;
    private StockAdjustmentsModalsViewModel? _stockAdjustmentsModalsViewModel;
    private BankMatchingModalsViewModel? _bankMatchingModalsViewModel;
    private BankStatementImportModalViewModel? _bankStatementImportModalViewModel;
    private PurchaseOrdersModalsViewModel? _purchaseOrdersModalsViewModel;
    private ReceiptsModalsViewModel? _receiptsModalsViewModel;
    private LostDamagedModalsViewModel? _lostDamagedModalsViewModel;
    private ReturnsModalsViewModel? _returnsModalsViewModel;
    private ReportModalsViewModel? _reportModalsViewModel;

    /// <summary>
    /// Raised when any modal ViewModel saves or deletes data (for unsaved-changes tracking).
    /// </summary>
    internal event EventHandler? UnsavedChangesMade;

    private void RaiseUnsavedChanges(object? sender, EventArgs e) =>
        UnsavedChangesMade?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Raised when the user requests to open a file for scanning via quick action.
    /// The view should handle this by opening a file picker.
    /// </summary>
    public event EventHandler? OpenFileScanRequested;

    /// <summary>
    /// Raised when the user requests to edit the company via quick action.
    /// </summary>
    public event EventHandler? EditCompanyRequested;

    /// <summary>
    /// Raised when the user requests to restart the tutorial from the Help panel.
    /// </summary>
    public event EventHandler? RestartTutorialRequested;

    #region ViewModels

    public SidebarViewModel SidebarViewModel { get; }

    public HeaderViewModel HeaderViewModel { get; }

    public QuickActionsViewModel QuickActionsViewModel { get; }

    public NotificationPanelViewModel NotificationPanelViewModel { get; }

    public FileMenuPanelViewModel FileMenuPanelViewModel { get; }

    public HelpPanelViewModel HelpPanelViewModel { get; }

    public UpgradeModalViewModel UpgradeModalViewModel { get; }

    /// <summary>
    /// Gets the create company wizard view model.
    /// </summary>
    public CreateCompanyViewModel CreateCompanyViewModel { get; }

    public CompanySwitcherPanelViewModel CompanySwitcherPanelViewModel { get; }

    public SettingsModalViewModel SettingsModalViewModel { get; }

    public CheckForUpdateModalViewModel CheckForUpdateModalViewModel { get; }

    public PredictionInfoModalViewModel PredictionInfoModalViewModel { get; }

    public PastPredictionsModalViewModel PastPredictionsModalViewModel { get; }

    public ImportModalViewModel ImportModalViewModel { get; }

    public QuickBooksImportModalViewModel QuickBooksImportModalViewModel { get; }

    public BooksImportModalViewModel BooksImportModalViewModel { get; }

    public BooksImportSummaryViewModel BooksImportSummaryViewModel { get; }

    public ImportFilePromptModalViewModel ImportFilePromptModalViewModel { get; }

    public UpdateEmailModalViewModel UpdateEmailModalViewModel { get; }

    public ImportValidationDialogViewModel ImportValidationDialogViewModel { get; }

    public ImportResultDialogViewModel ImportResultDialogViewModel { get; }

    public LedgerImportPreviewModalViewModel LedgerImportPreviewModalViewModel { get; } = new();

    public ImportMappingDialogViewModel ImportMappingDialogViewModel { get; }

    /// <summary>
    /// Gets the currency-ambiguity resolution dialog view model (shown during import when an
    /// ambiguous currency symbol like "$" is found in the amount cells).
    /// </summary>
    public CurrencyAmbiguityDialogViewModel CurrencyAmbiguityDialogViewModel { get; }

    /// <summary>
    /// Gets the rate-unavailable dialog view model (shown during import when the exact-date
    /// exchange rates cannot be fetched, offering connect-and-retry).
    /// </summary>
    public RateUnavailableDialogViewModel RateUnavailableDialogViewModel { get; }

    public ExportAsModalViewModel ExportAsModalViewModel { get; }

    public PasswordPromptModalViewModel PasswordPromptModalViewModel { get; }

    public EditCompanyModalViewModel EditCompanyModalViewModel { get; }

    public CustomerModalsViewModel CustomerModalsViewModel
    {
        get
        {
            if (_customerModalsViewModel == null)
            {
                _customerModalsViewModel = new CustomerModalsViewModel();
                _customerModalsViewModel.CustomerSaved += RaiseUnsavedChanges;
                _customerModalsViewModel.CustomerDeleted += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _customerModalsViewModel;
        }
    }

    public ProductModalsViewModel ProductModalsViewModel
    {
        get
        {
            if (_productModalsViewModel == null)
            {
                _productModalsViewModel = new ProductModalsViewModel();
                _productModalsViewModel.ProductSaved += RaiseUnsavedChanges;
                _productModalsViewModel.ProductDeleted += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _productModalsViewModel;
        }
    }

    private RecurringScheduleEditorViewModel? _recurringScheduleEditorViewModel;

    public RecurringScheduleEditorViewModel RecurringScheduleEditorViewModel
    {
        get
        {
            if (_recurringScheduleEditorViewModel == null)
            {
                _recurringScheduleEditorViewModel = new RecurringScheduleEditorViewModel();
                _recurringScheduleEditorViewModel.Saved += () => RaiseUnsavedChanges(this, EventArgs.Empty);
                OnPropertyChanged();
            }

            return _recurringScheduleEditorViewModel;
        }
    }

    public CategoryModalsViewModel CategoryModalsViewModel
    {
        get
        {
            if (_categoryModalsViewModel == null)
            {
                _categoryModalsViewModel = new CategoryModalsViewModel();
                _categoryModalsViewModel.CategorySaved += RaiseUnsavedChanges;
                _categoryModalsViewModel.CategoryDeleted += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _categoryModalsViewModel;
        }
    }

    public SupplierModalsViewModel SupplierModalsViewModel
    {
        get
        {
            if (_supplierModalsViewModel == null)
            {
                _supplierModalsViewModel = new SupplierModalsViewModel();
                _supplierModalsViewModel.SupplierSaved += RaiseUnsavedChanges;
                _supplierModalsViewModel.SupplierDeleted += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _supplierModalsViewModel;
        }
    }

    public RentalInventoryModalsViewModel RentalInventoryModalsViewModel
    {
        get
        {
            if (_rentalInventoryModalsViewModel == null)
            {
                _rentalInventoryModalsViewModel = new RentalInventoryModalsViewModel();
                _rentalInventoryModalsViewModel.ItemSaved += RaiseUnsavedChanges;
                _rentalInventoryModalsViewModel.ItemDeleted += RaiseUnsavedChanges;
                _rentalInventoryModalsViewModel.RentalCreated += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _rentalInventoryModalsViewModel;
        }
    }

    /// <summary>
    /// Gets the rental availability modal view model (per-item calendar).
    /// </summary>
    public RentalAvailabilityModalViewModel RentalAvailabilityModalViewModel
    {
        get
        {
            if (_rentalAvailabilityModalViewModel == null)
            {
                _rentalAvailabilityModalViewModel = new RentalAvailabilityModalViewModel();
                OnPropertyChanged();
            }
            return _rentalAvailabilityModalViewModel;
        }
    }

    public RentalRecordsModalsViewModel RentalRecordsModalsViewModel
    {
        get
        {
            if (_rentalRecordsModalsViewModel == null)
            {
                _rentalRecordsModalsViewModel = new RentalRecordsModalsViewModel();
                _rentalRecordsModalsViewModel.RecordSaved += RaiseUnsavedChanges;
                _rentalRecordsModalsViewModel.RecordDeleted += RaiseUnsavedChanges;
                _rentalRecordsModalsViewModel.RecordReturned += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _rentalRecordsModalsViewModel;
        }
    }

    public PaymentModalsViewModel PaymentModalsViewModel
    {
        get
        {
            if (_paymentModalsViewModel == null)
            {
                _paymentModalsViewModel = new PaymentModalsViewModel();
                _paymentModalsViewModel.PaymentSaved += RaiseUnsavedChanges;
                _paymentModalsViewModel.PaymentDeleted += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _paymentModalsViewModel;
        }
    }

    /// <summary>
    /// Coordinates the three refund-feature modals (refund, email-verify, email-change).
    /// Bound to the &lt;modals:RefundModals&gt; UserControl in AppShell.axaml.
    /// </summary>
    public RefundModalsViewModel RefundModalsViewModel
    {
        get
        {
            if (_refundModalsViewModel == null)
            {
                _refundModalsViewModel = new RefundModalsViewModel();
                OnPropertyChanged();
            }
            return _refundModalsViewModel;
        }
    }

    /// <summary>The credit and debit note editor, opened from the Invoices page.</summary>
    public GstNoteModalViewModel GstNoteModalViewModel
    {
        get
        {
            if (_gstNoteModalViewModel == null)
            {
                _gstNoteModalViewModel = new GstNoteModalViewModel();
                OnPropertyChanged();
            }
            return _gstNoteModalViewModel;
        }
    }

    /// <summary>A DIAN numbering resolution, opened from Settings, E-invoicing.</summary>
    public DianResolutionModalViewModel DianResolutionModalViewModel
    {
        get
        {
            if (_dianResolutionModalViewModel == null)
            {
                _dianResolutionModalViewModel = new DianResolutionModalViewModel();
                OnPropertyChanged();
            }
            return _dianResolutionModalViewModel;
        }
    }

    /// <summary>What the tax system said about an e-invoice, opened from the Invoices page.</summary>
    public EInvoiceDetailsModalViewModel EInvoiceDetailsModalViewModel
    {
        get
        {
            if (_eInvoiceDetailsModalViewModel == null)
            {
                _eInvoiceDetailsModalViewModel = new EInvoiceDetailsModalViewModel();
                OnPropertyChanged();
            }
            return _eInvoiceDetailsModalViewModel;
        }
    }

    /// <summary>The corrective window for an invoice the tax system holds.</summary>
    public EInvoiceCorrectionModalViewModel EInvoiceCorrectionModalViewModel
    {
        get
        {
            if (_eInvoiceCorrectionModalViewModel == null)
            {
                var window = new EInvoiceCorrectionModalViewModel();
                _eInvoiceCorrectionModalViewModel = window;
                App.OpenEInvoiceCorrection = invoice => window.Open(invoice);
                OnPropertyChanged();
            }
            return _eInvoiceCorrectionModalViewModel;
        }
    }

    public InvoiceModalsViewModel InvoiceModalsViewModel
    {
        get
        {
            if (_invoiceModalsViewModel == null)
            {
                _invoiceModalsViewModel = new InvoiceModalsViewModel();
                _invoiceModalsViewModel.InvoiceDeleted += RaiseUnsavedChanges;
                _invoiceModalsViewModel.HasPremium = SidebarViewModel.HasPremium;
                OnPropertyChanged();
            }
            return _invoiceModalsViewModel;
        }
    }

    public QuotesModalsViewModel QuotesModalsViewModel
    {
        get
        {
            if (_quotesModalsViewModel == null)
            {
                _quotesModalsViewModel = new QuotesModalsViewModel();
                _quotesModalsViewModel.QuoteSaved += RaiseUnsavedChanges;
                _quotesModalsViewModel.QuoteDeleted += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _quotesModalsViewModel;
        }
    }

    /// <summary>
    /// Gets the invoice template designer modal view model.
    /// </summary>
    public InvoiceTemplateDesignerViewModel InvoiceTemplateDesignerViewModel
    {
        get
        {
            if (_invoiceTemplateDesignerViewModel == null)
            {
                _invoiceTemplateDesignerViewModel = new InvoiceTemplateDesignerViewModel();
                _invoiceTemplateDesignerViewModel.TemplateSaved += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _invoiceTemplateDesignerViewModel;
        }
    }

    public ExpenseModalsViewModel ExpenseModalsViewModel
    {
        get
        {
            if (_expenseModalsViewModel == null)
            {
                _expenseModalsViewModel = new ExpenseModalsViewModel();
                _expenseModalsViewModel.ExpenseSaved += RaiseUnsavedChanges;
                _expenseModalsViewModel.ExpenseDeleted += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _expenseModalsViewModel;
        }
    }

    public RevenueModalsViewModel RevenueModalsViewModel
    {
        get
        {
            if (_revenueModalsViewModel == null)
            {
                _revenueModalsViewModel = new RevenueModalsViewModel();
                _revenueModalsViewModel.RevenueSaved += RaiseUnsavedChanges;
                _revenueModalsViewModel.RevenueDeleted += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _revenueModalsViewModel;
        }
    }

    public StockLevelsModalsViewModel StockLevelsModalsViewModel
    {
        get
        {
            if (_stockLevelsModalsViewModel == null)
            {
                _stockLevelsModalsViewModel = new StockLevelsModalsViewModel();
                OnPropertyChanged();
            }
            return _stockLevelsModalsViewModel;
        }
    }

    public LocationsModalsViewModel LocationsModalsViewModel
    {
        get
        {
            if (_locationsModalsViewModel == null)
            {
                _locationsModalsViewModel = new LocationsModalsViewModel();
                OnPropertyChanged();
            }
            return _locationsModalsViewModel;
        }
    }

    public AssetModalsViewModel AssetModalsViewModel
    {
        get
        {
            if (_assetModalsViewModel == null)
            {
                _assetModalsViewModel = new AssetModalsViewModel();
                OnPropertyChanged();
            }
            return _assetModalsViewModel;
        }
    }

    public OwnerMoneyModalsViewModel OwnerMoneyModalsViewModel
    {
        get
        {
            if (_ownerMoneyModalsViewModel == null)
            {
                _ownerMoneyModalsViewModel = new OwnerMoneyModalsViewModel();
                _ownerMoneyModalsViewModel.EntriesChanged += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _ownerMoneyModalsViewModel;
        }
    }

    public LoanModalsViewModel LoanModalsViewModel
    {
        get
        {
            if (_loanModalsViewModel == null)
            {
                _loanModalsViewModel = new LoanModalsViewModel();
                _loanModalsViewModel.LoansChanged += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _loanModalsViewModel;
        }
    }

    public MileageModalsViewModel MileageModalsViewModel
    {
        get
        {
            if (_mileageModalsViewModel == null)
            {
                _mileageModalsViewModel = new MileageModalsViewModel();
                _mileageModalsViewModel.TripsChanged += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _mileageModalsViewModel;
        }
    }

    public CarModalsViewModel CarModalsViewModel
    {
        get
        {
            if (_carModalsViewModel == null)
            {
                _carModalsViewModel = new CarModalsViewModel();
                _carModalsViewModel.CarsChanged += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _carModalsViewModel;
        }
    }

    public MileagePayBackViewModel MileagePayBackViewModel
    {
        get
        {
            if (_mileagePayBackViewModel == null)
            {
                _mileagePayBackViewModel = new MileagePayBackViewModel();
                _mileagePayBackViewModel.PaymentsChanged += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _mileagePayBackViewModel;
        }
    }

    public SalesTaxModalsViewModel SalesTaxModalsViewModel
    {
        get
        {
            if (_salesTaxModalsViewModel == null)
            {
                _salesTaxModalsViewModel = new SalesTaxModalsViewModel();
                DueDatesModalViewModel.RegisterOpener(PhBirDueDates.Opens, _salesTaxModalsViewModel.Bir.OpenFor);
                OnPropertyChanged();
            }
            return _salesTaxModalsViewModel;
        }
    }

    public PayrollModalsViewModel PayrollModalsViewModel
    {
        get
        {
            if (_payrollModalsViewModel == null)
            {
                _payrollModalsViewModel = new PayrollModalsViewModel();
                OnPropertyChanged();
            }
            return _payrollModalsViewModel;
        }
    }

    public UsPayrollSetupModalViewModel UsPayrollSetupModalViewModel
    {
        get
        {
            if (_usPayrollSetupModalViewModel == null)
            {
                _usPayrollSetupModalViewModel = new UsPayrollSetupModalViewModel();
                OnPropertyChanged();
            }
            return _usPayrollSetupModalViewModel;
        }
    }

    public UsRemittanceModalViewModel UsRemittanceModalViewModel
    {
        get
        {
            if (_usRemittanceModalViewModel == null)
            {
                _usRemittanceModalViewModel = new UsRemittanceModalViewModel();
                OnPropertyChanged();
            }
            return _usRemittanceModalViewModel;
        }
    }

    public UsYearEndModalViewModel UsYearEndModalViewModel
    {
        get
        {
            if (_usYearEndModalViewModel == null)
            {
                _usYearEndModalViewModel = new UsYearEndModalViewModel();
                OnPropertyChanged();
            }
            return _usYearEndModalViewModel;
        }
    }

    public UsEmployeeModalViewModel UsEmployeeModalViewModel
    {
        get
        {
            if (_usEmployeeModalViewModel == null)
            {
                _usEmployeeModalViewModel = new UsEmployeeModalViewModel();
                OnPropertyChanged();
            }
            return _usEmployeeModalViewModel;
        }
    }

    public IndiaEmployeeModalViewModel IndiaEmployeeModalViewModel
    {
        get
        {
            if (_indiaEmployeeModalViewModel == null)
            {
                _indiaEmployeeModalViewModel = new IndiaEmployeeModalViewModel();
                OnPropertyChanged();
            }
            return _indiaEmployeeModalViewModel;
        }
    }

    public IndiaPayrollSetupModalViewModel IndiaPayrollSetupModalViewModel
    {
        get
        {
            if (_indiaPayrollSetupModalViewModel == null)
            {
                _indiaPayrollSetupModalViewModel = new IndiaPayrollSetupModalViewModel();
                DueDatesModalViewModel.RegisterOpener(IndiaBusinessProfessionalTaxDueDates.Opens, _ => _indiaPayrollSetupModalViewModel.Open());
                OnPropertyChanged();
            }
            return _indiaPayrollSetupModalViewModel;
        }
    }

    public IndiaSalaryComponentsModalViewModel IndiaSalaryComponentsModalViewModel
    {
        get
        {
            if (_indiaSalaryComponentsModalViewModel == null)
            {
                _indiaSalaryComponentsModalViewModel = new IndiaSalaryComponentsModalViewModel();
                OnPropertyChanged();
            }
            return _indiaSalaryComponentsModalViewModel;
        }
    }

    public IndiaPayRunModalViewModel IndiaPayRunModalViewModel
    {
        get
        {
            if (_indiaPayRunModalViewModel == null)
            {
                _indiaPayRunModalViewModel = new IndiaPayRunModalViewModel();
                IndiaEmployeeModalViewModel.EmployeeSaved += (_, _) => _indiaPayRunModalViewModel.EmployeeChanged();
                OnPropertyChanged();
            }
            return _indiaPayRunModalViewModel;
        }
    }

    public IndiaPayrollFilingsModalViewModel IndiaPayrollFilingsModalViewModel
    {
        get
        {
            if (_indiaPayrollFilingsModalViewModel == null)
            {
                _indiaPayrollFilingsModalViewModel = new IndiaPayrollFilingsModalViewModel();
                DueDatesModalViewModel.RegisterOpener(IndiaPayrollDueDates.FilingsOpens, row =>
                    _indiaPayrollFilingsModalViewModel.Open(row.Id.StartsWith(IndiaPayrollDueDates.Form138Prefix, StringComparison.Ordinal) ? 1 : 2));
                OnPropertyChanged();
            }
            return _indiaPayrollFilingsModalViewModel;
        }
    }

    public IndiaRemittanceModalViewModel IndiaRemittanceModalViewModel
    {
        get
        {
            if (_indiaRemittanceModalViewModel == null)
            {
                _indiaRemittanceModalViewModel = new IndiaRemittanceModalViewModel();
                DueDatesModalViewModel.RegisterOpener(IndiaPayrollDueDates.Opens, _indiaRemittanceModalViewModel.OpenFor);
                OnPropertyChanged();
            }
            return _indiaRemittanceModalViewModel;
        }
    }

    public IndiaFinalSettlementModalViewModel IndiaFinalSettlementModalViewModel
    {
        get
        {
            if (_indiaFinalSettlementModalViewModel == null)
            {
                _indiaFinalSettlementModalViewModel = new IndiaFinalSettlementModalViewModel();
                OnPropertyChanged();
            }
            return _indiaFinalSettlementModalViewModel;
        }
    }

    public IndiaBonusGratuityModalViewModel IndiaBonusGratuityModalViewModel
    {
        get
        {
            if (_indiaBonusGratuityModalViewModel == null)
            {
                _indiaBonusGratuityModalViewModel = new IndiaBonusGratuityModalViewModel();
                OnPropertyChanged();
            }
            return _indiaBonusGratuityModalViewModel;
        }
    }

    public ZaPayrollHubViewModel ZaPayrollHub
    {
        get
        {
            if (_zaPayrollHub == null)
            {
                _zaPayrollHub = new ZaPayrollHubViewModel();
                OnPropertyChanged();
            }
            return _zaPayrollHub;
        }
    }

    public SgPayrollHubViewModel SgPayrollHub
    {
        get
        {
            if (_sgPayrollHub == null)
            {
                _sgPayrollHub = new SgPayrollHubViewModel();
                OnPropertyChanged();
            }
            return _sgPayrollHub;
        }
    }

    public CoPayrollHubViewModel CoPayrollHub
    {
        get
        {
            if (_coPayrollHub == null)
            {
                _coPayrollHub = new CoPayrollHubViewModel();
                OnPropertyChanged();
            }
            return _coPayrollHub;
        }
    }

    public FranchiseHubViewModel FranchiseHub
    {
        get
        {
            if (_franchiseHub == null)
            {
                _franchiseHub = new FranchiseHubViewModel();
                _franchiseHub.Changed += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _franchiseHub;
        }
    }

    public NonprofitHubViewModel NonprofitHub
    {
        get
        {
            if (_nonprofitHub == null)
            {
                _nonprofitHub = new NonprofitHubViewModel();
                _nonprofitHub.Changed += RaiseUnsavedChanges;
                OnPropertyChanged();
            }
            return _nonprofitHub;
        }
    }

    public IePayrollHubViewModel IePayrollHub
    {
        get
        {
            if (_iePayrollHub == null)
            {
                _iePayrollHub = new IePayrollHubViewModel();
                OnPropertyChanged();
            }
            return _iePayrollHub;
        }
    }

    /// <summary>
    /// Gets the pay run modal view model.
    /// </summary>
    public PayRunModalsViewModel PayRunModalsViewModel
    {
        get
        {
            if (_payRunModalsViewModel == null)
            {
                _payRunModalsViewModel = new PayRunModalsViewModel();
                OnPropertyChanged();
            }
            return _payRunModalsViewModel;
        }
    }

    public YearEndModalViewModel YearEndModalViewModel
    {
        get
        {
            if (_yearEndModalViewModel == null)
            {
                _yearEndModalViewModel = new YearEndModalViewModel();
                OnPropertyChanged();
            }
            return _yearEndModalViewModel;
        }
    }

    public ContractorSlipsModalViewModel ContractorSlipsModalViewModel
    {
        get
        {
            if (_contractorSlipsModalViewModel == null)
            {
                _contractorSlipsModalViewModel = new ContractorSlipsModalViewModel();
                OnPropertyChanged();
            }
            return _contractorSlipsModalViewModel;
        }
    }

    public TaxSummaryModalViewModel TaxSummaryModalViewModel
    {
        get
        {
            if (_taxSummaryModalViewModel == null)
            {
                _taxSummaryModalViewModel = new TaxSummaryModalViewModel();
                OnPropertyChanged();
            }
            return _taxSummaryModalViewModel;
        }
    }

    public IndiaTaxSummaryModalViewModel IndiaTaxSummaryModalViewModel
    {
        get
        {
            if (_indiaTaxSummaryModalViewModel == null)
            {
                _indiaTaxSummaryModalViewModel = new IndiaTaxSummaryModalViewModel();
                DueDatesModalViewModel.RegisterOpener(AdvanceTaxDueDates.Opens, _ => _indiaTaxSummaryModalViewModel.OpenAdvanceTax());
                OnPropertyChanged();
            }
            return _indiaTaxSummaryModalViewModel;
        }
    }

    public SupplierTdsModalViewModel SupplierTdsModalViewModel
    {
        get
        {
            if (_supplierTdsModalViewModel == null)
            {
                _supplierTdsModalViewModel = new SupplierTdsModalViewModel();
                DueDatesModalViewModel.RegisterOpener(SupplierTdsDueDates.Opens, _supplierTdsModalViewModel.OpenFor);
                OnPropertyChanged();
            }
            return _supplierTdsModalViewModel;
        }
    }

    public DueDatesModalViewModel DueDatesModalViewModel
    {
        get
        {
            if (_dueDatesModalViewModel == null)
            {
                _dueDatesModalViewModel = new DueDatesModalViewModel();
                OnPropertyChanged();
            }
            return _dueDatesModalViewModel;
        }
    }

    public DocumentNumbersModalViewModel DocumentNumbersModalViewModel
    {
        get
        {
            if (_documentNumbersModalViewModel == null)
            {
                _documentNumbersModalViewModel = new DocumentNumbersModalViewModel();
                OnPropertyChanged();
            }
            return _documentNumbersModalViewModel;
        }
    }

    public EwayBillsModalViewModel EwayBillsModalViewModel
    {
        get
        {
            if (_ewayBillsModalViewModel == null)
            {
                _ewayBillsModalViewModel = new EwayBillsModalViewModel(hasPremium: () => SidebarViewModel.HasTrialFeatures);
                OnPropertyChanged();
            }
            return _ewayBillsModalViewModel;
        }
    }

    public GstFileModalViewModel GstFileModalViewModel
    {
        get
        {
            if (_gstFileModalViewModel == null)
            {
                _gstFileModalViewModel = new GstFileModalViewModel();
                OnPropertyChanged();
            }
            return _gstFileModalViewModel;
        }
    }

    public NilReturnSmsModalViewModel NilReturnSmsModalViewModel
    {
        get
        {
            if (_nilReturnSmsModalViewModel == null)
            {
                _nilReturnSmsModalViewModel = new NilReturnSmsModalViewModel();
                OnPropertyChanged();
            }
            return _nilReturnSmsModalViewModel;
        }
    }

    public ImportGstr2bModalViewModel ImportGstr2bModalViewModel
    {
        get
        {
            if (_importGstr2bModalViewModel == null)
            {
                _importGstr2bModalViewModel = new ImportGstr2bModalViewModel();
                OnPropertyChanged();
            }
            return _importGstr2bModalViewModel;
        }
    }

    public CompositionReturnModalViewModel CompositionReturnModalViewModel
    {
        get
        {
            if (_compositionReturnModalViewModel == null)
            {
                _compositionReturnModalViewModel = new CompositionReturnModalViewModel();
                OnPropertyChanged();
            }
            return _compositionReturnModalViewModel;
        }
    }

    public Gstr1ModalViewModel Gstr1ModalViewModel
    {
        get
        {
            if (_gstr1ModalViewModel == null)
            {
                _gstr1ModalViewModel = new Gstr1ModalViewModel();
                OnPropertyChanged();
            }
            return _gstr1ModalViewModel;
        }
    }

    public Gstr1ChangesModalViewModel Gstr1ChangesModalViewModel
    {
        get
        {
            if (_gstr1ChangesModalViewModel == null)
            {
                _gstr1ChangesModalViewModel = new Gstr1ChangesModalViewModel();
                OnPropertyChanged();
            }
            return _gstr1ChangesModalViewModel;
        }
    }

    public Gstr3bModalViewModel Gstr3bModalViewModel
    {
        get
        {
            if (_gstr3bModalViewModel == null)
            {
                _gstr3bModalViewModel = new Gstr3bModalViewModel();
                OnPropertyChanged();
            }
            return _gstr3bModalViewModel;
        }
    }

    public SpainReturnModalViewModel SpainReturnModalViewModel
    {
        get
        {
            if (_spainReturnModalViewModel == null)
            {
                _spainReturnModalViewModel = new SpainReturnModalViewModel();
                OnPropertyChanged();
            }
            return _spainReturnModalViewModel;
        }
    }

    public VerifactuRecordsModalViewModel VerifactuRecordsModalViewModel
    {
        get
        {
            if (_verifactuRecordsModalViewModel == null)
            {
                _verifactuRecordsModalViewModel = new VerifactuRecordsModalViewModel();
                OnPropertyChanged();
            }
            return _verifactuRecordsModalViewModel;
        }
    }

    public VerifactuDeclarationModalViewModel VerifactuDeclarationModalViewModel
    {
        get
        {
            if (_verifactuDeclarationModalViewModel == null)
            {
                _verifactuDeclarationModalViewModel = new VerifactuDeclarationModalViewModel();
                OnPropertyChanged();
            }
            return _verifactuDeclarationModalViewModel;
        }
    }

    public Gstr9ModalViewModel Gstr9ModalViewModel
    {
        get
        {
            if (_gstr9ModalViewModel == null)
            {
                _gstr9ModalViewModel = new Gstr9ModalViewModel();
                OnPropertyChanged();
            }
            return _gstr9ModalViewModel;
        }
    }

    public ShareOnWhatsAppViewModel ShareOnWhatsAppViewModel
    {
        get
        {
            if (_shareOnWhatsAppViewModel == null)
            {
                _shareOnWhatsAppViewModel = new ShareOnWhatsAppViewModel();
                OnPropertyChanged();
            }
            return _shareOnWhatsAppViewModel;
        }
    }

    public ReferFriendModalViewModel ReferFriendModalViewModel
    {
        get
        {
            if (_referFriendModalViewModel == null)
            {
                _referFriendModalViewModel = new ReferFriendModalViewModel();
                OnPropertyChanged();
            }
            return _referFriendModalViewModel;
        }
    }

    public SendToAccountantModalViewModel SendToAccountantModalViewModel
    {
        get
        {
            if (_sendToAccountantModalViewModel == null)
            {
                _sendToAccountantModalViewModel = new SendToAccountantModalViewModel();
                OnPropertyChanged();
            }
            return _sendToAccountantModalViewModel;
        }
    }

    public GifiExportModalViewModel GifiExportModalViewModel
    {
        get
        {
            if (_gifiExportModalViewModel == null)
            {
                _gifiExportModalViewModel = new GifiExportModalViewModel();
                OnPropertyChanged();
            }
            return _gifiExportModalViewModel;
        }
    }

    public DominioExportModalViewModel DominioExportModalViewModel
    {
        get
        {
            if (_dominioExportModalViewModel == null)
            {
                _dominioExportModalViewModel = new DominioExportModalViewModel();
                OnPropertyChanged();
            }
            return _dominioExportModalViewModel;
        }
    }

    public SimplesDasModalViewModel SimplesDasModalViewModel
    {
        get
        {
            if (_simplesDasModalViewModel == null)
            {
                _simplesDasModalViewModel = new SimplesDasModalViewModel();
                OnPropertyChanged();
            }
            return _simplesDasModalViewModel;
        }
    }

    public DatevExportModalViewModel DatevExportModalViewModel
    {
        get
        {
            if (_datevExportModalViewModel == null)
            {
                _datevExportModalViewModel = new DatevExportModalViewModel();
                OnPropertyChanged();
            }
            return _datevExportModalViewModel;
        }
    }

    public PohodaExportModalViewModel PohodaExportModalViewModel
    {
        get
        {
            if (_pohodaExportModalViewModel == null)
            {
                _pohodaExportModalViewModel = new PohodaExportModalViewModel();
                OnPropertyChanged();
            }
            return _pohodaExportModalViewModel;
        }
    }

    public CzechFlatTaxModalViewModel CzechFlatTaxModalViewModel
    {
        get
        {
            if (_czechFlatTaxModalViewModel == null)
            {
                _czechFlatTaxModalViewModel = new CzechFlatTaxModalViewModel();
                DueDatesModalViewModel.RegisterOpener(CzechFlatTaxDueDates.Opens, _czechFlatTaxModalViewModel.OpenFor);
                OnPropertyChanged();
            }
            return _czechFlatTaxModalViewModel;
        }
    }

    public StockAdjustmentsModalsViewModel StockAdjustmentsModalsViewModel
    {
        get
        {
            if (_stockAdjustmentsModalsViewModel == null)
            {
                _stockAdjustmentsModalsViewModel = new StockAdjustmentsModalsViewModel();
                OnPropertyChanged();
            }
            return _stockAdjustmentsModalsViewModel;
        }
    }

    public BankMatchingModalsViewModel BankMatchingModalsViewModel
    {
        get
        {
            if (_bankMatchingModalsViewModel == null)
            {
                _bankMatchingModalsViewModel = new BankMatchingModalsViewModel();
                OnPropertyChanged();
            }
            return _bankMatchingModalsViewModel;
        }
    }

    public BankStatementImportModalViewModel BankStatementImportModalViewModel
    {
        get
        {
            if (_bankStatementImportModalViewModel == null)
            {
                _bankStatementImportModalViewModel = new BankStatementImportModalViewModel();
                OnPropertyChanged();
            }
            return _bankStatementImportModalViewModel;
        }
    }

    public PurchaseOrdersModalsViewModel PurchaseOrdersModalsViewModel
    {
        get
        {
            if (_purchaseOrdersModalsViewModel == null)
            {
                _purchaseOrdersModalsViewModel = new PurchaseOrdersModalsViewModel();
                OnPropertyChanged();
            }
            return _purchaseOrdersModalsViewModel;
        }
    }

    public ReceiptsModalsViewModel ReceiptsModalsViewModel
    {
        get
        {
            if (_receiptsModalsViewModel == null)
            {
                // No InvalidateScanServices here: a fresh VM has nothing cached, and it builds its
                // scan services from the live licence on first use.
                _receiptsModalsViewModel = new ReceiptsModalsViewModel();
                OnPropertyChanged();
            }
            return _receiptsModalsViewModel;
        }
    }

    public LostDamagedModalsViewModel LostDamagedModalsViewModel
    {
        get
        {
            if (_lostDamagedModalsViewModel == null)
            {
                _lostDamagedModalsViewModel = new LostDamagedModalsViewModel();
                OnPropertyChanged();
            }
            return _lostDamagedModalsViewModel;
        }
    }

    public ReturnsModalsViewModel ReturnsModalsViewModel
    {
        get
        {
            if (_returnsModalsViewModel == null)
            {
                _returnsModalsViewModel = new ReturnsModalsViewModel();
                OnPropertyChanged();
            }
            return _returnsModalsViewModel;
        }
    }

    public ReportModalsViewModel ReportModalsViewModel
    {
        get
        {
            if (_reportModalsViewModel == null)
            {
                _reportModalsViewModel = new ReportModalsViewModel();
                OnPropertyChanged();
            }
            return _reportModalsViewModel;
        }
    }

    public VersionHistoryModalViewModel VersionHistoryModalViewModel { get; }

    public UnsavedChangesDialogViewModel UnsavedChangesDialogViewModel { get; }

    public CustomDateRangeModalViewModel CustomDateRangeModalViewModel { get; }

    #endregion

    #region Navigation Properties

    /// <summary>
    /// Reference to the current ReportsPageViewModel when on Reports page.
    /// </summary>
    private ReportsPageViewModel? _reportsPageViewModel;

    /// <summary>
    /// Widget catalog VM exposed so AppShell can show the catalog modal above the entire window.
    /// </summary>
    [ObservableProperty]
    private WidgetCatalogViewModel? _widgetCatalog;

    [ObservableProperty]
    private object? _currentPage;

    [ObservableProperty]
    private string _currentPageName = "Dashboard";

    #endregion

    #region Update Available Banner

    [ObservableProperty]
    private bool _showUpdateAvailableBanner;

    [ObservableProperty]
    private string _updateBannerMessage = "";

    /// <summary>
    /// Shows the update available banner with the given version.
    /// </summary>
    public void ShowUpdateBanner(string version)
    {
        UpdateBannerMessage = $"{"A new version".Translate()} {version} {"is available.".Translate()}";
        ShowUpdateAvailableBanner = true;
    }

    /// <summary>
    /// Dismisses the update available banner.
    /// </summary>
    [RelayCommand]
    private void DismissUpdateBanner()
    {
        ShowUpdateAvailableBanner = false;
    }

    /// <summary>
    /// Opens the Check for Update modal from the banner and starts downloading.
    /// </summary>
    [RelayCommand]
    private void OpenUpdateModalFromBanner()
    {
        ShowUpdateAvailableBanner = false;
        CheckForUpdateModalViewModel.OpenAndDownloadCommand.Execute(null);
    }

    #endregion

    /// <summary>
    /// Default constructor for design-time.
    /// </summary>
    public AppShellViewModel() : this(null)
    {
    }

    /// <summary>
    /// Constructor with dependency injection.
    /// </summary>
    /// <param name="navigationService">Navigation service.</param>
    /// <param name="updateService">Optional update service (desktop only).</param>
    public AppShellViewModel(INavigationService? navigationService, IUpdateService? updateService = null)
    {
        _navigationService = navigationService;

        SidebarViewModel = new SidebarViewModel(navigationService);

        HeaderViewModel = new HeaderViewModel(navigationService);

        // Create quick actions panel with navigation service and link to sidebar
        QuickActionsViewModel = new QuickActionsViewModel(navigationService);
        QuickActionsViewModel.SetSidebarViewModel(SidebarViewModel);

        // Create notification panel with header view model (shares notifications)
        NotificationPanelViewModel = new NotificationPanelViewModel(HeaderViewModel);

        // Create file menu panel with navigation service and link to sidebar for dynamic positioning
        FileMenuPanelViewModel = new FileMenuPanelViewModel();
        FileMenuPanelViewModel.SetSidebarViewModel(SidebarViewModel);

        // Create help panel with navigation service
        HelpPanelViewModel = new HelpPanelViewModel();

        UpgradeModalViewModel = new UpgradeModalViewModel();

        // Wire up license verification to enable premium features
        UpgradeModalViewModel.KeyVerified += (_, _) =>
        {
            SetPlanStatus(true);
        };

        // Create company creation wizard
        CreateCompanyViewModel = new CreateCompanyViewModel();

        CompanySwitcherPanelViewModel = new CompanySwitcherPanelViewModel();

        SettingsModalViewModel = new SettingsModalViewModel();

        // Create check for update modal (with real update service on desktop, stub otherwise)
        CheckForUpdateModalViewModel = updateService != null
            ? new CheckForUpdateModalViewModel(updateService)
            : new CheckForUpdateModalViewModel();

        PredictionInfoModalViewModel = new PredictionInfoModalViewModel();

        PastPredictionsModalViewModel = new PastPredictionsModalViewModel();

        ImportModalViewModel = new ImportModalViewModel();
        QuickBooksImportModalViewModel = new QuickBooksImportModalViewModel();
        BooksImportModalViewModel = new BooksImportModalViewModel();
        BooksImportSummaryViewModel = new BooksImportSummaryViewModel();
        ImportFilePromptModalViewModel = new ImportFilePromptModalViewModel();
        UpdateEmailModalViewModel = new UpdateEmailModalViewModel();

        ImportValidationDialogViewModel = new ImportValidationDialogViewModel();
        ImportResultDialogViewModel = new ImportResultDialogViewModel();

        ImportMappingDialogViewModel = new ImportMappingDialogViewModel();
        CurrencyAmbiguityDialogViewModel = new CurrencyAmbiguityDialogViewModel();
        RateUnavailableDialogViewModel = new RateUnavailableDialogViewModel();

        ExportAsModalViewModel = new ExportAsModalViewModel();

        PasswordPromptModalViewModel = new PasswordPromptModalViewModel();

        EditCompanyModalViewModel = new EditCompanyModalViewModel();

        VersionHistoryModalViewModel = new VersionHistoryModalViewModel();

        UnsavedChangesDialogViewModel = new UnsavedChangesDialogViewModel();

        CustomDateRangeModalViewModel = new CustomDateRangeModalViewModel();

        // Register navigation guard for unsaved changes check
        if (_navigationService is NavigationService navService)
        {
            navService.RegisterNavigationGuard(CheckUnsavedChangesBeforeNavigation);
        }

        // Wire up header's quick actions button to open the panel in dropdown mode.
        HeaderViewModel.OpenQuickActionsRequested += (_, _) =>
        {
            QuickActionsViewModel.SearchQuery = HeaderViewModel.SearchQuery;
            QuickActionsViewModel.OpenDropdownCommand.Execute(null);
        };

        // Wire up header's notification button to toggle the notification panel
        HeaderViewModel.OpenNotificationsRequested += (_, _) => NotificationPanelViewModel.ToggleCommand.Execute(null);

        // Wire up header's file menu button to toggle the file menu panel
        HeaderViewModel.OpenFileMenuRequested += (_, _) => FileMenuPanelViewModel.ToggleCommand.Execute(null);

        // Wire up notification panel's settings to open settings modal at notifications tab
        NotificationPanelViewModel.OpenNotificationSettingsRequested += (_, _) =>
            _ = OpenPastDashboardEditAsync(() => SettingsModalViewModel.OpenWithTab(SettingsTab.Notifications));

        // Wire up settings modal's upgrade request to open upgrade modal
        SettingsModalViewModel.UpgradeRequested += (_, _) => UpgradeModalViewModel.OpenCommand.Execute(null);

        // Wire up header's help button to toggle help panel
        HeaderViewModel.OpenHelpRequested += (_, _) => HelpPanelViewModel.ToggleCommand.Execute(null);

        // Wire up header's upgrade button to open upgrade modal
        HeaderViewModel.OpenUpgradeRequested += (_, _) =>
            _ = OpenPastDashboardEditAsync(() => UpgradeModalViewModel.OpenCommand.Execute(null));

        HeaderViewModel.OpenReferFriendRequested += (_, _) =>
            _ = OpenPastDashboardEditAsync(() => _ = ReferFriendModalViewModel.OpenAsync());

        // Wire up header's settings button to open settings modal
        HeaderViewModel.OpenSettingsRequested += (_, _) =>
            _ = OpenPastDashboardEditAsync(() => SettingsModalViewModel.OpenCommand.Execute(null));

        // Wire up header's history button to open version history modal
        HeaderViewModel.OpenHistoryRequested += (_, _) =>
            _ = OpenPastDashboardEditAsync(() => VersionHistoryModalViewModel.OpenCommand.Execute(null));

        // Wire up file menu's create new company to open the wizard (prompts to save first if
        // the current company has unsaved changes).
        FileMenuPanelViewModel.CreateNewCompanyRequested += (_, _) =>
            _ = OpenPastDashboardEditAsync(() => _ = App.RequestCreateNewCompanyAsync());

        // Wire up sidebar's company header click to open the company switcher
        SidebarViewModel.OpenCompanySwitcherRequested += (_, _) =>
            _ = OpenPastDashboardEditAsync(() => CompanySwitcherPanelViewModel.ToggleCommand.Execute(null));

        // Wire up sidebar navigation to close all panels
        SidebarViewModel.NavigationRequested += (_, _) => CloseAllPanels();

        // Wire up help panel's check for updates to open the check for update modal
        HelpPanelViewModel.CheckForUpdatesRequested += (_, _) =>
            _ = OpenPastDashboardEditAsync(() => CheckForUpdateModalViewModel.OpenCommand.Execute(null));

        // Wire up help panel's restart tutorial to show the tutorial welcome
        HelpPanelViewModel.RestartTutorialRequested += OnRestartTutorialRequested;

        // Wire up file menu's import to open the import modal
        FileMenuPanelViewModel.ImportRequested += (_, _) =>
            _ = OpenPastDashboardEditAsync(() => ImportModalViewModel.OpenCommand.Execute(null));

        // Wire up file menu's export as to open the export as modal
        FileMenuPanelViewModel.ExportAsRequested += (_, _) =>
            _ = OpenPastDashboardEditAsync(() => ExportAsModalViewModel.OpenCommand.Execute(null));
        FileMenuPanelViewModel.SendToAccountantRequested += (_, _) =>
            _ = OpenPastDashboardEditAsync(() => SendToAccountantModalViewModel.Open());

        // Sync search query between header and quick actions
        HeaderViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(HeaderViewModel.SearchQuery))
            {
                QuickActionsViewModel.SearchQuery = HeaderViewModel.SearchQuery;
            }
        };

        // Wire up header search key events to quick actions panel
        HeaderViewModel.SearchKeyPressed += (_, action) =>
        {
            switch (action)
            {
                case SearchKeyAction.Escape:
                    QuickActionsViewModel.CloseCommand.Execute(null);
                    HeaderViewModel.SearchQuery = null;
                    break;
                case SearchKeyAction.Up:
                    QuickActionsViewModel.MoveUpCommand.Execute(null);
                    break;
                case SearchKeyAction.Down:
                    QuickActionsViewModel.MoveDownCommand.Execute(null);
                    break;
                case SearchKeyAction.Enter:
                    QuickActionsViewModel.ExecuteSelectedCommand.Execute(null);
                    break;
            }
        };

        // Picking a result clears the header searchbox
        QuickActionsViewModel.ActionExecuted += (_, _) => HeaderViewModel.SearchQuery = null;

        // Wire up quick action execution for modals
        QuickActionsViewModel.ActionRequested += (_, e) =>
        {
            // Handle actions that open modals after navigation
            switch (QuickActionNameExtensions.ParseQuickActionName(e.ActionName))
            {
                case QuickActionName.OpenAddModal:
                    switch (NavigationTargetExtensions.ParseNavigationTarget(e.NavigationTarget))
                    {
                        case NavigationTarget.RentalInventory:
                            RentalInventoryModalsViewModel.OpenAddModalCommand.Execute(null);
                            break;
                        case NavigationTarget.RentalRecords:
                            RentalRecordsModalsViewModel.OpenAddModalCommand.Execute(null);
                            break;
                        case NavigationTarget.Customers:
                            CustomerModalsViewModel.OpenAddModalCommand.Execute(null);
                            break;
                        case NavigationTarget.Products:
                            ProductModalsViewModel.OpenAddModalCommand.Execute(null);
                            break;
                        case NavigationTarget.Suppliers:
                            SupplierModalsViewModel.OpenAddModalCommand.Execute(null);
                            break;
                        case NavigationTarget.Invoices:
                            InvoiceModalsViewModel.OpenCreateModal();
                            break;
                        case NavigationTarget.Quotes:
                            QuotesModalsViewModel.OpenEditor();
                            break;
                        case NavigationTarget.Expenses:
                            ExpenseModalsViewModel.OpenAddModalCommand.Execute(null);
                            break;
                        case NavigationTarget.Revenue:
                            RevenueModalsViewModel.OpenAddModalCommand.Execute(null);
                            break;
                        case NavigationTarget.Payments:
                            PaymentModalsViewModel.OpenAddModalCommand.Execute(null);
                            break;
                        case NavigationTarget.Categories:
                            CategoryModalsViewModel.OpenAddModalCommand.Execute(null);
                            break;
                        case NavigationTarget.Locations:
                            LocationsModalsViewModel.OpenAddModal();
                            break;
                        case NavigationTarget.PurchaseOrders:
                            PurchaseOrdersModalsViewModel.OpenAddModal();
                            break;
                        case NavigationTarget.Adjustments:
                            StockAdjustmentsModalsViewModel.OpenAddModal();
                            break;
                        case NavigationTarget.OwnerMoneyIn:
                            OwnerMoneyModalsViewModel.OpenAddModal(OwnerMoneyDirection.In);
                            break;
                        case NavigationTarget.OwnerMoneyOut:
                            OwnerMoneyModalsViewModel.OpenAddModal(OwnerMoneyDirection.Out);
                            break;
                        case NavigationTarget.NewLoan:
                            LoanModalsViewModel.OpenNewLoan();
                            break;
                        case NavigationTarget.RecordLoanPayment:
                            LoanModalsViewModel.OpenRecordPaymentOrNewLoan();
                            break;
                        case NavigationTarget.AddTrip:
                            MileageModalsViewModel.OpenAddModal();
                            break;
                    }
                    break;
                case QuickActionName.OpenSettings:
                    _ = OpenPastDashboardEditAsync(() => SettingsModalViewModel.OpenCommand.Execute(null));
                    break;
                case QuickActionName.OpenHelp:
                    HelpPanelViewModel.ToggleCommand.Execute(null);
                    break;
                case QuickActionName.OpenExport:
                    _ = OpenPastDashboardEditAsync(() => ExportAsModalViewModel.OpenCommand.Execute(null));
                    break;
                case QuickActionName.OpenImport:
                    _ = OpenPastDashboardEditAsync(() => ImportModalViewModel.OpenCommand.Execute(null));
                    break;
                case QuickActionName.OpenScanModal:
                    OpenFileScanRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case QuickActionName.OpenBankImport:
                    _ = OpenPastDashboardEditAsync(() => _ = App.OpenBankStatementImportAsync());
                    break;
                case QuickActionName.OpenEditCompany:
                    _ = OpenPastDashboardEditAsync(() => EditCompanyRequested?.Invoke(this, EventArgs.Empty));
                    break;
                case QuickActionName.OpenCheckForUpdates:
                    _ = OpenPastDashboardEditAsync(() => CheckForUpdateModalViewModel.OpenCommand.Execute(null));
                    break;
            }
        };

        // Subscribe to navigation events to update UI state
        if (_navigationService != null)
        {
            _navigationService.Navigated += OnNavigated;
        }
    }

    /// <summary>
    /// Opens the quick actions panel in modal mode (Ctrl+K).
    /// </summary>
    [RelayCommand]
    private void OpenQuickActions()
    {
        QuickActionsViewModel.OpenModalCommand.Execute(null);
    }

    /// <summary>
    /// Handles navigation events to update UI state.
    /// </summary>
    private void OnNavigated(object? sender, Core.Services.NavigationEventArgs e)
    {
        CurrentPageName = e.PageName;
        SidebarViewModel.SetActivePage(e.PageName);
        HeaderViewModel.SetPageTitle(e.PageName);

        if (e.PageName == "Dashboard" && CurrentPage is Control { DataContext: DashboardPageViewModel dashVm })
        {
            WidgetCatalog = dashVm.LayoutViewModel.Catalog;
        }
        else
        {
            // Close the catalog before clearing the reference, otherwise the
            // panel's IsVisible binding breaks (null DataContext → default true)
            if (WidgetCatalog != null)
                WidgetCatalog.IsOpen = false;
            WidgetCatalog = null;
        }

        if (e.PageName == "Reports" && CurrentPage is Control { DataContext: ReportsPageViewModel reportsVm })
        {
            _reportsPageViewModel = reportsVm;
            // Wire up the unsaved changes confirmation for Previous button
            _reportsPageViewModel.ConfirmDiscardChangesAsync = ConfirmDiscardReportChangesAsync;
            // Set the ReportsPageViewModel on the ReportModalsViewModel for modal access
            ReportModalsViewModel.ReportsPageViewModel = reportsVm;
        }
        else if (e.PageName != "Reports")
        {
            _reportsPageViewModel = null;
            ReportModalsViewModel.ReportsPageViewModel = null;
        }
    }

    /// <summary>
    /// Confirms discarding unsaved report changes when going back from Layout Designer.
    /// </summary>
    /// <returns>True if changes should be discarded, false to cancel.</returns>
    private async Task<bool> ConfirmDiscardReportChangesAsync()
    {
        var result = await UnsavedChangesDialogViewModel.ShowAsync(
            "Unsaved Report Changes".Translate(),
            "You have unsaved changes in the layout designer. Would you like to save them?".Translate());

        switch (result)
        {
            case UnsavedChangesResult.Save:
                // Open the save template modal and wait for it to complete
                if (_reportsPageViewModel != null)
                {
                    var saved = await _reportsPageViewModel.OpenSaveTemplateAndWaitAsync();
                    return saved;
                }
                return false;

            case UnsavedChangesResult.DontSave:
                return true; // Discard changes and go back

            case UnsavedChangesResult.Cancel:
            default:
                return false; // Cancel, stay on current step
        }
    }

    /// <summary>
    /// Asks what to do with a dashboard layout that is still being edited, and leaves edit mode
    /// whichever way is chosen. True when the thing that prompted this may go ahead.
    /// </summary>
    private async Task<bool> LeaveDashboardEditModeAsync()
    {
        if (CurrentPage is not Control { DataContext: DashboardPageViewModel dashVm }
            || !dashVm.LayoutViewModel.IsEditMode)
            return true;

        var result = await UnsavedChangesDialogViewModel.ShowAsync(
            "Unsaved Dashboard Changes".Translate(),
            "You have unsaved changes to the dashboard layout. Would you like to save them before leaving?".Translate());

        switch (result)
        {
            case UnsavedChangesResult.Save:
                await dashVm.LayoutViewModel.SaveEditCommand.ExecuteAsync(null);
                return true;

            case UnsavedChangesResult.DontSave:
                dashVm.LayoutViewModel.CancelEditCommand.Execute(null);
                return true;

            case UnsavedChangesResult.Cancel:
            default:
                return false;
        }
    }

    /// <summary>
    /// Opens something that covers the dashboard, after asking about an edit still in progress.
    /// </summary>
    private async Task OpenPastDashboardEditAsync(Action open)
    {
        if (await LeaveDashboardEditModeAsync())
            open();
    }

    /// <summary>
    /// Navigation guard that checks for unsaved changes when leaving the Reports page.
    /// </summary>
    private async Task<bool> CheckUnsavedChangesBeforeNavigation(string fromPage, string toPage)
    {
        // Check when leaving the Dashboard page in edit mode
        if (fromPage == "Dashboard" && !await LeaveDashboardEditModeAsync())
            return false;

        // Check when leaving the Reports page
        if (fromPage != "Reports" || _reportsPageViewModel == null)
        {
            return true; // Allow navigation
        }

        if (!_reportsPageViewModel.HasUnsavedChanges)
        {
            return true; // No changes, allow navigation
        }

        var result2 = await UnsavedChangesDialogViewModel.ShowAsync(
            "Unsaved Report Changes".Translate(),
            "You have unsaved changes in the report designer. Would you like to save them?".Translate());

        switch (result2)
        {
            case UnsavedChangesResult.Save:
                // Open the save template modal and wait for it to complete
                var saved = await _reportsPageViewModel.OpenSaveTemplateAndWaitAsync();
                // If user cancelled the save modal, don't proceed with navigation
                return saved;

            case UnsavedChangesResult.DontSave:
                return true; // Discard changes and navigate

            case UnsavedChangesResult.Cancel:
            default:
                return false; // Cancel navigation
        }
    }

    /// <summary>
    /// Sets the company information on the sidebar.
    /// </summary>
    public void SetCompanyInfo(string? companyName, Bitmap? logo = null, string? userRole = null)
    {
        SidebarViewModel.SetCompanyInfo(companyName, logo, userRole);
    }

    /// <summary>
    /// Shows or hides the optional sidebar sections for the open company: the user's own choice
    /// where they have made one, otherwise the industry's starting point.
    /// </summary>
    public void ApplyFeatureVisibility(CompanySettings? settings)
    {
        var visible = FeatureVisibility.Resolve(settings, App.CompanyManager?.CompanyData);

        // Expenses and Revenue are the app, not an optional section, so they have no toggle.
        SidebarViewModel.UpdateFeatureVisibility(
            showTransactions: true,
            showInventory: visible.Inventory,
            showRentals: visible.Rentals,
            showPayroll: visible.Payroll,
            franchise: Core.Services.Franchise.FranchisePack.RoleOf(App.CompanyManager?.CompanyData),
            showNonprofit: NonprofitPack.IsOn(settings));

        var pages = FeatureVisibility.Pages(settings);
        foreach (var item in SidebarViewModel.RevenueItems.Concat(SidebarViewModel.ExpenseItems).Concat(SidebarViewModel.ImportItems))
        {
            item.IsVisible = item.PageName switch
            {
                PageNames.Quotes => pages.Quotes,
                PageNames.Receipts => pages.Receipts,
                PageNames.Mileage => pages.Mileage,
                PageNames.Assets => pages.Assets,
                PageNames.Loans => pages.Loans,
                _ => item.IsVisible
            };
        }

        // The page is named for the country's donor document, such as a US nonprofit's acknowledgments.
        if (SidebarViewModel.NonprofitItems.FirstOrDefault(i => i.PageName == PageNames.DonationReceipts) is { } receipts)
            receipts.Text = NonprofitCountries.For(settings).SidebarName;
        // Gift Aid is a UK scheme, so only a UK charity has the page.
        if (SidebarViewModel.NonprofitItems.FirstOrDefault(i => i.PageName == PageNames.GiftAid) is { } giftAid)
            giftAid.IsVisible = NonprofitPack.IsOn(settings) && NonprofitCountries.For(settings).Sections.GiftAid;

        // An Indian company with a GST registration files GST returns, a Spanish company files AEAT models and a Brazilian one pays the DAS, so each has its own page.
        if (SidebarViewModel.MainItems.FirstOrDefault(i => i.PageName == PageNames.SalesTax) is { } salesTax)
            salesTax.Text = GstReturnsPageViewModel.AppliesTo(App.CompanyManager?.CompanyData) ? GstReturnsPageViewModel.SidebarLabel
                : SpainReturnsPageViewModel.AppliesTo(App.CompanyManager?.CompanyData) ? SpainReturnsPageViewModel.SidebarLabel
                : SimplesNacionalPageViewModel.AppliesTo(App.CompanyManager?.CompanyData) ? SimplesNacionalPageViewModel.SidebarLabel
                : "Sales Tax";

        RefreshPayrollAccess(settings);
    }

    /// <summary>Tells every screen again whether payroll is unlocked, since the Canadian payroll plan depends on the company's country.</summary>
    public void RefreshPayrollAccess(CompanySettings? settings = null)
    {
        App.RaisePlanStatusChanged(SidebarViewModel.HasPremium, SidebarViewModel.HasTrialFeatures, HasPayrollFeatures(settings), CoversCanadaOnly(settings));
    }

    private bool HasPayrollFeatures(CompanySettings? settings) =>
        PayrollAccess.Allows(SidebarViewModel.Plan, App.IsPremiumTrialActive, PayrollCountry(settings));

    private bool CoversCanadaOnly(CompanySettings? settings) =>
        PayrollAccess.CoversCanadaOnly(SidebarViewModel.Plan, App.IsPremiumTrialActive, PayrollCountry(settings));

    private static string? PayrollCountry(CompanySettings? settings) =>
        PayrollAccess.CountryFor((settings ?? App.CompanyManager?.CompanyData?.Settings)?.Company.Country, App.CompanyManager?.CompanyData);

    /// <summary>Applies the plan to every screen with the stored licence's tier, or Free.</summary>
    public void SetPlanStatus(bool hasPremium)
    {
        if (!hasPremium)
        {
            SetPlanStatus(PlanTier.Free);
            return;
        }

        // A key that was verified but could not be saved still gives Premium for this session.
        var stored = App.LicenseService?.LoadPlanTier() ?? PlanTier.Free;
        SetPlanStatus(stored == PlanTier.Free ? PlanTier.Premium : stored);
    }

    /// <summary>
    /// Applies the plan to every screen, showing or hiding premium features. The single entry point
    /// for a plan change, whether it comes from a licence loaded at startup, an online revalidation,
    /// or a key entered in the upgrade modal.
    /// </summary>
    public void SetPlanStatus(PlanTier tier)
    {
        tier = App.ApplyAccountantPlan(this, tier);
        var hasPremium = tier != PlanTier.Free;
        var hasTrialFeatures = hasPremium || App.IsPremiumTrialActive;

        // SidebarViewModel.HasPremium is the current plan: screens built later read it back from here.
        SidebarViewModel.Plan = tier;
        SidebarViewModel.HasPremium = hasPremium;
        SidebarViewModel.HasTrialFeatures = hasTrialFeatures;
        // Settings only gates biometric sign-in and the API, both of which the trial unlocks.
        SettingsModalViewModel.HasPremium = hasTrialFeatures;
        UpgradeModalViewModel.Plan = tier;
        HeaderViewModel.HasPremium = hasPremium;
        HeaderViewModel.RefreshTrial();
        SetPartnerName(hasPremium ? App.LicenseService?.GetPartnerName() : null);
        App.SchedulePremiumTrialCheck(hasPremium);

        if (_invoiceModalsViewModel != null)
            _invoiceModalsViewModel.HasPremium = hasPremium;

        // Only invalidate if already created
        _receiptsModalsViewModel?.InvalidateScanServices();

        // Notify lazily-created page ViewModels (e.g., InsightsPageViewModel)
        App.RaisePlanStatusChanged(hasPremium, hasTrialFeatures, HasPayrollFeatures(null), CoversCanadaOnly(null));
    }

    /// <summary>Shows which partner organisation the Premium came through, or hides the line when null.</summary>
    public void SetPartnerName(string? partnerName)
    {
        HeaderViewModel.PartnerName = partnerName;
        UpgradeModalViewModel.PartnerName = partnerName;
    }

    /// <summary>
    /// Checks if the reports page has unsaved changes.
    /// </summary>
    public bool HasReportsPageUnsavedChanges => _reportsPageViewModel?.HasUnsavedChanges ?? false;

    /// <summary>
    /// Shows the unsaved changes dialog for reports and returns whether to proceed.
    /// </summary>
    /// <returns>True if should proceed (save or discard), false if cancelled.</returns>
    public async Task<bool> ConfirmReportsUnsavedChangesAsync()
    {
        if (_reportsPageViewModel == null || !_reportsPageViewModel.HasUnsavedChanges)
        {
            return true;
        }

        var result = await UnsavedChangesDialogViewModel.ShowAsync(
            "Unsaved Report Changes".Translate(),
            "You have unsaved changes in the report designer. Would you like to save them?".Translate());

        switch (result)
        {
            case UnsavedChangesResult.Save:
                // Open the save template modal and wait for it to complete
                var saved = await _reportsPageViewModel.OpenSaveTemplateAndWaitAsync();
                // If user cancelled the save modal, don't proceed with navigation
                return saved;

            case UnsavedChangesResult.DontSave:
                return true;

            case UnsavedChangesResult.Cancel:
            default:
                return false;
        }
    }

    /// <summary>
    /// Closes all open panels.
    /// </summary>
    private void CloseAllPanels()
    {
        NotificationPanelViewModel.CloseCommand.Execute(null);
        FileMenuPanelViewModel.CloseCommand.Execute(null);
        HelpPanelViewModel.CloseCommand.Execute(null);
        QuickActionsViewModel.CloseCommand.Execute(null);
        CompanySwitcherPanelViewModel.CloseCommand.Execute(null);
        ClosePageContextMenus();
    }

    // The app's own windows, which stay open while one company closes and the next opens.
    private static readonly HashSet<Type> AppWindows =
    [
        typeof(CreateCompanyViewModel), typeof(PasswordPromptModalViewModel), typeof(UnsavedChangesDialogViewModel),
        typeof(CheckForUpdateModalViewModel), typeof(UpgradeModalViewModel), typeof(UpdateEmailModalViewModel)
    ];

    /// <summary>Closes every window made so far that shows or changes the company's records, so none is left open on the next company.</summary>
    public void CloseCompanyWindows()
    {
        // Reading the fields finds each window already made, including ones added later, without making the rest.
        foreach (var field in typeof(AppShellViewModel).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
        {
            if (typeof(ObservableObject).IsAssignableFrom(field.FieldType) && !AppWindows.Contains(field.FieldType))
                CompanyWindows.Close(field.GetValue(this));
        }
    }

    /// <summary>
    /// Closes any open context menus on the current page (column visibility, chart context, reports context).
    /// </summary>
    public void ClosePageContextMenus()
    {
        if (CurrentPage is not Control { DataContext: { } vm })
            return;

        var type = vm.GetType();

        // Close column visibility menu
        type.GetProperty("IsColumnMenuOpen", BindingFlags.Public | BindingFlags.Instance)?
            .SetValue(vm, false);

        type.GetProperty("IsChartContextMenuOpen", BindingFlags.Public | BindingFlags.Instance)?
            .SetValue(vm, false);

        // Close reports context menu
        type.GetProperty("IsContextMenuOpen", BindingFlags.Public | BindingFlags.Instance)?
            .SetValue(vm, false);
    }

    /// <summary>
    /// Handles the restart tutorial request from the Help panel.
    /// </summary>
    private void OnRestartTutorialRequested(object? sender, EventArgs e)
    {
        RestartTutorialRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Adds a notification.
    /// </summary>
    /// <param name="title">Notification title.</param>
    /// <param name="message">Notification message.</param>
    /// <param name="type">Notification type.</param>
    public void AddNotification(string title, string message, NotificationType type = NotificationType.Info,
        Action? onClick = null)
    {
        HeaderViewModel.AddNotification(new NotificationItem
        {
            Title = title,
            Message = message,
            Type = type,
            OnClick = onClick
        });
    }
}
