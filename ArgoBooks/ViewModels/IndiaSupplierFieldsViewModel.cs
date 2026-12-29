using System.Globalization;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Validation;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The supplier window's GST and TDS sections for an Indian company: GST status, GSTIN, reverse charge, PAN and TDS.</summary>
public partial class IndiaSupplierFieldsViewModel : ObservableObject
{
    public const string CertificateNumberMessage = "Enter the certificate number.";
    public const string CertificateRateMessage = "Enter a rate from 0 to 100.";
    public const string CertificateDatesMessage = "Valid to can't be before Valid from.";
    public const string CertificateUpToMessage = "Enter an amount, or leave it empty.";

    private bool _mustDeduct;
    private SupplierIndia? _original;

    public IReadOnlyList<IndiaChoice<GstStatus>> Statuses { get; } = IndiaFieldText.SupplierStatuses();

    public IReadOnlyList<IndiaChoice<ReverseChargeSupply>> ReverseChargeKinds { get; } = IndiaFieldText.ReverseChargeKinds();

    public IReadOnlyList<IndiaChoice<TdsPayment>> Payments { get; } = IndiaFieldText.TdsPayments();

    public IndiaSupplierFieldsViewModel()
    {
        SelectedStatus = StatusFor(GstStatus.Unregistered);
    }

    #region GST

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowGstin))]
    private IndiaChoice<GstStatus>? _selectedStatus;

    public bool ShowGstin => SelectedStatus is { } status && IndiaFieldText.HasGstin(status.Value);

    [ObservableProperty]
    private string _gstin = "";

    [ObservableProperty]
    private string? _gstinCheck;

    [ObservableProperty]
    private string? _gstinError;

    [ObservableProperty]
    private bool _reverseCharge;

    [ObservableProperty]
    private IndiaChoice<ReverseChargeSupply>? _selectedReverseCharge;

    partial void OnGstinChanged(string value)
    {
        var line = IndiaFieldText.Gstin(value);
        GstinCheck = line.Check;
        GstinError = line.Error;
        // A GSTIN is built on its holder's PAN, so typing one fills an empty PAN box.
        if (line.IsValid && line.Pan != null && string.IsNullOrWhiteSpace(Pan))
            Pan = line.Pan;
    }

    partial void OnReverseChargeChanged(bool value)
    {
        if (value && SelectedReverseCharge == null)
            SelectedReverseCharge = ReverseChargeKinds[0];
    }

    #endregion

    #region TDS

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PanHolder), nameof(RateText), nameof(ShowNoPanWarning))]
    private string _pan = "";

    public string? PanHolder => IndiaFieldText.PanHolder(Pan);

    [ObservableProperty]
    private string? _panError;

    /// <summary>Whether the company deducts TDS from supplier payments this year; otherwise the section shows one grey line.</summary>
    public bool ShowTdsChoice => _mustDeduct;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTdsDetails), nameof(ShowNoPanWarning))]
    private bool _deductTds;

    public bool ShowTdsDetails => ShowTdsChoice && DeductTds;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RateText))]
    private IndiaChoice<TdsPayment>? _selectedPayment;

    public string RateText => SelectedPayment is { } payment ? IndiaFieldText.TdsRate(payment.Value, Pan) : "";

    public bool ShowNoPanWarning => ShowTdsDetails && string.IsNullOrWhiteSpace(Pan);

    partial void OnPanChanged(string value)
    {
        // A part-typed PAN isn't wrong yet, so the message waits for all 10 characters or the save.
        PanError = IndianIds.Clean(value).Length >= 10 && !IndianIds.IsPan(value) ? IndianIds.PanMessage.Translate() : null;
    }

    partial void OnDeductTdsChanged(bool value)
    {
        if (value && SelectedPayment == null)
            SelectedPayment = Payments[0];
    }

    #endregion

    #region Lower rate certificate

    [ObservableProperty]
    private bool _hasLowerRate;

    [ObservableProperty]
    private string _certificateNumber = "";

    [ObservableProperty]
    private string? _certificateNumberError;

    [ObservableProperty]
    private string _certificateRateText = "";

    [ObservableProperty]
    private string? _certificateRateError;

    [ObservableProperty]
    private DateTimeOffset? _validFrom;

    [ObservableProperty]
    private DateTimeOffset? _validTo;

    [ObservableProperty]
    private string? _validToError;

    [ObservableProperty]
    private string _upToText = "";

    [ObservableProperty]
    private string? _upToError;

    partial void OnCertificateNumberChanged(string value) => CertificateNumberError = null;

    partial void OnCertificateRateTextChanged(string value) => CertificateRateError = null;

    partial void OnValidFromChanged(DateTimeOffset? value) => ValidToError = null;

    partial void OnValidToChanged(DateTimeOffset? value) => ValidToError = null;

    partial void OnUpToTextChanged(string value) => UpToError = null;

    #endregion

    /// <summary>Fills the sections from a saved supplier, or empties them for a new one, for a company whose TDS duty follows <paramref name="company"/>.</summary>
    public void Load(Supplier? supplier, CompanyInfo? company)
    {
        _mustDeduct = company != null && IndiaTds.MustDeduct(company);
        OnPropertyChanged(nameof(ShowTdsChoice));
        OnPropertyChanged(nameof(ShowTdsDetails));
        OnPropertyChanged(nameof(ShowNoPanWarning));
        Clear();

        var india = supplier?.India;
        if (india != null)
        {
            SelectedStatus = StatusFor(india.GstStatus);
            Pan = india.Pan ?? "";
            Gstin = india.Gstin ?? "";
            SelectedReverseCharge = india.ReverseCharge is { } kind ? ReverseChargeKinds.FirstOrDefault(k => k.Value == kind) : null;
            ReverseCharge = india.ReverseCharge != null;
            SelectedPayment = india.TdsPayment is { } payment ? Payments.FirstOrDefault(p => p.Value == payment) : null;
            DeductTds = india.DeductTds;
            if (india.LowerRate is { } certificate)
            {
                HasLowerRate = true;
                CertificateNumber = certificate.Number;
                CertificateRateText = certificate.Rate.ToString("0.####", CultureInfo.InvariantCulture);
                ValidFrom = certificate.ValidFrom is { } from ? new DateTimeOffset(from.Date) : null;
                ValidTo = certificate.ValidTo is { } to ? new DateTimeOffset(to.Date) : null;
                UpToText = certificate.UpTo is { } upTo ? IndiaFieldText.Rupees(upTo) : "";
            }
        }

        _original = ToSave();
    }

    /// <summary>Empties every field, keeping whether the company deducts TDS.</summary>
    public void Clear()
    {
        SelectedStatus = StatusFor(GstStatus.Unregistered);
        Gstin = "";
        GstinCheck = null;
        GstinError = null;
        ReverseCharge = false;
        SelectedReverseCharge = null;
        Pan = "";
        PanError = null;
        DeductTds = false;
        SelectedPayment = null;
        HasLowerRate = false;
        CertificateNumber = "";
        CertificateRateText = "";
        ValidFrom = null;
        ValidTo = null;
        UpToText = "";
        CertificateNumberError = null;
        CertificateRateError = null;
        ValidToError = null;
        UpToError = null;
        _original = null;
    }

    /// <summary>Whether the sections differ from how they opened.</summary>
    public bool HasChanges => ToSave() != _original;

    /// <summary>Shows every problem that stops the supplier saving, and returns false when there is one.</summary>
    public bool Validate()
    {
        var valid = true;

        PanError = null;
        if (!string.IsNullOrWhiteSpace(Pan) && !IndianIds.IsPan(Pan))
        {
            PanError = IndianIds.PanMessage.Translate();
            valid = false;
        }

        if (ShowGstin)
        {
            var line = IndiaFieldText.Gstin(Gstin);
            if (string.IsNullOrWhiteSpace(Gstin))
            {
                GstinError = IndiaFieldText.MissingGstinMessage.Translate();
                valid = false;
            }
            else if (!line.IsValid)
            {
                GstinError = line.Error;
                valid = false;
            }
        }

        if (ShowTdsDetails && HasLowerRate)
        {
            CertificateNumberError = string.IsNullOrWhiteSpace(CertificateNumber) ? CertificateNumberMessage.Translate() : null;
            CertificateRateError = ParseRate(CertificateRateText) is { } rate && rate is >= 0 and <= 100 ? null : CertificateRateMessage.Translate();
            ValidToError = ValidFrom is { } from && ValidTo is { } to && to.Date < from.Date ? CertificateDatesMessage.Translate() : null;
            UpToError = !string.IsNullOrWhiteSpace(UpToText) && IndiaFieldText.ParseRupees(UpToText) == null ? CertificateUpToMessage.Translate() : null;
            valid &= CertificateNumberError == null && CertificateRateError == null && ValidToError == null && UpToError == null;
        }

        return valid;
    }

    /// <summary>The first problem <see cref="Validate"/> found, for the window's footer.</summary>
    public string? FirstError => PanError ?? (ShowGstin ? GstinError : null) ?? CertificateNumberError ?? CertificateRateError ?? ValidToError ?? UpToError;

    /// <summary>The India details to store on the supplier, or null when nothing differs from an unregistered supplier with no TDS.</summary>
    public SupplierIndia? ToSave()
    {
        // While the company doesn't deduct TDS, the hidden TDS details stay as they were, ready for a year when it does.
        var keepTds = !ShowTdsChoice || DeductTds;
        var status = SelectedStatus?.Value ?? GstStatus.Unregistered;
        var saved = new SupplierIndia
        {
            GstStatus = status,
            Gstin = IndiaFieldText.HasGstin(status) && !string.IsNullOrWhiteSpace(Gstin) ? IndianIds.Clean(Gstin) : null,
            ReverseCharge = ReverseCharge ? SelectedReverseCharge?.Value ?? ReverseChargeKinds[0].Value : null,
            Pan = string.IsNullOrWhiteSpace(Pan) ? null : IndianIds.Clean(Pan),
            DeductTds = ShowTdsChoice && DeductTds,
            TdsPayment = keepTds ? SelectedPayment?.Value : null,
            LowerRate = keepTds && HasLowerRate ? Certificate() : null
        };
        return saved == new SupplierIndia() ? null : saved;
    }

    private LowerTdsCertificate Certificate() => new()
    {
        Number = CertificateNumber.Trim(),
        Rate = ParseRate(CertificateRateText) ?? 0,
        ValidFrom = ValidFrom?.Date,
        ValidTo = ValidTo?.Date,
        UpTo = IndiaFieldText.ParseRupees(UpToText)
    };

    private static decimal? ParseRate(string? text)
    {
        var trimmed = (text ?? "").Replace("%", "").Trim();
        return decimal.TryParse(trimmed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate) ? rate : null;
    }

    private IndiaChoice<GstStatus> StatusFor(GstStatus status) => Statuses.FirstOrDefault(s => s.Value == status) ?? Statuses[1];
}
