using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Features.More;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

/// <summary>One transaction: a booked one from the books, or one this phone made that isn't booked yet.</summary>
public sealed partial class TransactionDetailViewModel : BooksViewModel
{
    private readonly TransactionsHost _host;
    private readonly IClock? _clock;
    private string _id;
    private bool _isPending;
    private string? _primaryRoute;
    private bool _primaryRetries;
    private bool _busy;

    public TransactionDetailViewModel(string id, bool isPending, IBooksHub? hub = null, TransactionsHost? host = null, IClock? clock = null)
        : base(hub)
    {
        _id = id;
        _isPending = isPending;
        _host = host ?? TransactionsHost.Default;
        _clock = clock;
        Rebuild();
    }

    public static TransactionDetailViewModel ForTransaction(RouteRequest request) => new(request.Get("id") ?? string.Empty, false);

    public static TransactionDetailViewModel ForPending(RouteRequest request) => new(request.Get("id") ?? string.Empty, true);

    /// <summary>The booked transaction's id, or the phone item's id until it is booked.</summary>
    public string Id => _id;

    [ObservableProperty]
    public partial TransactionDetailState State { get; private set; }

    [ObservableProperty]
    public partial string PageTitle { get; private set; } = "Transaction".Translate();

    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string? Subtitle { get; private set; }

    [ObservableProperty]
    public partial string? LeadingName { get; private set; }

    [ObservableProperty]
    public partial Geometry? LeadingIcon { get; private set; }

    [ObservableProperty]
    public partial decimal? Amount { get; private set; }

    /// <summary>The amount in its own currency while the exchange rate is pending, such as "84.20 EUR".</summary>
    [ObservableProperty]
    public partial string? AmountText { get; private set; }

    [ObservableProperty]
    public partial MoneyDirection Direction { get; private set; }

    [ObservableProperty]
    public partial CurrencyInfo? Currency { get; private set; }

    [ObservableProperty]
    public partial string? PillText { get; private set; }

    [ObservableProperty]
    public partial PillKind PillKind { get; private set; }

    [ObservableProperty]
    public partial Geometry? PillIcon { get; private set; }

    [ObservableProperty]
    public partial bool PillBusy { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<DetailFact> Facts { get; private set; } = [];

    [ObservableProperty]
    public partial string ItemsTitle { get; private set; } = "Items".Translate();

    [ObservableProperty]
    public partial IReadOnlyList<DetailLine> Lines { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<DetailSum> Sums { get; private set; } = [];

    [ObservableProperty]
    public partial ReceiptState Receipt { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<DetailPhoto> Photos { get; private set; } = [];

    [ObservableProperty]
    public partial string ReceiptTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string? ReceiptMessage { get; private set; }

    [ObservableProperty]
    public partial bool CanAttach { get; private set; }

    [ObservableProperty]
    public partial string? Notes { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<DetailStep> Steps { get; private set; } = [];

    [ObservableProperty]
    public partial string? AttentionTitle { get; private set; }

    [ObservableProperty]
    public partial string? AttentionMessage { get; private set; }

    [ObservableProperty]
    public partial string? PrimaryText { get; private set; }

    [ObservableProperty]
    public partial bool CanDiscard { get; private set; }

    /// <summary>The closing line: booked records are edited on the computer.</summary>
    [ObservableProperty]
    public partial string? QuietNote { get; private set; }

    [ObservableProperty]
    public partial string MissingTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string MissingMessage { get; private set; } = string.Empty;

    public bool ShowLoading => State == TransactionDetailState.Loading;

    public bool ShowRecord => State == TransactionDetailState.Record;

    public bool ShowMissing => State == TransactionDetailState.Missing;

    public bool ShowItems => Lines.Count > 0 || Sums.Count > 0;

    public bool ShowLines => Lines.Count > 0;

    public bool ShowSteps => Steps.Count > 0;

    public bool ShowAttention => AttentionTitle is not null;

    public bool ShowAmountText => AmountText is not null;

    public bool ShowAmount => AmountText is null && Amount is not null;

    public bool ShowPill => PillText is not null;

    public bool HasPhotos => Photos.Count > 0;

    public DetailPhoto? FirstPhoto => Photos.Count > 0 ? Photos[0] : null;

    public bool FirstPhotoIsImage => FirstPhoto?.IsImage == true;

    public bool FirstPhotoIsFile => FirstPhoto is { IsImage: false };

    public string? MorePhotosText => Photos.Count > 1 ? "1 of {0} · tap to see all".TranslateFormat(Photos.Count) : null;

    public bool ShowReceiptPlaceholder => Receipt != ReceiptState.OnPhone;

    public bool ShowFooter => PrimaryText is not null || CanDiscard;

    public bool ShowPrimary => PrimaryText is not null;

    public int DiscardSpan => ShowPrimary ? 1 : 2;

    public int PrimaryColumn => CanDiscard ? 1 : 0;

    public int PrimarySpan => CanDiscard ? 1 : 2;

    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);

    public bool HasQuietNote => QuietNote is not null;

    public Geometry ReceiptIcon => Receipt == ReceiptState.OnComputer ? Icons.Computer : Icons.Receipt;

    private DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);

    private DateTimeOffset Now => (_clock ?? MobileApp.Clock).Now;

    public override void OnNavigatedTo(RouteRequest request) => Rebuild();

    protected override void OnBooksChanged() => Rebuild();

    [RelayCommand]
    private void OpenRoute(string? route)
    {
        if (!string.IsNullOrEmpty(route))
            _host.Open(route);
    }

    [RelayCommand]
    private void OpenPhoto(DetailPhoto? photo) =>
        _host.Open(TransactionRoutes.Viewer + "?start=" + (photo?.Index ?? 0), Photos.Select(p => p.Path).ToList());

    /// <summary>Scans a receipt into this record; the computer keeps it with the transaction.</summary>
    [RelayCommand]
    private void Attach()
    {
        _host.Open(TransactionRoutes.AttachReceipt(_id, Direction == MoneyDirection.In));
    }

    // What Send now did, or what it waits for, so the tap never looks like it did nothing.
    private string SendNowText(IBooks books)
    {
        if (books.FindPending(_id) is { WaitingForWifi: true })
            return "It sends on Wi-Fi. To send photos on mobile data, turn it on in Settings.".Translate();
        if (books.Status.SendsHeldUntil is { } until)
            return "The server asked this phone to wait. It sends after {0}.".TranslateFormat(DateText.Time(new DateTimeOffset(DateTime.SpecifyKind(until, DateTimeKind.Utc)).ToLocalTime()));
        return books.Status.Online ? "Sending it again".Translate() : "It sends when you're back online".Translate();
    }

    [RelayCommand]
    private async Task PrimaryAsync()
    {
        if (_primaryRoute is { } route)
        {
            _host.Open(route);
            return;
        }
        if (!_primaryRetries || _busy || Books is not { } books)
            return;
        _busy = true;
        try
        {
            await books.RetryAsync(_id);
            _host.Snackbar(SendNowText(books), Icons.Sync);
        }
        finally
        {
            _busy = false;
        }
    }

    [RelayCommand]
    private async Task DiscardAsync()
    {
        if (_busy || Books is not { } books || books.FindPending(_id) is not { } item)
            return;
        var kind = PhoneLanguage.MidSentence(PendingDescriber.KindName(item.Kind));
        var message = item.IsOnlyOnPhone || item.State is PendingState.Draft or PendingState.Rejected
            ? "It hasn't reached your computer, so this removes it from this phone for good.".Translate()
            : "This removes it from this phone. Anything your computer already has stays in your books.".Translate();
        var title = item.State == PendingState.Draft ? "Discard this receipt?".Translate() : "Discard this {0}?".TranslateFormat(kind);
        if (!await _host.ConfirmAsync(new ConfirmRequest(title, message, "Discard".Translate())))
            return;
        _busy = true;
        try
        {
            if (await books.DiscardAsync(_id))
            {
                _host.Snackbar("Discarded".Translate(), Icons.DeleteOutline);
                _host.Back();
            }
            else
            {
                _host.Snackbar("It's already on its way to your computer".Translate(), Icons.CloudUpload);
            }
        }
        finally
        {
            _busy = false;
        }
    }

    public void Rebuild()
    {
        var books = Snapshot;
        var pending = Pending;
        if (_isPending)
        {
            var item = Books?.FindPending(_id) ?? pending.FirstOrDefault(p => p.Id == _id);
            // Once the computer books it, the page shows the record from the books.
            var booked = books is null ? null : BookedFor(books, item, _id);
            if (booked is not null)
            {
                ShowBooked(books!, booked, pending);
                return;
            }
            if (item is not null)
            {
                ShowPhone(books, item);
                return;
            }
        }
        else if (books?.Lists.Transactions.FirstOrDefault(t => t.Id == _id) is { } t)
        {
            ShowBooked(books, t, pending);
            return;
        }

        if (books is null && (Status.WaitingForFirstSync || Books is null))
        {
            SetState(TransactionDetailState.Loading);
            return;
        }
        Clear();
        PageTitle = "Transaction".Translate();
        MissingTitle = _isPending ? "This isn't on this phone anymore".Translate() : "This transaction isn't in your books".Translate();
        MissingMessage = _isPending
            ? "It was discarded, or your computer added it and this phone has tidied it away.".Translate()
            : "It may have been deleted on your computer. Pull down on the list to get the latest books.".Translate();
        SetState(TransactionDetailState.Missing);
    }

    /// <summary>The booked record a phone item became, found by the phone's id or the computer's answer.</summary>
    public static SnapTransaction? BookedFor(PhoneSnapshot books, PendingItem? item, string phoneId)
    {
        var byPhone = books.Lists.Transactions.FirstOrDefault(t => t.PhoneUid == phoneId);
        if (byPhone is not null)
            return byPhone;
        if (item?.State == PendingState.Booked && item.Result?.RecordId is { } recordId)
            return books.Lists.Transactions.FirstOrDefault(t => t.Id == recordId);
        return null;
    }

    private void ShowBooked(PhoneSnapshot books, SnapTransaction t, IReadOnlyList<PendingItem> pending)
    {
        Clear();
        var isRevenue = t.Kind == SnapTransactionKind.Revenue;
        var isRefund = t.Total < 0;
        var company = books.Company.Currency.Code;
        var ratePending = t.Pending && !string.IsNullOrEmpty(t.Currency) && !string.Equals(t.Currency, company, StringComparison.OrdinalIgnoreCase);
        var currency = ratePending ? new CurrencyInfo(t.Currency.ToUpperInvariant(), t.Currency.ToUpperInvariant() + "\u00A0", 2) : null;
        var source = pending.FirstOrDefault(p => p.Kind is PhoneOpKinds.ExpenseAdd or PhoneOpKinds.RevenueAdd
            && (p.Id == t.PhoneUid || p.Result?.RecordId == t.Id));

        PageTitle = isRefund ? "Refund".Translate() : isRevenue ? "Revenue".Translate() : "Expense".Translate();
        Title = TransactionRows.TitleOf(t);
        Subtitle = BookedSubtitle(t, Title);
        LeadingName = t.CounterpartyName;
        LeadingIcon = string.IsNullOrWhiteSpace(t.CounterpartyName) ? TransactionRows.KindIcon(isRevenue) : null;
        Direction = isRevenue ? MoneyDirection.In : MoneyDirection.Out;
        Currency = currency;
        Amount = t.Total;
        AmountText = ratePending ? TransactionRows.ForeignAmount(t.Total, t.Currency) : null;

        var (pill, kind, icon) = TransactionRows.PillFor(t, Today);
        if (pill is null && ratePending)
            (pill, kind, icon) = ("Rate pending".Translate(), PillKind.Info, Icons.Schedule);
        if (pill is null && (isRevenue ? string.Equals(t.PaymentStatus, "Paid", StringComparison.OrdinalIgnoreCase) : t.IsBill && t.IsPaid))
            (pill, kind, icon) = ("Paid".Translate(), PillKind.Success, Icons.Check);
        if (pill is null && t.NeedsReview)
            (pill, kind, icon) = ("Marked to check".Translate(), PillKind.Info, null);
        PillText = pill;
        PillKind = kind;
        PillIcon = icon;

        Facts = BookedFacts(books, t, isRevenue, source);
        (Lines, Sums) = BookedItems(t, isRefund, currency);
        ItemsTitle = isRefund ? "Returned".Translate() : "Items".Translate();
        Notes = string.IsNullOrWhiteSpace(t.Notes) ? null : t.Notes.Trim();

        var photos = new List<string>();
        if (source is not null)
            photos.AddRange(source.Attachments);
        foreach (var attach in pending.Where(p => p.Kind == PhoneOpKinds.ReceiptAttach))
        {
            if (TransactionEntries.Read<ReceiptAttachData>(attach.Op)?.TransactionId == t.Id)
                photos.AddRange(attach.Attachments);
        }
        SetPhotos(photos.Distinct(StringComparer.Ordinal).ToList());
        if (Photos.Count > 0)
        {
            Receipt = ReceiptState.OnPhone;
            ReceiptTitle = "Receipt".Translate();
        }
        else if (t.HasReceipt)
        {
            Receipt = ReceiptState.OnComputer;
            ReceiptTitle = "Receipt is on your computer".Translate();
            ReceiptMessage = string.IsNullOrWhiteSpace(t.ReceiptFileName) ? "Open it in Argo Books on your computer.".Translate() : t.ReceiptFileName;
        }
        else
        {
            Receipt = ReceiptState.None;
            ReceiptTitle = "No receipt".Translate();
            ReceiptMessage = isRefund ? "Keep the refund slip with it for tax time.".Translate()
                : isRevenue ? "Keep a copy of the sale with it.".Translate()
                : "Keep the receipt with this expense for tax time.".Translate();
            CanAttach = true;
        }
        QuietNote = "Edit this on your computer.".Translate();
        SetState(TransactionDetailState.Record);
    }

    private static string? BookedSubtitle(SnapTransaction t, string title)
    {
        var description = string.IsNullOrWhiteSpace(t.Description) || t.Description.Equals(title, StringComparison.OrdinalIgnoreCase)
            ? null
            : t.Description.Trim();
        return description ?? (TransactionRows.IsMeaningful(t.CategoryName) ? t.CategoryName : null);
    }

    private List<DetailFact> BookedFacts(PhoneSnapshot books, SnapTransaction t, bool isRevenue, PendingItem? source)
    {
        var facts = new List<DetailFact> { Fact("Date".Translate(), DetailText.Date(t.Date)) };
        if (!string.IsNullOrWhiteSpace(t.CounterpartyName))
            facts.Add(Fact(isRevenue ? "Customer".Translate() : "Supplier".Translate(), t.CounterpartyName, CounterpartyRoute(books, t.CounterpartyId, isRevenue)));
        if (TransactionRows.IsMeaningful(t.CategoryName))
            facts.Add(Fact("Category".Translate(), t.CategoryName));
        var method = string.IsNullOrWhiteSpace(t.PaymentMethodLabel)
            ? TransactionEntries.LabelFor(TransactionEntries.PaymentLabels(books), t.PaymentMethod)
            : t.PaymentMethodLabel;
        if (!string.IsNullOrWhiteSpace(method))
            facts.Add(Fact("Payment method".Translate(), method));
        if (t.InvoiceId is { } invoiceId && !string.IsNullOrEmpty(invoiceId))
        {
            var invoice = books.Lists.Invoices.FirstOrDefault(i => i.Id == invoiceId);
            facts.Add(Fact("Invoice".Translate(), invoice is null ? invoiceId : TransactionEntries.InvoiceNumber(invoice),
                invoice is null ? null : Routes.Invoice(invoiceId)));
        }
        if (t.DueDate is { } due && !(t.IsPaid || string.Equals(t.PaymentStatus, "Paid", StringComparison.OrdinalIgnoreCase)))
            facts.Add(Fact("Due".Translate(), DetailText.Date(due)));
        if (t.PaidDate is { } paid && paid != t.Date)
            facts.Add(Fact("Paid on".Translate(), DetailText.Date(paid)));
        facts.Add(Fact("Reference".Translate(), t.Id));
        facts.Add(Fact("Created".Translate(), CreatedFrom(books, t, source)));
        return facts;
    }

    private static string CreatedFrom(PhoneSnapshot books, SnapTransaction t, PendingItem? source)
    {
        if (source is not null)
            return TransactionRows.SourceText(source.Source);
        if (!string.IsNullOrEmpty(t.PhoneUid))
            return "On a phone".Translate();
        var receipt = books.Lists.Receipts.FirstOrDefault(r => t.ReceiptIds.Contains(r.Id) || r.TransactionId == t.Id);
        return DetailText.ReceiptSource(receipt?.Source);
    }

    private static (List<DetailLine>, List<DetailSum>) BookedItems(SnapTransaction t, bool isRefund, CurrencyInfo? currency)
    {
        var lines = new List<DetailLine>();
        for (var i = 0; i < t.Lines.Count; i++)
        {
            var line = t.Lines[i];
            var title = FirstText(line.Description, line.ProductName) ?? "Item".Translate();
            // A refund's lines carry the original sale prices, which would read as the money returned.
            var detail = isRefund
                ? line.Quantity > 1 ? "{0} returned".TranslateFormat(DetailText.Quantity(line.Quantity)) : null
                : DetailText.QuantityTimesPrice(line.Quantity, line.UnitPrice, line.Amount, currency);
            if (!isRefund && line.Discount != 0)
                detail = (detail is null ? string.Empty : detail + " \u00B7 ") + "{0} off".TranslateFormat(Money.Display(Math.Abs(line.Discount), currency: currency));
            lines.Add(new DetailLine
            {
                Title = title,
                Detail = detail,
                Amount = isRefund ? null : line.Amount,
                Currency = currency,
                ShowDivider = i > 0
            });
        }

        var sums = new List<DetailSum>();
        if (isRefund)
        {
            sums.Add(new DetailSum { Label = "Refunded".Translate(), Amount = t.Total, Currency = currency, IsTotal = true });
            return (lines, sums);
        }
        var parts = t.TaxParts.Where(p => p.Amount != 0).ToList();
        var hasExtras = parts.Count > 0 || t.Tax != 0 || t.Shipping != 0 || t.Discount != 0 || t.Fee != 0;
        if (!hasExtras && (lines.Count == 0 || IsJustTheTotal(t.Lines.Select(l => (l.Quantity, l.Amount)), t.Total)))
            return ([], sums);
        if (hasExtras && t.Subtotal != 0)
            sums.Add(new DetailSum { Label = "Subtotal".Translate(), Amount = t.Subtotal, Currency = currency });
        if (t.Discount != 0)
            sums.Add(new DetailSum { Label = "Discount".Translate(), Amount = -Math.Abs(t.Discount), Currency = currency });
        if (t.Shipping != 0)
            sums.Add(new DetailSum { Label = "Shipping".Translate(), Amount = t.Shipping, Currency = currency });
        if (t.Fee != 0)
            sums.Add(new DetailSum { Label = "Fee".Translate(), Amount = t.Fee, Currency = currency });
        if (parts.Count > 0)
            sums.AddRange(parts.Select(p => new DetailSum { Label = DetailText.TaxLabel(p.Name, p.Percent), Amount = p.Amount, Currency = currency }));
        else if (t.Tax != 0)
            sums.Add(new DetailSum { Label = "Tax".Translate(), Amount = t.Tax, Currency = currency });
        sums.Add(new DetailSum { Label = "Total".Translate(), Amount = t.Total, Currency = currency, IsTotal = true });
        return (lines, sums);
    }

    private void ShowPhone(PhoneSnapshot? books, PendingItem item)
    {
        Clear();
        var isTransaction = item.Kind is PhoneOpKinds.ExpenseAdd or PhoneOpKinds.RevenueAdd;
        var isRevenue = item.Kind == PhoneOpKinds.RevenueAdd;
        var data = isTransaction ? TransactionEntries.Read<TransactionAddData>(item.Op) : null;
        var kindName = PendingDescriber.KindName(item.Kind);
        var isDraft = item.State == PendingState.Draft;

        PageTitle = isDraft ? "Receipt to review".Translate() : kindName;
        Title = string.IsNullOrWhiteSpace(item.Title) ? kindName : item.Title;
        var named = !string.IsNullOrWhiteSpace(data?.CounterpartyName);
        LeadingName = named ? data!.CounterpartyName : null;
        LeadingIcon = isDraft ? Icons.DocumentScanner : named ? null : KindIcon(item.Kind);
        Subtitle = PhoneSubtitle(item, data, Title);
        Direction = isRevenue ? MoneyDirection.In : item.Kind == PhoneOpKinds.PaymentRecord ? MoneyDirection.In : MoneyDirection.Out;
        Amount = item.Amount ?? data?.Total;
        var foreign = TransactionEntries.ForeignCode(data?.Currency, books?.Company.Currency.Code ?? DisplaySettings.Current.Currency.Code);
        var currency = foreign is null ? null : Capture.Logic.CurrencyChoices.Foreign(books, foreign);
        Currency = currency;
        AmountText = foreign is not null && Amount is { } amount ? TransactionRows.ForeignAmount(amount, foreign) : null;
        var (kind, icon, busy) = StatusPill.StyleFor(item.State);
        PillText = PendingText.Short(item);
        PillKind = kind;
        PillIcon = icon;
        PillBusy = busy;

        Steps = StepsFor(item);
        (AttentionTitle, AttentionMessage) = AttentionFor(item);

        var facts = new List<DetailFact>();
        if ((data?.Date ?? item.Date) is { } date && date != default)
            facts.Add(Fact("Date".Translate(), DetailText.Date(date)));
        if (data is not null)
        {
            if (named)
                facts.Add(Fact(isRevenue ? "Customer".Translate() : "Supplier".Translate(), data.CounterpartyName!,
                    books is null ? null : CounterpartyRoute(books, data.CounterpartyId, isRevenue)));
            if (!string.IsNullOrWhiteSpace(data.PaymentMethod))
                facts.Add(Fact("Payment method".Translate(), TransactionEntries.LabelFor(TransactionEntries.PaymentLabels(books), data.PaymentMethod)));
            if (!string.IsNullOrWhiteSpace(data.ReceiptNumber))
                facts.Add(Fact("Receipt number".Translate(), data.ReceiptNumber.Trim()));
            if (!string.IsNullOrWhiteSpace(data.SupplierTaxNumber))
                facts.Add(Fact("Supplier's tax number".Translate(), data.SupplierTaxNumber.Trim()));
            if (!string.IsNullOrWhiteSpace(data.Currency) && books is not null
                && !string.Equals(data.Currency, books.Company.Currency.Code, StringComparison.OrdinalIgnoreCase))
                facts.Add(Fact("Currency".Translate(), data.Currency.ToUpperInvariant()));
        }
        if (item.Kind == PhoneOpKinds.ReceiptAttach && TransactionEntries.Read<ReceiptAttachData>(item.Op) is { } attach)
        {
            var target = books?.Lists.Transactions.FirstOrDefault(t => t.Id == attach.TransactionId);
            facts.Add(Fact("For".Translate(), target is null ? attach.TransactionId : TransactionRows.TitleOf(target),
                target is null ? null : Routes.Transaction(target.Id)));
        }
        facts.AddRange(OtherKindFacts(books, item));
        if (isTransaction || isDraft)
            facts.Add(Fact("Created".Translate(), TransactionRows.SourceText(item.Source)));
        Facts = facts;

        if (data is not null)
            (Lines, Sums) = PhoneItems(data, currency);
        Notes = string.IsNullOrWhiteSpace(data?.Notes) ? null : data!.Notes!.Trim();

        SetPhotos(item.Attachments);
        if (Photos.Count > 0)
        {
            Receipt = ReceiptState.OnPhone;
            ReceiptTitle = item.Attachments.Count == 1 ? "Receipt".Translate() : "Receipt photos".Translate();
        }
        else
        {
            Receipt = ReceiptState.None;
            ReceiptTitle = "No receipt".Translate();
            ReceiptMessage = item.CanEdit && isTransaction ? "You can add a photo when you edit it.".Translate() : null;
        }

        var editRoute = isDraft
            ? $"{Routes.NewTransaction}?kind={(isRevenue ? "revenue" : "expense")}&prefill={Uri.EscapeDataString(item.Id)}"
            : PendingRoutes.Edit(item);
        switch (item.State)
        {
            case PendingState.Draft when editRoute is not null:
                PrimaryText = "Finish this receipt".Translate();
                _primaryRoute = editRoute;
                break;
            case PendingState.Rejected when editRoute is not null && item.Code != PhoneOpCodes.UnsupportedKind:
                PrimaryText = "Edit and send again".Translate();
                _primaryRoute = editRoute;
                break;
            case PendingState.Rejected or PendingState.Held:
                PrimaryText = "Try again".Translate();
                _primaryRetries = true;
                break;
            case PendingState.Ready when !item.WaitingForComputerUpdate:
                PrimaryText = "Send now".Translate();
                _primaryRetries = true;
                break;
            case PendingState.Sent when item.StillWaiting:
                PrimaryText = "Send again".Translate();
                _primaryRetries = true;
                break;
            case PendingState.Booked when PendingRoutes.Open(item) is { } booked && booked != Routes.Pending(item.Id):
                PrimaryText = "Open in your books".Translate();
                _primaryRoute = booked;
                break;
        }
        CanDiscard = item.CanDiscard && item.State != PendingState.Booked;
        SetState(TransactionDetailState.Record);
    }

    /// <summary>What a trip, invoice, payment or reminder made on this phone says, beyond its title and amount.</summary>
    private IEnumerable<DetailFact> OtherKindFacts(PhoneSnapshot? books, PendingItem item)
    {
        switch (item.Kind)
        {
            case PhoneOpKinds.TripAdd when TransactionEntries.Read<TripAddData>(item.Op) is { } trip:
                if (!string.IsNullOrWhiteSpace(trip.WhereTo))
                    yield return Fact("Where to".Translate(), trip.WhereTo.Trim());
                if (!string.IsNullOrWhiteSpace(trip.Purpose))
                    yield return Fact("Purpose".Translate(), trip.Purpose.Trim());
                if (trip.Distance > 0)
                    yield return Fact("Distance".Translate(), trip.Distance.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture));
                break;
            case PhoneOpKinds.InvoiceCreate when TransactionEntries.Read<InvoiceCreateData>(item.Op) is { } invoice:
                var customer = invoice.NewCustomer?.Name ?? books?.Lists.Customers.FirstOrDefault(c => c.Id == invoice.CustomerId)?.Name;
                if (!string.IsNullOrWhiteSpace(customer))
                    yield return Fact("Customer".Translate(), customer.Trim(), invoice.NewCustomer is null && books?.Lists.Customers.Any(c => c.Id == invoice.CustomerId) == true ? Routes.Customer(invoice.CustomerId!) : null);
                if (invoice.DueDate != default)
                    yield return Fact("Due".Translate(), DetailText.Date(invoice.DueDate));
                if (invoice.Send && !string.IsNullOrWhiteSpace(invoice.SendTo))
                    yield return Fact("Send to".Translate(), invoice.SendTo.Trim());
                break;
            case PhoneOpKinds.PaymentRecord when TransactionEntries.Read<PaymentRecordData>(item.Op) is { } payment:
                yield return InvoiceFact(books, payment.InvoiceId);
                yield return Fact("Payment method".Translate(), TransactionEntries.LabelFor(TransactionEntries.PaymentLabels(books), payment.PaymentMethod));
                if (!string.IsNullOrWhiteSpace(payment.Reference))
                    yield return Fact("Reference".Translate(), payment.Reference.Trim());
                break;
            case PhoneOpKinds.InvoiceRemind when TransactionEntries.Read<InvoiceRemindData>(item.Op) is { } reminder:
                yield return InvoiceFact(books, reminder.InvoiceId);
                if (!string.IsNullOrWhiteSpace(reminder.SendTo))
                    yield return Fact("Send to".Translate(), reminder.SendTo.Trim());
                break;
        }
    }

    private DetailFact InvoiceFact(PhoneSnapshot? books, string invoiceId)
    {
        var invoice = books?.Lists.Invoices.FirstOrDefault(i => i.Id == invoiceId);
        return Fact("Invoice".Translate(), invoice is null ? invoiceId : $"{invoice.Number} \u00b7 {invoice.CustomerName}", invoice is null ? null : Routes.Invoice(invoice.Id));
    }

    private static string? PhoneSubtitle(PendingItem item, TransactionAddData? data, string title)
    {
        if (item.State == PendingState.Draft)
            return TransactionRows.SourceText(item.Source);
        if (data is not null && !string.IsNullOrWhiteSpace(data.Description) && !data.Description.Equals(title, StringComparison.OrdinalIgnoreCase))
            return data.Description.Trim();
        return item.Kind is PhoneOpKinds.ExpenseAdd or PhoneOpKinds.RevenueAdd ? TransactionRows.SourceText(item.Source) : null;
    }

    private static Geometry KindIcon(string kind) => kind switch
    {
        PhoneOpKinds.RevenueAdd or PhoneOpKinds.PaymentRecord => Icons.Payments,
        PhoneOpKinds.ReceiptAttach => Icons.Receipt,
        PhoneOpKinds.TripAdd => Icons.DirectionsCar,
        PhoneOpKinds.InvoiceCreate or PhoneOpKinds.InvoiceRemind => Icons.RequestQuote,
        _ => Icons.ShoppingBag
    };

    private static (List<DetailLine>, List<DetailSum>) PhoneItems(TransactionAddData data, CurrencyInfo? currency)
    {
        var lines = data.Lines
            .Where(l => !string.IsNullOrWhiteSpace(l.Description) || l.UnitPrice != 0)
            .Select((l, i) =>
            {
                var amount = decimal.Round(l.Quantity * l.UnitPrice, 2);
                return new DetailLine
                {
                    Title = string.IsNullOrWhiteSpace(l.Description) ? "Item".Translate() : l.Description.Trim(),
                    Detail = DetailText.QuantityTimesPrice(l.Quantity, l.UnitPrice, amount, currency),
                    Amount = amount,
                    Currency = currency,
                    ShowDivider = i > 0
                };
            })
            .ToList();
        var sums = new List<DetailSum>();
        var taxes = data.TaxLines.Where(t => t.Amount != 0).ToList();
        var hasTax = taxes.Count > 0 || data.Tax != 0;
        if (!hasTax && (lines.Count == 0 || IsJustTheTotal(data.Lines.Select(l => (l.Quantity, l.Quantity * l.UnitPrice)), data.Total)))
            return ([], sums);
        if (hasTax && data.Subtotal != 0)
            sums.Add(new DetailSum { Label = "Subtotal".Translate(), Amount = data.Subtotal, Currency = currency });
        if (taxes.Count > 0)
            sums.AddRange(taxes.Select(t => new DetailSum { Label = DetailText.TaxLabel(t.Name, t.Percent), Amount = t.Amount, Currency = currency }));
        else if (data.Tax != 0)
            sums.Add(new DetailSum { Label = "Tax".Translate(), Amount = data.Tax, Currency = currency });
        sums.Add(new DetailSum { Label = "Total".Translate(), Amount = data.Total, Currency = currency, IsTotal = true });
        return (lines, sums);
    }

    /// <summary>Saved, sent, booked: where a phone item is on its way into the books.</summary>
    public IReadOnlyList<DetailStep> StepsFor(PendingItem item)
    {
        var steps = new List<(string Text, string? Detail, StepState State)>();
        if (item.State == PendingState.Draft)
        {
            steps.Add(("Photo saved on this phone".Translate(), When(item.CreatedAt), StepState.Done));
            steps.Add(("Check the details".Translate(), "Then it's sent to your computer".Translate(), StepState.Current));
            steps.Add(("Added to your books".Translate(), null, StepState.Upcoming));
        }
        else
        {
            steps.Add(("Saved on this phone".Translate(), When(item.CreatedAt), StepState.Done));
            var sent = item.SentAt is not null || item.State is PendingState.Sent or PendingState.Booked or PendingState.Held
                || (item.State == PendingState.Rejected && item.Code != PendingCodes.TooLarge);
            if (sent)
                steps.Add(("Sent to your computer".Translate(), item.SentAt is { } at ? When(at) : null, StepState.Done));
            else if (item.State == PendingState.Rejected)
                steps.Add(("Sent to your computer".Translate(), "Not sent yet".Translate(), StepState.Attention));
            else
                steps.Add(("Sent to your computer".Translate(), item.State switch
                {
                    PendingState.Sending => "Sending now".Translate(),
                    _ when item.WaitingForComputerUpdate => "Waiting for an update to Argo Books on your computer".Translate(),
                    _ when item.WaitingForWifi => "Sends on Wi-Fi, or turn on Photos on mobile data in Settings".Translate(),
                    _ => "Sends when this phone is online".Translate()
                }, StepState.Current));

            var last = item.State switch
            {
                PendingState.Booked => ("Added to your books".Translate(), item.BookedAt is { } booked ? When(booked) : null, StepState.Done),
                PendingState.Rejected when sent => ("Added to your books".Translate(), "Your computer needs a change first".Translate(), StepState.Attention),
                PendingState.Held => ("Added to your books".Translate(), "Your computer is keeping it for now".Translate(), StepState.Attention),
                PendingState.Sent when item.StillWaiting => ("Added to your books".Translate(), "Still waiting for your computer".Translate(), StepState.Current),
                PendingState.Sent => ("Added to your books".Translate(), "Next time Argo Books is open on your computer".Translate(), StepState.Current),
                _ => ("Added to your books".Translate(), (string?)null, StepState.Upcoming)
            };
            steps.Add(last);
        }
        return steps.Select((s, i) => new DetailStep { Text = s.Text, Detail = s.Detail, State = s.State, IsLast = i == steps.Count - 1 }).ToList();
    }

    /// <summary>What needs doing, in the computer's own words when it sent some.</summary>
    public static (string? Title, string? Message) AttentionFor(PendingItem item)
    {
        if (item.State == PendingState.Rejected)
        {
            var message = !string.IsNullOrWhiteSpace(item.Error) ? item.Error.Trim() : item.Code switch
            {
                PendingCodes.TooLarge => "The photos are too large to send. Edit it to keep fewer pages, then send it again.".Translate(),
                PendingCodes.Unreadable => "This phone can't open its saved details. The photos are kept, so you can add it again from them.".Translate(),
                PhoneOpCodes.NotFound => "Something it refers to is no longer in your books. Edit it and send it again.".Translate(),
                PhoneOpCodes.UnsupportedKind => "Argo Books on your computer needs an update before it can add this.".Translate(),
                _ => "Your computer didn't add it. Edit it and send it again, or discard it.".Translate()
            };
            return ("This needs a look".Translate(), message);
        }
        if (item.State == PendingState.Held)
        {
            var message = !string.IsNullOrWhiteSpace(item.Error)
                ? item.Error.Trim()
                : "Your computer is keeping this until Argo Books there is updated, then adds it.".Translate();
            return ("Waiting on your computer".Translate(), message);
        }
        if (item.State == PendingState.Sent && item.StillWaiting)
            return ("Still waiting".Translate(), "Your computer hasn't added this in over a week. Open Argo Books on your computer, or send it again.".Translate());
        return (null, null);
    }

    private string When(DateTime utc)
    {
        var text = RelativeTime.Format(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)), Now);
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private string? CounterpartyRoute(PhoneSnapshot books, string? id, bool isRevenue)
    {
        if (string.IsNullOrEmpty(id))
            return null;
        if (isRevenue)
            return books.Lists.Customers.Any(c => c.Id == id) ? Routes.Customer(id) : null;
        return books.Lists.Suppliers.Any(s => s.Id == id) ? Routes.Supplier(id) : null;
    }

    private DetailFact Fact(string label, string value, string? route = null) => new()
    {
        Label = label,
        Value = value,
        Route = route,
        Open = route is null ? null : OpenRouteCommand
    };

    private void SetPhotos(IReadOnlyList<string> paths) =>
        Photos = paths.Select((p, i) => new DetailPhoto { Path = p, Index = i, Open = OpenPhotoCommand }).ToList();

    private void Clear()
    {
        _primaryRoute = null;
        _primaryRetries = false;
        Subtitle = null;
        LeadingName = null;
        LeadingIcon = null;
        Amount = null;
        AmountText = null;
        Currency = null;
        Direction = MoneyDirection.None;
        PillText = null;
        PillKind = PillKind.Neutral;
        PillIcon = null;
        PillBusy = false;
        Facts = [];
        Lines = [];
        Sums = [];
        Photos = [];
        Receipt = ReceiptState.None;
        ReceiptTitle = string.Empty;
        ReceiptMessage = null;
        CanAttach = false;
        Notes = null;
        Steps = [];
        AttentionTitle = null;
        AttentionMessage = null;
        PrimaryText = null;
        CanDiscard = false;
        QuietNote = null;
    }

    private void SetState(TransactionDetailState state)
    {
        State = state;
        OnPropertyChanged(nameof(ShowLoading));
        OnPropertyChanged(nameof(ShowRecord));
        OnPropertyChanged(nameof(ShowMissing));
        OnPropertyChanged(nameof(ShowItems));
        OnPropertyChanged(nameof(ShowLines));
        OnPropertyChanged(nameof(ShowSteps));
        OnPropertyChanged(nameof(ShowAttention));
        OnPropertyChanged(nameof(ShowAmount));
        OnPropertyChanged(nameof(ShowAmountText));
        OnPropertyChanged(nameof(ShowPill));
        OnPropertyChanged(nameof(HasPhotos));
        OnPropertyChanged(nameof(FirstPhoto));
        OnPropertyChanged(nameof(FirstPhotoIsImage));
        OnPropertyChanged(nameof(FirstPhotoIsFile));
        OnPropertyChanged(nameof(MorePhotosText));
        OnPropertyChanged(nameof(ShowReceiptPlaceholder));
        OnPropertyChanged(nameof(ReceiptIcon));
        OnPropertyChanged(nameof(ShowFooter));
        OnPropertyChanged(nameof(ShowPrimary));
        OnPropertyChanged(nameof(DiscardSpan));
        OnPropertyChanged(nameof(PrimaryColumn));
        OnPropertyChanged(nameof(PrimarySpan));
        OnPropertyChanged(nameof(HasNotes));
        OnPropertyChanged(nameof(HasQuietNote));
    }

    /// <summary>One item at the full price says nothing the header doesn't, so the items card stays away.</summary>
    private static bool IsJustTheTotal(IEnumerable<(decimal Quantity, decimal Amount)> lines, decimal total)
    {
        var list = lines.ToList();
        return list.Count == 1 && list[0].Quantity == 1 && list[0].Amount == total;
    }

    private static string? FirstText(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();
}
