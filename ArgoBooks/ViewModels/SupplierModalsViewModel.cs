using ArgoBooks.Core.Data;
using System.Collections.ObjectModel;
using ArgoBooks.Controls;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Contractors;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Validation;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Shared.Telemetry;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for supplier modals, shared between SuppliersPage and AppShell.
/// </summary>
public partial class SupplierModalsViewModel : ViewModelBase
{
    #region Modal State

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormOpen))]
    private bool _isAddModalOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormOpen))]
    private bool _isEditModalOpen;

    /// <summary>Add and edit share one form, open while either flag is set.</summary>
    public bool IsFormOpen => IsAddModalOpen || IsEditModalOpen;

    // Set when the form opens and kept on close, so the title doesn't change while it closes.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(FormSaveText), nameof(ModalIdPlaceholder))]
    private bool _isEditMode;

    public string FormTitle => IsEditMode ? "Edit Supplier".Translate() : "Add Supplier".Translate();
    public string FormSaveText => IsEditMode ? "Save Changes".Translate() : "Add Supplier".Translate();

    // A blank ID is generated on add but rejected on edit, so only add hints at the format.
    public string ModalIdPlaceholder => IsEditMode ? string.Empty : "SUP-xxx".Translate();

    partial void OnIsAddModalOpenChanged(bool value)
    {
        if (value) IsEditMode = false;
    }

    partial void OnIsEditModalOpenChanged(bool value)
    {
        if (value) IsEditMode = true;
    }

    [RelayCommand]
    private Task RequestCloseFormAsync() => IsEditMode ? RequestCloseEditModalAsync() : RequestCloseAddModalAsync();

    [RelayCommand]
    private Task SaveFormAsync() => IsEditMode ? SaveEditedSupplierAsync() : SaveNewSupplierAsync();

    [ObservableProperty]
    private bool _isDeleteConfirmOpen;

    [ObservableProperty]
    private bool _isFilterModalOpen;

    /// <summary>
    /// Whether the footer's "enter all required fields" line shows. Derived rather than
    /// stored, for the same reason as the customer modal: every check in ValidateModal sets
    /// one of the field errors, so a stored copy only added a second thing to remember to
    /// clear, and the per-field handlers cleared the error and left the footer behind.
    /// </summary>
    public bool HasValidationMessage =>
        ModalError != null || ModalIdError != null || ModalSupplierNameError != null
        || ModalEmailError != null || ModalPhoneError != null;

    [ObservableProperty]
    private string _validationMessage = string.Empty;

    #endregion

    #region Modal Form Fields

    [ObservableProperty]
    private string _modalId = string.Empty;

    [ObservableProperty]
    private string _modalSupplierName = string.Empty;

    [ObservableProperty]
    private string _modalEmail = string.Empty;

    [ObservableProperty]
    private string _modalPhone = string.Empty;

    [ObservableProperty]
    private string _modalWebsite = string.Empty;

    [ObservableProperty]
    private string _modalStreetAddress = string.Empty;

    [ObservableProperty]
    private string _modalCity = string.Empty;

    [ObservableProperty]
    private string _modalStateProvince = string.Empty;

    [ObservableProperty]
    private string _modalPostalCode = string.Empty;

    [ObservableProperty]
    private string _modalCountry = string.Empty;

    [ObservableProperty]
    private string _modalNotes = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowContractorFields))]
    private bool _modalIsContractor;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPersonContractor), nameof(IsBusinessContractor), nameof(IsCorporationContractor),
        nameof(TaxNumberLabel), nameof(TaxNumberHint), nameof(ShowTaxNumberHint), nameof(ShowCorporationNote), nameof(TaxNumberError), nameof(HasTaxNumberError),
        nameof(ShowCorporationChoice))]
    private ContractorKind _modalContractorKind = ContractorKind.Person;

    [ObservableProperty]
    private string _modalTaxGivenName = string.Empty;

    [ObservableProperty]
    private string _modalTaxSurname = string.Empty;

    [ObservableProperty]
    private string _modalTaxLegalName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaxNumberError), nameof(HasTaxNumberError))]
    private string _modalTaxNumber = string.Empty;

    // Read each time the form opens, since the company's country can change between opens.
    private bool _isCanadaCompany;
    private bool _isUnitedStatesCompany;
    private bool _isAustraliaCompany;

    /// <summary>Whether the company is in Canada or the United States, which have contractor slips, or Australia, which has the taxable payments annual report.</summary>
    public bool ShowContractorSection => !IsIndia && (_isCanadaCompany || _isUnitedStatesCompany || _isAustraliaCompany);

    /// <summary>Whether the company is in India, which shows the GST and TDS sections in place of the contractor section.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowContractorSection))]
    private bool _isIndia;

    /// <summary>The GST and TDS sections an Indian company sees.</summary>
    public IndiaSupplierFieldsViewModel India { get; } = new();

    /// <summary>Whether the name and number fields show, which is only while the box is ticked.</summary>
    public bool ShowContractorFields => ModalIsContractor;

    /// <summary>Whether the company files US slips instead of Canadian ones.</summary>
    public bool IsUnitedStatesCompany => _isUnitedStatesCompany;

    public bool IsPersonContractor
    {
        get => ModalContractorKind == ContractorKind.Person;
        set { if (value) ModalContractorKind = ContractorKind.Person; }
    }

    public bool IsBusinessContractor
    {
        get => ModalContractorKind == ContractorKind.Business;
        set { if (value) ModalContractorKind = ContractorKind.Business; }
    }

    public bool IsCorporationContractor
    {
        get => ModalContractorKind == ContractorKind.Corporation;
        set { if (value) ModalContractorKind = ContractorKind.Corporation; }
    }

    /// <summary>The Australian report treats a company like any other business, so the corporation choice shows there only for a supplier already saved with it.</summary>
    public bool ShowCorporationChoice => !_isAustraliaCompany || IsCorporationContractor;

    public string ContractorLabel => _isAustraliaCompany
        ? "Contractor (goes on the taxable payments annual report)".Translate()
        : _isUnitedStatesCompany
            ? "Contractor (gets a 1099-NEC)".Translate()
            : "Contractor (gets a T4A slip)".Translate();

    public string TaxNumberLabel => _isAustraliaCompany ? "ABN".Translate() : (_isUnitedStatesCompany, IsPersonContractor) switch
    {
        (false, true) => "SIN".Translate(),
        (false, false) => "Business number".Translate(),
        (true, true) => "SSN".Translate(),
        _ => "EIN".Translate()
    };

    public string TaxNumberHint => _isAustraliaCompany
        ? "11 digits, such as 51 824 753 556".Translate()
        : !_isUnitedStatesCompany && !IsPersonContractor
            ? "All 15 characters, such as 123456789RT0001".Translate()
            : string.Empty;

    public bool ShowTaxNumberHint => TaxNumberHint.Length > 0;

    public bool ShowCorporationNote => _isUnitedStatesCompany && ModalContractorKind == ContractorKind.Corporation;

    /// <summary>The problem with the number as typed, shown under the box and never blocking the save.</summary>
    public string TaxNumberError => (_isAustraliaCompany
        ? ContractorDetails.CheckAbn(NormalizedTaxNumber)
        : ContractorDetails.Check(NormalizedTaxNumber, ModalContractorKind, _isUnitedStatesCompany)) switch
    {
        TaxNumberIssue.BadAbn => "This isn't a valid ABN. Check the 11 digits.".Translate(),
        TaxNumberIssue.BadSin => "This isn't a valid SIN. Check the 9 digits.".Translate(),
        TaxNumberIssue.PartialBusinessNumber => "Enter all 15 characters, such as 123456789RT0001, not just the first 9 digits.".Translate(),
        TaxNumberIssue.BadBusinessNumber => "A business number looks like 123456789RT0001.".Translate(),
        TaxNumberIssue.NotNineDigits => "This should be 9 digits.".Translate(),
        _ => string.Empty
    };

    public bool HasTaxNumberError => TaxNumberError.Length > 0;

    /// <summary>The tax number as it is stored: digits only for an ABN, the country's own rules otherwise.</summary>
    private string NormalizedTaxNumber => IsBirCompany ? Bir.TinToSave : _isAustraliaCompany
        ? ContractorDetails.NormalizeAbn(ModalTaxNumber)
        : ContractorDetails.Normalize(ModalTaxNumber, ModalContractorKind, _isUnitedStatesCompany);

    private void RefreshContractorCountry()
    {
        var country = App.CompanyManager?.CompanyData?.Settings.Company.Country;
        _isCanadaCompany = CraFormat.IsCanada(country);
        _isUnitedStatesCompany = CraFormat.IsUnitedStates(country);
        _isAustraliaCompany = CraFormat.IsAustralia(country);
        IsIndia = IndiaCompany.Is(App.CompanyManager?.CompanyData);
        RefreshBirCompany();
        IsSingaporeGstCompany = App.CompanyManager?.CompanyData is { } data && Core.Services.DueDates.SgGstDueDates.RegistrationOf(data) != null;
        OnPropertyChanged(nameof(ShowContractorSection));
        OnPropertyChanged(nameof(ShowCorporationChoice));
        OnPropertyChanged(nameof(IsUnitedStatesCompany));
        OnPropertyChanged(nameof(ContractorLabel));
        OnPropertyChanged(nameof(TaxNumberLabel));
        OnPropertyChanged(nameof(TaxNumberHint));
        OnPropertyChanged(nameof(ShowTaxNumberHint));
        OnPropertyChanged(nameof(ShowCorporationNote));
        OnPropertyChanged(nameof(TaxNumberError));
        OnPropertyChanged(nameof(HasTaxNumberError));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationMessage))]
    private string? _modalError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationMessage))]
    private string? _modalIdError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationMessage))]
    private string? _modalSupplierNameError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationMessage))]
    private string? _modalEmailError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationMessage))]
    private string? _modalPhoneError;

    [ObservableProperty]
    private Bitmap? _modalAvatarSource;

    [ObservableProperty]
    private bool _hasModalAvatar;

    /// <summary>
    /// Local file path picked via the file picker. Applied on save.
    /// </summary>
    private string? _pendingAvatarSourcePath;

    /// <summary>
    /// Bytes downloaded from the supplier's website /favicon.ico. Applied on save
    /// only when the user has not picked their own image.
    /// </summary>
    private byte[]? _pendingFaviconBytes;

    /// <summary>
    /// True when the user clicked Remove on an existing avatar; on save the supplier's
    /// avatar file should be deleted.
    /// </summary>
    private bool _shouldRemoveAvatarOnSave;

    /// <summary>
    /// Snapshot of whether the supplier had an avatar when the edit modal was opened,
    /// used for change detection.
    /// </summary>
    private bool _originalHasAvatar;

    /// <summary>
    /// Cancels an in-flight favicon download when the user keeps typing or closes the modal.
    /// </summary>
    private CancellationTokenSource? _faviconCts;

    /// <summary>
    /// Live preview of the initials shown when no avatar is set.
    /// Driven from ModalSupplierName so the avatar circle updates as the user types.
    /// </summary>
    public string ModalInitialsPreview => Helpers.InitialsHelper.From(ModalSupplierName);

    partial void OnModalIdChanged(string value)
    {
        ModalIdError = null;
    }

    partial void OnModalWebsiteChanged(string value)
    {
        // Auto-fetch the supplier's /favicon.ico, but only when the user has not already picked or kept their own image.
        if (HasModalAvatar || _pendingAvatarSourcePath != null)
            return;

        TriggerFaviconFetch(value);
    }

    private Supplier? _editingSupplier;

    private sealed record EditState(
        string Id, string Name, string Email, string Phone, string Website,
        string StreetAddress, string City, string StateProvince, string PostalCode, string Country, string Notes,
        bool IsContractor, ContractorKind Kind, string GivenName, string Surname, string LegalName, string TaxNumber,
        SupplierIndia? India, bool SingaporeCustoms, bool AvatarChanged);

    // The history keeps only the last 3 characters of a tax number so a deleted number can't be read back from it.
    private static string MaskedTaxNumber(string number) =>
        number.Length == 0 ? string.Empty : new string('\u2022', 5) + number[^Math.Min(3, number.Length)..];

    // The form as the edit modal opened, for change detection.
    private EditState? _original;

    private EditState Capture() => new(
        ModalId.Trim(), ModalSupplierName, ModalEmail, ModalPhone, ModalWebsite,
        ModalStreetAddress, ModalCity, ModalStateProvince, ModalPostalCode, ModalCountry, ModalNotes,
        ModalIsContractor, ModalContractorKind, ModalTaxGivenName.Trim(), ModalTaxSurname.Trim(), ModalTaxLegalName.Trim(),
        NormalizedTaxNumber, IsIndia ? India.ToSave() : null, ModalIsSingaporeCustoms,
        _pendingAvatarSourcePath != null || _pendingFaviconBytes != null || _shouldRemoveAvatarOnSave);

    // The India details are records, so a copy keeps undo and redo from sharing one object with the form or each other.
    private static SupplierIndia? Copy(SupplierIndia? india) =>
        india == null ? null : india with { LowerRate = india.LowerRate == null ? null : india.LowerRate with { } };

    /// <summary>
    /// Returns true if any data has been entered in the Add modal.
    /// </summary>
    public bool HasAddModalEnteredData =>
        !string.IsNullOrWhiteSpace(ModalSupplierName) ||
        !string.IsNullOrWhiteSpace(ModalEmail) ||
        !string.IsNullOrWhiteSpace(ModalPhone) ||
        !string.IsNullOrWhiteSpace(ModalWebsite) ||
        !string.IsNullOrWhiteSpace(ModalStreetAddress) ||
        !string.IsNullOrWhiteSpace(ModalCity) ||
        !string.IsNullOrWhiteSpace(ModalStateProvince) ||
        !string.IsNullOrWhiteSpace(ModalPostalCode) ||
        !string.IsNullOrWhiteSpace(ModalCountry) ||
        !string.IsNullOrWhiteSpace(ModalNotes) ||
        ModalIsContractor ||
        !string.IsNullOrWhiteSpace(ModalTaxGivenName) ||
        !string.IsNullOrWhiteSpace(ModalTaxSurname) ||
        !string.IsNullOrWhiteSpace(ModalTaxLegalName) ||
        !string.IsNullOrWhiteSpace(ModalTaxNumber) ||
        (IsIndia && India.ToSave() != null) ||
        (IsBirCompany && (Bir.ToSave() != null || Bir.TinToSave.Length > 0)) ||
        ModalIsSingaporeCustoms ||
        HasModalAvatar;

    /// <summary>
    /// Returns true if any changes have been made in the Edit modal.
    /// </summary>
    public bool HasEditModalChanges => Capture() != _original || (IsBirCompany && Bir.HasChanges);

    #endregion

    #region Filter Fields

    [ObservableProperty]
    private string _filterCountry = "All";

    [ObservableProperty]
    private string _filterStatus = "All";

    public ObservableCollection<string> CountryOptions { get; } = ["All"];
    public ObservableCollection<string> StatusOptions { get; } = ["All", "Active", "Inactive"];

    private sealed record FilterValues(string Country, string Status)
    {
        public static readonly FilterValues Default = new("All", "All");
    }

    private FilterSnapshot<FilterValues>? _filters;

    private FilterSnapshot<FilterValues> Filters => _filters ??= new(FilterValues.Default,
        () => new(FilterCountry, FilterStatus),
        v =>
        {
            FilterCountry = v.Country;
            FilterStatus = v.Status;
        });

    #endregion

    #region Events

    public event EventHandler? SupplierSaved;
    public event EventHandler? SupplierDeleted;

    /// <summary>
    /// The Id of the supplier most recently created via the Add modal. Lets a caller that
    /// opened "create supplier" from another modal auto-select the new supplier after save.
    /// </summary>
    public string? LastSavedSupplierId { get; private set; }
    public event EventHandler? FiltersApplied;
    public event EventHandler? FiltersCleared;

    /// <summary>
    /// Fired when the user clicks the avatar in the modal to pick a new image.
    /// App.axaml.cs subscribes and shows the OS file picker.
    /// </summary>
    public event EventHandler? BrowseAvatarRequested;

    #endregion

    #region Avatar Commands

    [RelayCommand]
    private void BrowseAvatar() => BrowseAvatarRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void RemoveAvatar()
    {
        ModalAvatarSource = null;
        HasModalAvatar = false;
        _pendingAvatarSourcePath = null;
        _pendingFaviconBytes = null;
        _shouldRemoveAvatarOnSave = _originalHasAvatar;

        // Re-evaluate the website: with no avatar showing, the favicon fetch becomes applicable again. Mirrors the rule "if the user did not select an image, pull the website's favicon".
        TriggerFaviconFetch(ModalWebsite);
    }

    /// <summary>
    /// Called by App.axaml.cs after the user picks an avatar image. Updates the preview
    /// bitmap and stages the source path to be applied on save. Manual pick wins over
    /// any pending favicon.
    /// </summary>
    public void SetPendingAvatar(string path, Bitmap bitmap)
    {
        _pendingAvatarSourcePath = path;
        _pendingFaviconBytes = null;
        _shouldRemoveAvatarOnSave = false;
        ModalAvatarSource = bitmap;
        HasModalAvatar = true;
    }

    /// <summary>
    /// Cancels any in-flight favicon download and kicks off a new one (debounced)
    /// for the given URL. Silently does nothing on bad URLs / network failures.
    /// </summary>
    private void TriggerFaviconFetch(string? websiteUrl)
    {
        // Cancel and dispose the previous CTS, keystroke-driven calls would otherwise
        // leak a CancellationTokenSource (and its underlying timer) per keystroke.
        var previous = _faviconCts;
        if (previous != null)
        {
            previous.Cancel();
            previous.Dispose();
        }
        _faviconCts = null;

        if (string.IsNullOrWhiteSpace(websiteUrl))
            return;

        var cts = new CancellationTokenSource();
        _faviconCts = cts;
        var urlSnapshot = websiteUrl;

        _ = Task.Run(async () =>
        {
            try
            {
                // Debounce: give the user time to keep typing before we hit the network.
                await Task.Delay(500, cts.Token).ConfigureAwait(false);
                if (cts.IsCancellationRequested) return;

                var bytes = await FaviconService.TryFetchFaviconAsync(urlSnapshot, cts.Token).ConfigureAwait(false);
                if (bytes == null || cts.IsCancellationRequested) return;

                Bitmap? bitmap;
                try
                {
                    using var ms = new MemoryStream(bytes);
                    bitmap = new Bitmap(ms);
                }
                catch
                {
                    return; // Format Avalonia can't decode; ignore.
                }

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (cts.IsCancellationRequested) return;
                    // Re-check the gating conditions on the UI thread, the user may have picked a file or removed-with-empty-website while we were waiting on the network.
                    if (HasModalAvatar || _pendingAvatarSourcePath != null)
                    {
                        bitmap.Dispose();
                        return;
                    }
                    ModalAvatarSource = bitmap;
                    HasModalAvatar = true;
                    _pendingFaviconBytes = bytes;
                });
            }
            catch (TaskCanceledException) { /* user kept typing */ }
            catch (Exception ex)
            {
                App.ErrorLogger?.LogWarning($"Favicon fetch failed: {ex.Message}", "Supplier.Favicon");
            }
            finally
            {
                // Drop our reference if the field still points at this CTS (i.e. no newer
                // keystroke has replaced it). The CTS is disposable; release it.
                if (ReferenceEquals(_faviconCts, cts))
                    _faviconCts = null;
                cts.Dispose();
            }
        });
    }

    #endregion

    #region Add Supplier

    [RelayCommand]
    public void OpenAddModal()
    {
        _editingSupplier = null;
        ClearModalFields();
        RefreshContractorCountry();
        India.Load(null, App.CompanyManager?.CompanyData?.Settings.Company);
        Bir.Load(null);
        IsAddModalOpen = true;
    }

    [RelayCommand]
    public void CloseAddModal()
    {
        IsAddModalOpen = false;
        ClearModalFields();
    }

    /// <summary>
    /// Requests to close the Add modal, showing confirmation if data was entered.
    /// </summary>
    [RelayCommand]
    public async Task RequestCloseAddModalAsync()
    {
        if (HasAddModalEnteredData)
        {
            if (!await ConfirmDiscardNewAsync())
                return;
        }

        CloseAddModal();
    }

    public async Task SaveNewSupplierAsync()
    {
        if (!ValidateModal()) return;

        var companyData = App.CompanyManager?.CompanyData;
        if (companyData == null) return;

        string newId;
        if (!string.IsNullOrWhiteSpace(ModalId))
        {
            newId = ModalId.Trim();
        }
        else
        {
            newId = new IdGenerator(companyData).NextSupplierId();
        }

        var newSupplier = new Supplier
        {
            Id = newId,
            Name = ModalSupplierName.Trim(),
            Email = string.IsNullOrWhiteSpace(ModalEmail) ? string.Empty : ModalEmail.Trim(),
            Phone = string.IsNullOrWhiteSpace(ModalPhone) ? string.Empty : ModalPhone.Trim(),
            Website = string.IsNullOrWhiteSpace(ModalWebsite) ? string.Empty : ModalWebsite.Trim(),
            Address = new Address
            {
                Street = string.IsNullOrWhiteSpace(ModalStreetAddress) ? string.Empty : ModalStreetAddress.Trim(),
                City = string.IsNullOrWhiteSpace(ModalCity) ? string.Empty : ModalCity.Trim(),
                State = string.IsNullOrWhiteSpace(ModalStateProvince) ? string.Empty : ModalStateProvince.Trim(),
                ZipCode = string.IsNullOrWhiteSpace(ModalPostalCode) ? string.Empty : ModalPostalCode.Trim(),
                Country = string.IsNullOrWhiteSpace(ModalCountry) ? string.Empty : ModalCountry.Trim()
            },
            Notes = string.IsNullOrWhiteSpace(ModalNotes) ? string.Empty : ModalNotes.Trim(),
            IsContractor = ModalIsContractor,
            ContractorKind = ModalContractorKind,
            TaxGivenName = ModalTaxGivenName.Trim(),
            TaxSurname = ModalTaxSurname.Trim(),
            TaxLegalName = ModalTaxLegalName.Trim(),
            TaxNumber = NormalizedTaxNumber,
            India = IsIndia ? this.India.ToSave() : null,
            Philippines = IsBirCompany ? Bir.ToSave() : null,
            IsSingaporeCustoms = IsSingaporeGstCompany && ModalIsSingaporeCustoms,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        companyData.Suppliers.Add(newSupplier);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.SupplierCreated);
        companyData.MarkAsModified();

        // Persist the avatar (manual pick or auto-fetched favicon) into the company
        // temp directory after the supplier is in the collection so its Id is stable.
        await ApplyPendingAvatarChangeAsync(newSupplier);

        // Snapshot the saved avatar bytes so undo can delete the file and redo can
        // recreate it.
        var newAvatarBytes = App.CompanyManager?.ReadSupplierAvatarBytes(newSupplier);
        var supplierToUndo = newSupplier;
        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Add supplier '{newSupplier.Name}'",
            () =>
            {
                if (newAvatarBytes != null)
                    App.CompanyManager?.RestoreSupplierAvatar(supplierToUndo, null);
                companyData.Suppliers.RemoveRecord(supplierToUndo);
                companyData.MarkAsModified();
                SupplierSaved?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                companyData.Suppliers.RestoreRecord(supplierToUndo);
                if (newAvatarBytes != null)
                    App.CompanyManager?.RestoreSupplierAvatar(supplierToUndo, newAvatarBytes);
                companyData.MarkAsModified();
                SupplierSaved?.Invoke(this, EventArgs.Empty);
            }));

        LastSavedSupplierId = newSupplier.Id;
        SupplierSaved?.Invoke(this, EventArgs.Empty);
        CloseAddModal();
    }

    /// <summary>
    /// Applies any pending avatar change (manual upload, fetched favicon, or removal)
    /// to the supplier record. Callers capture the resulting bytes via
    /// ReadSupplierAvatarBytes if they need to include the change in an undo action.
    /// Manual upload wins over a pending favicon if both somehow exist.
    /// </summary>
    private async Task ApplyPendingAvatarChangeAsync(Supplier supplier)
    {
        var manager = App.CompanyManager;
        if (manager == null) return;

        try
        {
            if (_pendingAvatarSourcePath != null)
                await manager.SetSupplierAvatarAsync(supplier, _pendingAvatarSourcePath);
            else if (_pendingFaviconBytes != null)
                await manager.SetSupplierAvatarFromBytesAsync(supplier, _pendingFaviconBytes);
            else if (_shouldRemoveAvatarOnSave)
                await manager.RemoveSupplierAvatarAsync(supplier);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.UI, "Supplier.ApplyAvatarChange");
        }
    }

    #endregion

    #region Edit Supplier

    public void OpenEditModal(SupplierDisplayItem? item)
    {
        if (item == null) return;

        var companyData = App.CompanyManager?.CompanyData;
        var supplier = companyData?.Suppliers.FirstOrDefault(s => s.Id == item.Id);
        if (supplier == null) return;

        _editingSupplier = supplier;
        ModalId = supplier.Id;
        ModalSupplierName = supplier.Name;
        ModalEmail = supplier.Email;
        ModalPhone = supplier.Phone;

        // Load the existing avatar BEFORE setting ModalWebsite, that way the
        // OnModalWebsiteChanged hook sees HasModalAvatar=true and skips the favicon
        // fetch instead of racing to overwrite the existing avatar.
        // _originalHasAvatar tracks the persisted state for change detection;
        // HasModalAvatar drives the *visual* and is only set when the bitmap actually
        // decoded, otherwise the UI would show a blank Image instead of falling back
        // to initials. (If decode fails and the supplier has a website, the favicon
        // hook will then auto-fetch a replacement, which is graceful recovery.)
        _pendingAvatarSourcePath = null;
        _pendingFaviconBytes = null;
        _shouldRemoveAvatarOnSave = false;
        _originalHasAvatar = !string.IsNullOrEmpty(supplier.AvatarFileName);
        HasModalAvatar = false;
        ModalAvatarSource = null;
        var existingAvatarPath = App.CompanyManager?.GetSupplierAvatarPath(supplier);
        if (existingAvatarPath != null)
        {
            try
            {
                ModalAvatarSource = new Bitmap(existingAvatarPath);
                HasModalAvatar = true;
            }
            catch { ModalAvatarSource = null; }
        }
        OnPropertyChanged(nameof(ModalInitialsPreview));

        ModalWebsite = supplier.Website;
        ModalStreetAddress = supplier.Address.Street;
        ModalCity = supplier.Address.City;
        ModalStateProvince = supplier.Address.State;
        ModalPostalCode = supplier.Address.ZipCode;
        ModalCountry = supplier.Address.Country;
        ModalNotes = supplier.Notes;
        RefreshContractorCountry();
        ModalIsContractor = supplier.IsContractor;
        ModalContractorKind = supplier.ContractorKind;
        ModalTaxGivenName = supplier.TaxGivenName;
        ModalTaxSurname = supplier.TaxSurname;
        ModalTaxLegalName = supplier.TaxLegalName;
        ModalTaxNumber = supplier.TaxNumber;
        India.Load(supplier, companyData?.Settings.Company);
        Bir.Load(supplier);
        ModalIsSingaporeCustoms = supplier.IsSingaporeCustoms;

        _original = Capture();

        ModalError = null;
        IsEditModalOpen = true;
    }

    public void CloseEditModal()
    {
        IsEditModalOpen = false;
        _editingSupplier = null;
        ClearModalFields();
    }

    /// <summary>
    /// Requests to close the Edit modal, showing confirmation if changes were made.
    /// </summary>
    public async Task RequestCloseEditModalAsync()
    {
        if (HasEditModalChanges)
        {
            if (!await ConfirmDiscardEditsAsync())
                return;
        }

        CloseEditModal();
    }

    public async Task SaveEditedSupplierAsync()
    {
        if (!ValidateModal() || _editingSupplier == null) return;

        var companyData = App.CompanyManager?.CompanyData;
        if (companyData == null) return;

        var oldId = _editingSupplier.Id;
        var oldName = _editingSupplier.Name;
        var oldEmail = _editingSupplier.Email;
        var oldPhone = _editingSupplier.Phone;
        var oldWebsite = _editingSupplier.Website;
        var oldAddress = new Address
        {
            Street = _editingSupplier.Address.Street,
            City = _editingSupplier.Address.City,
            State = _editingSupplier.Address.State,
            ZipCode = _editingSupplier.Address.ZipCode,
            Country = _editingSupplier.Address.Country
        };
        var oldNotes = _editingSupplier.Notes;
        var oldIsContractor = _editingSupplier.IsContractor;
        var oldKind = _editingSupplier.ContractorKind;
        var oldGivenName = _editingSupplier.TaxGivenName;
        var oldSurname = _editingSupplier.TaxSurname;
        var oldLegalName = _editingSupplier.TaxLegalName;
        var oldTaxNumber = _editingSupplier.TaxNumber;
        var oldIndia = Copy(_editingSupplier.India);
        var oldBir = _editingSupplier.Philippines;
        var oldCustoms = _editingSupplier.IsSingaporeCustoms;

        var newId = ModalId.Trim();
        var newName = ModalSupplierName.Trim();
        var newEmail = string.IsNullOrWhiteSpace(ModalEmail) ? string.Empty : ModalEmail.Trim();
        var newPhone = string.IsNullOrWhiteSpace(ModalPhone) ? string.Empty : ModalPhone.Trim();
        var newWebsite = string.IsNullOrWhiteSpace(ModalWebsite) ? string.Empty : ModalWebsite.Trim();
        var newAddress = new Address
        {
            Street = string.IsNullOrWhiteSpace(ModalStreetAddress) ? string.Empty : ModalStreetAddress.Trim(),
            City = string.IsNullOrWhiteSpace(ModalCity) ? string.Empty : ModalCity.Trim(),
            State = string.IsNullOrWhiteSpace(ModalStateProvince) ? string.Empty : ModalStateProvince.Trim(),
            ZipCode = string.IsNullOrWhiteSpace(ModalPostalCode) ? string.Empty : ModalPostalCode.Trim(),
            Country = string.IsNullOrWhiteSpace(ModalCountry) ? string.Empty : ModalCountry.Trim()
        };
        var newNotes = string.IsNullOrWhiteSpace(ModalNotes) ? string.Empty : ModalNotes.Trim();
        var newIsContractor = ModalIsContractor;
        var newKind = ModalContractorKind;
        var newGivenName = ModalTaxGivenName.Trim();
        var newSurname = ModalTaxSurname.Trim();
        var newLegalName = ModalTaxLegalName.Trim();
        var newTaxNumber = NormalizedTaxNumber;
        var newIndia = IsIndia ? India.ToSave() : Copy(oldIndia);
        var newBir = IsBirCompany ? Bir.ToSave() : oldBir;
        var newCustoms = IsSingaporeGstCompany ? ModalIsSingaporeCustoms : oldCustoms;

        // Check if anything actually changed
        var hasIdChange = oldId != newId;
        var hasFieldChanges = hasIdChange ||
                         oldName != newName ||
                         oldEmail != newEmail ||
                         oldPhone != newPhone ||
                         oldWebsite != newWebsite ||
                         oldAddress.Street != newAddress.Street ||
                         oldAddress.City != newAddress.City ||
                         oldAddress.State != newAddress.State ||
                         oldAddress.ZipCode != newAddress.ZipCode ||
                         oldAddress.Country != newAddress.Country ||
                         oldNotes != newNotes ||
                         oldIsContractor != newIsContractor ||
                         oldKind != newKind ||
                         oldGivenName != newGivenName ||
                         oldSurname != newSurname ||
                         oldLegalName != newLegalName ||
                         oldTaxNumber != newTaxNumber ||
                         oldIndia != newIndia ||
                         oldBir != newBir ||
                         oldCustoms != newCustoms;

        var hasAvatarChanges = _pendingAvatarSourcePath != null
                            || _pendingFaviconBytes != null
                            || _shouldRemoveAvatarOnSave;

        // If nothing changed, just close the modal without recording an action
        if (!hasFieldChanges && !hasAvatarChanges)
        {
            CloseEditModal();
            return;
        }

        // Snapshot the avatar bytes BEFORE applying the change so undo can write them
        // back; capture again AFTER so redo restores the new state.
        byte[]? oldAvatarBytes = null;
        byte[]? newAvatarBytes = null;
        if (hasAvatarChanges)
        {
            oldAvatarBytes = App.CompanyManager?.ReadSupplierAvatarBytes(_editingSupplier);
            await ApplyPendingAvatarChangeAsync(_editingSupplier);
            newAvatarBytes = App.CompanyManager?.ReadSupplierAvatarBytes(_editingSupplier);
        }

        if (!hasFieldChanges)
        {
            // Only the avatar changed, record a dedicated undo entry so the user
            // can revert just the image change.
            var supplierForAvatarUndo = _editingSupplier;
            var photo = new Dictionary<string, FieldChange>();
            HistoryFields.Picture(photo, "Photo", oldAvatarBytes, newAvatarBytes);
            HistoryFields.Note(photo);
            App.UndoRedoManager.RecordAction(new DelegateAction(
                $"Change supplier '{supplierForAvatarUndo.Name}' photo",
                () =>
                {
                    App.CompanyManager?.RestoreSupplierAvatar(supplierForAvatarUndo, oldAvatarBytes);
                    companyData.MarkAsModified();
                    SupplierSaved?.Invoke(this, EventArgs.Empty);
                },
                () =>
                {
                    App.CompanyManager?.RestoreSupplierAvatar(supplierForAvatarUndo, newAvatarBytes);
                    companyData.MarkAsModified();
                    SupplierSaved?.Invoke(this, EventArgs.Empty);
                }));

            companyData.MarkAsModified();
            SupplierSaved?.Invoke(this, EventArgs.Empty);
            CloseEditModal();
            return;
        }

        var supplierToEdit = _editingSupplier;
        var changes = new Dictionary<string, FieldChange>();
        if (hasIdChange) changes["ID"] = new FieldChange { OldValue = oldId, NewValue = newId };
        if (oldName != newName) changes["Name"] = new FieldChange { OldValue = oldName, NewValue = newName };
        if (oldEmail != newEmail) changes["Email"] = new FieldChange { OldValue = oldEmail, NewValue = newEmail };
        if (oldPhone != newPhone) changes["Phone"] = new FieldChange { OldValue = oldPhone, NewValue = newPhone };
        if (oldWebsite != newWebsite) changes["Website"] = new FieldChange { OldValue = oldWebsite, NewValue = newWebsite };
        var oldAddr = $"{oldAddress.Street}, {oldAddress.City}, {oldAddress.State} {oldAddress.ZipCode}".Trim(' ', ',');
        var newAddr = $"{newAddress.Street}, {newAddress.City}, {newAddress.State} {newAddress.ZipCode}".Trim(' ', ',');
        if (oldAddr != newAddr) changes["Address"] = new FieldChange { OldValue = oldAddr, NewValue = newAddr };
        if (oldNotes != newNotes) changes["Notes"] = new FieldChange { OldValue = oldNotes, NewValue = newNotes };
        if (oldIsContractor != newIsContractor) changes["Contractor"] = new FieldChange { OldValue = oldIsContractor.ToString(), NewValue = newIsContractor.ToString() };
        if (oldKind != newKind) changes["Contractor type"] = new FieldChange { OldValue = oldKind.ToString(), NewValue = newKind.ToString() };
        if (oldGivenName != newGivenName) changes["Tax first name"] = new FieldChange { OldValue = oldGivenName, NewValue = newGivenName };
        if (oldSurname != newSurname) changes["Tax last name"] = new FieldChange { OldValue = oldSurname, NewValue = newSurname };
        if (oldLegalName != newLegalName) changes["Tax legal name"] = new FieldChange { OldValue = oldLegalName, NewValue = newLegalName };
        if (oldTaxNumber != newTaxNumber) changes["Tax number"] = new FieldChange { OldValue = MaskedTaxNumber(oldTaxNumber), NewValue = MaskedTaxNumber(newTaxNumber) };
        if (oldIndia?.GstStatus != newIndia?.GstStatus) changes["GST status"] = new FieldChange { OldValue = oldIndia?.GstStatus.ToString() ?? "", NewValue = newIndia?.GstStatus.ToString() ?? "" };
        if (oldIndia?.Gstin != newIndia?.Gstin) changes["GSTIN"] = new FieldChange { OldValue = oldIndia?.Gstin ?? "", NewValue = newIndia?.Gstin ?? "" };
        if (oldIndia?.ReverseCharge != newIndia?.ReverseCharge) changes["Reverse charge"] = new FieldChange { OldValue = oldIndia?.ReverseCharge?.ToString() ?? "", NewValue = newIndia?.ReverseCharge?.ToString() ?? "" };
        if (oldIndia?.Pan != newIndia?.Pan) changes["PAN"] = new FieldChange { OldValue = MaskedTaxNumber(oldIndia?.Pan ?? ""), NewValue = MaskedTaxNumber(newIndia?.Pan ?? "") };
        if (oldIndia?.DeductTds != newIndia?.DeductTds || oldIndia?.TdsPayment != newIndia?.TdsPayment)
            changes["TDS"] = new FieldChange { OldValue = oldIndia?.DeductTds == true ? oldIndia.TdsPayment?.ToString() ?? "" : "", NewValue = newIndia?.DeductTds == true ? newIndia.TdsPayment?.ToString() ?? "" : "" };
        if (oldIndia?.LowerRate != newIndia?.LowerRate) changes["Lower TDS certificate"] = new FieldChange { OldValue = oldIndia?.LowerRate?.Number ?? "", NewValue = newIndia?.LowerRate?.Number ?? "" };
        if (oldBir != newBir) changes["Withholding tax"] = new FieldChange { OldValue = BirHistory(oldBir), NewValue = BirHistory(newBir) };
        if (oldCustoms != newCustoms) changes["Singapore Customs"] = new FieldChange { OldValue = oldCustoms ? "Yes" : "", NewValue = newCustoms ? "Yes" : "" };
        if (hasAvatarChanges) HistoryFields.Picture(changes, "Photo", oldAvatarBytes, newAvatarBytes);
        if (changes.Count > 0) App.EventLogService?.SetPendingChanges(changes);

        // Apply the Id rename FIRST so a failure doesn't leave the entity with new field values but the old Id. Validation already prevents conflicts; this ordering is defense-in-depth.
        if (hasIdChange)
        {
            try
            {
                App.CompanyManager?.ChangeSupplierId(supplierToEdit, newId);
            }
            catch (Exception ex)
            {
                App.ErrorLogger?.LogError(ex, ErrorCategory.Validation, "Supplier.ChangeId");
                ModalIdError = ex.Message;
                return;
            }
        }

        supplierToEdit.Name = newName;
        supplierToEdit.Email = newEmail;
        supplierToEdit.Phone = newPhone;
        supplierToEdit.Website = newWebsite;
        supplierToEdit.Address = newAddress;
        supplierToEdit.Notes = newNotes;
        supplierToEdit.IsContractor = newIsContractor;
        supplierToEdit.ContractorKind = newKind;
        supplierToEdit.TaxGivenName = newGivenName;
        supplierToEdit.TaxSurname = newSurname;
        supplierToEdit.TaxLegalName = newLegalName;
        supplierToEdit.TaxNumber = newTaxNumber;
        supplierToEdit.India = Copy(newIndia);
        supplierToEdit.Philippines = newBir;
        supplierToEdit.IsSingaporeCustoms = newCustoms;
        supplierToEdit.UpdatedAt = DateTime.UtcNow;

        companyData.MarkAsModified();

        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Edit supplier '{newName}'",
            () => {
                if (hasIdChange) App.CompanyManager?.ChangeSupplierId(supplierToEdit, oldId);
                supplierToEdit.Name = oldName; supplierToEdit.Email = oldEmail; supplierToEdit.Phone = oldPhone; supplierToEdit.Website = oldWebsite; supplierToEdit.Address = oldAddress; supplierToEdit.Notes = oldNotes;
                supplierToEdit.IsContractor = oldIsContractor; supplierToEdit.ContractorKind = oldKind; supplierToEdit.TaxGivenName = oldGivenName; supplierToEdit.TaxSurname = oldSurname; supplierToEdit.TaxLegalName = oldLegalName; supplierToEdit.TaxNumber = oldTaxNumber;
                supplierToEdit.India = Copy(oldIndia);
                supplierToEdit.Philippines = oldBir;
                supplierToEdit.IsSingaporeCustoms = oldCustoms;
                if (hasAvatarChanges) App.CompanyManager?.RestoreSupplierAvatar(supplierToEdit, oldAvatarBytes);
                companyData.MarkAsModified(); SupplierSaved?.Invoke(this, EventArgs.Empty);
            },
            () => {
                if (hasIdChange) App.CompanyManager?.ChangeSupplierId(supplierToEdit, newId);
                supplierToEdit.Name = newName; supplierToEdit.Email = newEmail; supplierToEdit.Phone = newPhone; supplierToEdit.Website = newWebsite; supplierToEdit.Address = newAddress; supplierToEdit.Notes = newNotes;
                supplierToEdit.IsContractor = newIsContractor; supplierToEdit.ContractorKind = newKind; supplierToEdit.TaxGivenName = newGivenName; supplierToEdit.TaxSurname = newSurname; supplierToEdit.TaxLegalName = newLegalName; supplierToEdit.TaxNumber = newTaxNumber;
                supplierToEdit.India = Copy(newIndia);
                supplierToEdit.Philippines = newBir;
                supplierToEdit.IsSingaporeCustoms = newCustoms;
                if (hasAvatarChanges) App.CompanyManager?.RestoreSupplierAvatar(supplierToEdit, newAvatarBytes);
                companyData.MarkAsModified(); SupplierSaved?.Invoke(this, EventArgs.Empty);
            }));

        SupplierSaved?.Invoke(this, EventArgs.Empty);
        CloseEditModal();
    }

    #endregion

    #region Delete Supplier

    public async void OpenDeleteConfirm(SupplierDisplayItem? item)
    {
        try
        {
            if (item == null) return;

            var companyData = App.CompanyManager?.CompanyData;
            if (companyData == null) return;

            if (await BlockIfInUseAsync(
                    usages => "This supplier cannot be deleted because it is referenced by one or more: {0}.".TranslateFormat(usages),
                    (companyData.Products.Any(p => p.SupplierId == item.Id), "Product".Translate()),
                    (companyData.Expenses.Any(e => e.SupplierId == item.Id), "Expense".Translate()),
                    (companyData.PurchaseOrders.Any(po => po.SupplierId == item.Id), "Purchase Order".Translate()),
                    (companyData.Returns.Any(r => r.SupplierId == item.Id), "Return".Translate()),
                    (RecurringTransactionService.IsSupplierInUse(companyData, item.Id), "Recurring Expense".Translate())))
                return;

            if (!await ConfirmDeleteAsync("Delete Supplier".Translate(),
                    "Are you sure you want to delete this supplier?\n\n{0}".TranslateFormat(item.Name)))
                return;

            var supplier = companyData.Suppliers.FirstOrDefault(s => s.Id == item.Id);
            if (supplier == null) return;

            // Snapshot the avatar bytes before deleting so undo can restore the file with the
            // record, then remove the file so a deleted supplier's image isn't kept in the .argo archive.
            var avatarBytes = App.CompanyManager?.ReadSupplierAvatarBytes(supplier);
            if (App.CompanyManager != null && !string.IsNullOrEmpty(supplier.AvatarFileName))
            {
                try { await App.CompanyManager.RemoveSupplierAvatarAsync(supplier); }
                catch (Exception ex) { App.ErrorLogger?.LogWarning($"Failed to remove supplier avatar on delete: {ex.Message}", "Supplier.Delete"); }
            }

            RemoveWithUndo(companyData, companyData.Suppliers, supplier, $"Delete supplier '{supplier.Name}'",
                () => SupplierDeleted?.Invoke(this, EventArgs.Empty),
                onRemove: () =>
                {
                    // Only a redo finds the file back; the first removal deleted it above.
                    if (!string.IsNullOrEmpty(supplier.AvatarFileName))
                        App.CompanyManager?.RestoreSupplierAvatar(supplier, null);
                },
                onRestore: () =>
                {
                    if (avatarBytes != null)
                        App.CompanyManager?.RestoreSupplierAvatar(supplier, avatarBytes);
                });
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.UI, "Supplier.OpenDeleteConfirm");
        }
    }

    #endregion

    #region Filter Modal

    [RelayCommand]
    public void OpenFilterModal()
    {
        UpdateCountryOptions();
        Filters.Capture();
        IsFilterModalOpen = true;
    }

    private void CloseFilterModal() => IsFilterModalOpen = false;

    /// <summary>
    /// Closes the filter modal, asking first and putting the filters back if they were changed.
    /// </summary>
    [RelayCommand]
    public async Task RequestCloseFilterModalAsync()
    {
        if (await Filters.ConfirmDiscardAsync(ConfirmDiscardFiltersAsync))
            CloseFilterModal();
    }

    /// <summary>How many filters are applied, for the page's Filter button.</summary>
    public int ActiveFilterCount { get; private set; }

    [RelayCommand]
    public void ApplyFilters()
    {
        ActiveFilterCount = Filters.ActiveCount;
        FiltersApplied?.Invoke(this, EventArgs.Empty);
        CloseFilterModal();
    }

    [RelayCommand]
    public void ClearFilters()
    {
        Filters.Reset();
        ActiveFilterCount = 0;
        FiltersCleared?.Invoke(this, EventArgs.Empty);
        CloseFilterModal();
    }

    private void UpdateCountryOptions()
    {
        var addresses = App.CompanyManager?.CompanyData?.Suppliers.Select(s => s.Address) ?? Enumerable.Empty<Address>();
        OptionLoader.Fill(CountryOptions, OptionLoader.Countries(addresses), "All");
    }

    #endregion

    #region Property Changed Handlers

    partial void OnModalSupplierNameChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            ModalSupplierNameError = null;
        }
        OnPropertyChanged(nameof(ModalInitialsPreview));
    }

    partial void OnModalEmailChanged(string value)
    {
        // Clear error when user modifies the field
        ModalEmailError = null;
    }

    partial void OnModalPhoneChanged(string value)
    {
        // Clear error when user modifies the field
        ModalPhoneError = null;
    }

    #endregion

    #region Helpers

    private void ClearModalFields()
    {
        // Cancel and dispose any in-flight favicon fetch from a previous open of the modal.
        var fetchInFlight = _faviconCts;
        if (fetchInFlight != null)
        {
            fetchInFlight.Cancel();
            fetchInFlight.Dispose();
        }
        _faviconCts = null;

        ModalId = string.Empty;
        ModalIdError = null;
        ModalSupplierName = string.Empty;
        ModalEmail = string.Empty;
        ModalPhone = string.Empty;
        ModalWebsite = string.Empty;
        ModalStreetAddress = string.Empty;
        ModalCity = string.Empty;
        ModalStateProvince = string.Empty;
        ModalPostalCode = string.Empty;
        ModalCountry = string.Empty;
        ModalNotes = string.Empty;
        ModalIsContractor = false;
        ModalContractorKind = ContractorKind.Person;
        ModalTaxGivenName = string.Empty;
        ModalTaxSurname = string.Empty;
        ModalTaxLegalName = string.Empty;
        ModalTaxNumber = string.Empty;
        India.Clear();
        Bir.Clear();
        ModalIsSingaporeCustoms = false;
        ModalError = null;
        ModalSupplierNameError = null;
        ModalEmailError = null;
        ModalPhoneError = null;

        ModalAvatarSource = null;
        HasModalAvatar = false;
        _pendingAvatarSourcePath = null;
        _pendingFaviconBytes = null;
        _shouldRemoveAvatarOnSave = false;
        _originalHasAvatar = false;
        OnPropertyChanged(nameof(ModalInitialsPreview));
    }

    private bool ValidateModal()
    {
        ModalError = null;
        ModalIdError = null;
        ModalSupplierNameError = null;
        ModalEmailError = null;
        ModalPhoneError = null;
        var isValid = true;

        var companyDataForId = App.CompanyManager?.CompanyData;
        if (companyDataForId != null)
        {
            var trimmedId = ModalId.Trim();
            if (_editingSupplier != null && string.IsNullOrEmpty(trimmedId))
            {
                ModalIdError = "ID cannot be empty.".Translate();
                isValid = false;
            }
            else if (!string.IsNullOrEmpty(trimmedId))
            {
                var existingWithSameId = companyDataForId.Suppliers.Any(s =>
                    s.Id == trimmedId &&
                    (_editingSupplier == null || !ReferenceEquals(s, _editingSupplier)));
                if (existingWithSameId)
                {
                    ModalIdError = "A supplier with this ID already exists.".Translate();
                    isValid = false;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(ModalSupplierName))
        {
            ModalSupplierNameError = "Supplier name is required.".Translate();
            isValid = false;
        }
        else
        {
            var companyData = App.CompanyManager?.CompanyData;
            var existingWithSameName = companyData?.Suppliers.Any(s =>
                s.Name.Equals(ModalSupplierName.Trim(), StringComparison.OrdinalIgnoreCase) &&
                (_editingSupplier == null || s.Id != _editingSupplier.Id)) ?? false;

            if (existingWithSameName)
            {
                ModalSupplierNameError = "A supplier with this name already exists.".Translate();
                isValid = false;
            }
        }

        if (!string.IsNullOrWhiteSpace(ModalEmail) && !DataValidator.IsValidOrUnchangedEmail(ModalEmail, _editingSupplier?.Email))
        {
            ModalEmailError = "Please enter a valid email address.".Translate();
            isValid = false;
        }

        if (!PhoneInput.IsFullPhoneComplete(ModalPhone))
        {
            ModalPhoneError = "Please enter a complete phone number.".Translate();
            isValid = false;
        }

        if (IsIndia && !India.Validate())
        {
            ModalError = India.FirstError;
            isValid = false;
        }

        if (IsBirCompany && !Bir.Validate())
        {
            ModalError = Bir.FirstError;
            isValid = false;
        }

        return isValid;
    }

    #endregion
}
