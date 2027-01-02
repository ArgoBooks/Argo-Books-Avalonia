using System.Globalization;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A DIAN numbering resolution: the range DIAN authorised for invoices or support documents, copied from the resolution the business got through MUISCA.</summary>
public partial class DianResolutionModalViewModel : ViewModelBase
{
    private Action<DianResolution>? _put;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    public IReadOnlyList<string> DocumentChoices { get; } =
        ["Electronic sales invoices".Translate(), "Support documents for purchases from non-invoicers".Translate()];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInvoice))]
    private int _documentIndex;

    public bool IsInvoice => DocumentIndex == 0;

    [ObservableProperty]
    private string _number = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _date;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RangeLine))]
    private string _prefix = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RangeLine))]
    private string _from = "1";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RangeLine))]
    private string _to = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RangeLine))]
    private DateTimeOffset? _validFrom;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RangeLine))]
    private DateTimeOffset? _validTo;

    [ObservableProperty]
    private string _technicalKey = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RangeLine))]
    private string _next = "1";

    [ObservableProperty]
    private string _error = string.Empty;

    /// <summary>What a resolution read from Dataico still needs, empty once the business has confirmed it.</summary>
    [ObservableProperty]
    private string _confirmLine = string.Empty;

    /// <summary>What the range allows, such as "FEHL1 to FEHL5000, 3,713 numbers left, until 2 March 2028."</summary>
    public string RangeLine
    {
        get
        {
            if (!long.TryParse(From, out long from) || !long.TryParse(To, out long to) || to < from || ValidTo is not { } until)
                return string.Empty;
            long next = long.TryParse(Next, out long n) ? n : from;
            if (!long.TryParse(Next, out _))
                return "{0}{1} to {0}{2}, until {3}.".TranslateFormat(Prefix.Trim().ToUpperInvariant(), from, to, PayrollDateText.LongDate(until.Date));
            return "{0}{1} to {0}{2}: {3} numbers left, until {4}.".TranslateFormat(Prefix.Trim().ToUpperInvariant(), from, to,
                Math.Max(0, to - next + 1).ToString("N0", CultureInfo.CurrentCulture), PayrollDateText.LongDate(until.Date));
        }
    }

    /// <summary>Opens the window on a resolution, or empty for a new one; a saved resolution goes to <paramref name="put"/>.</summary>
    public void Open(DianResolution? resolution, Action<DianResolution> put)
    {
        _put = put;
        Title = resolution == null ? "Add a numbering resolution".Translate() : "Numbering resolution {0}".TranslateFormat(resolution.Number);
        DocumentIndex = resolution?.Document == DianResolutionKind.SupportDocument ? 1 : 0;
        Number = resolution?.Number ?? string.Empty;
        Date = Known(resolution?.Date);
        Prefix = resolution?.Prefix ?? string.Empty;
        From = (resolution?.From ?? 1).ToString(CultureInfo.InvariantCulture);
        To = resolution?.To.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        ValidFrom = Known(resolution?.ValidFrom);
        ValidTo = Known(resolution?.ValidTo);
        TechnicalKey = resolution?.TechnicalKey ?? string.Empty;
        Next = resolution == null ? "1" : resolution.Next?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        ConfirmLine = resolution is { Confirmed: false }
            ? "Read from Dataico, which doesn't say how far the range has got. Make the next number the one after the last document you issued with it, then save.".Translate()
            : string.Empty;
        Error = string.Empty;
        IsOpen = true;
    }

    private static DateTimeOffset? Known(DateTime? day) => day is { } d && d != default ? new DateTimeOffset(d) : null;

    [RelayCommand]
    private void RequestClose() => IsOpen = false;

    [RelayCommand]
    private void Save()
    {
        if (string.IsNullOrWhiteSpace(Number) || Date == null || ValidFrom == null || ValidTo == null
            || !long.TryParse(From, out long from) || !long.TryParse(To, out long to) || to < from)
        {
            Error = "Fill in the resolution's number, date, range and validity as DIAN printed them.".Translate();
            return;
        }
        if (ValidTo.Value.Date <= ValidFrom.Value.Date)
        {
            Error = "The resolution has to end after it starts.".Translate();
            return;
        }
        if (!long.TryParse(Next, out long next) || next < from || next > to + 1)
        {
            Error = "Enter the next number to use, from {0} to {1}.".TranslateFormat(from, to);
            return;
        }
        _put?.Invoke(new DianResolution
        {
            Document = IsInvoice ? DianResolutionKind.Invoice : DianResolutionKind.SupportDocument,
            Number = Number.Trim(),
            Date = Date.Value.Date,
            Prefix = Prefix.Trim().ToUpperInvariant(),
            From = from,
            To = to,
            ValidFrom = ValidFrom.Value.Date,
            ValidTo = ValidTo.Value.Date,
            TechnicalKey = IsInvoice && !string.IsNullOrWhiteSpace(TechnicalKey) ? TechnicalKey.Trim() : null,
            Next = next,
        });
        IsOpen = false;
    }
}
