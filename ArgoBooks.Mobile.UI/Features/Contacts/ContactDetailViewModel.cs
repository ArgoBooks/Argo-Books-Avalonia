using System.Windows.Input;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

public enum DetailState { Found, Missing, Waiting }

/// <summary>A customer, supplier, product or quote page: finds its record by id and builds the page's content from the books.</summary>
public abstract partial class ContactDetailViewModel : ContactsViewModel
{
    private bool _ready;

    protected ContactDetailViewModel(string id, IBooksHub? hub, IExternalLauncher? launcher) : base(hub, launcher)
    {
        Id = id;
    }

    public string Id { get; }

    public abstract string Title { get; }

    public abstract Geometry MissingIcon { get; }

    public abstract string MissingTitle { get; }

    public string MissingMessage => ContactsText.MissingMessage;

    [ObservableProperty]
    public partial DetailContent? Content { get; private set; }

    [ObservableProperty]
    public partial DetailState State { get; private set; } = DetailState.Waiting;

    public bool IsFound => State == DetailState.Found;

    public bool IsMissing => State == DetailState.Missing;

    public bool IsWaiting => State == DetailState.Waiting;

    /// <summary>Builds the page from the books, or returns null when the record is not in them.</summary>
    protected abstract DetailContent? Build(PhoneSnapshot books, IReadOnlyList<PendingItem> pending);

    /// <summary>What the page's main button does, such as starting a new invoice for the customer.</summary>
    protected virtual void RunActionCore()
    {
    }

    /// <summary>Derived constructors call this last, once their own fields are set.</summary>
    protected void Start()
    {
        _ready = true;
        RefreshNotice();
        Rebuild();
    }

    protected sealed override void Rebuild()
    {
        if (!_ready)
            return;
        var content = Snapshot is { } books ? Build(books, Pending) : null;
        if (content is not null)
        {
            content.ActionCommand = RunActionCommand;
            foreach (var section in content.Sections)
            {
                for (var i = 0; i < section.Rows.Count; i++)
                {
                    var row = section.Rows[i];
                    row.ShowDivider = i > 0;
                    if (row.Route is { } route)
                        row.Open = new RelayCommand(() => Navigate(route));
                }
            }
        }
        Content = content;
        State = content is not null ? DetailState.Found : Snapshot is null ? DetailState.Waiting : DetailState.Missing;
        OnPropertyChanged(nameof(IsFound));
        OnPropertyChanged(nameof(IsMissing));
        OnPropertyChanged(nameof(IsWaiting));
    }

    [RelayCommand]
    private void RunAction() => RunActionCore();

    protected ICommand Go(string route) => new RelayCommand(() => Navigate(route));

    /// <summary>Phone, email and address lines with the launcher actions behind them, leaving out what is blank.</summary>
    protected List<ContactLine> ContactLinesFor(string? phone, string? email, SnapAddress? address, string? website = null, string? person = null)
    {
        var lines = new List<ContactLine>();
        if (!string.IsNullOrWhiteSpace(person))
            lines.Add(new ContactLine(Icons.Person, person.Trim(), ContactsText.ContactPerson, null));
        if (!string.IsNullOrWhiteSpace(phone))
        {
            var number = phone.Trim();
            lines.Add(new ContactLine(Icons.Call, number, ContactsText.Call, new AsyncRelayCommand(() => Launcher.DialAsync(number)),
                Icons.Chat, new AsyncRelayCommand(() => Launcher.SmsAsync(number)), ContactsText.Text));
        }
        if (!string.IsNullOrWhiteSpace(email))
        {
            var to = email.Trim();
            lines.Add(new ContactLine(Icons.Email, to, ContactsText.Email, new AsyncRelayCommand(() => Launcher.EmailAsync(to))));
        }
        if (!string.IsNullOrWhiteSpace(website))
        {
            var site = website.Trim();
            var url = site.Contains("://", StringComparison.Ordinal) ? site : "https://" + site;
            lines.Add(new ContactLine(Icons.OpenInNew, site, ContactsText.Website, new AsyncRelayCommand(() => Launcher.OpenUrlAsync(url))));
        }
        if (AddressText(address) is { } place)
            lines.Add(new ContactLine(Icons.Place, place, ContactsText.Directions, new AsyncRelayCommand(() => Launcher.OpenMapsAsync(place.Replace('\n', ' ')))));
        return lines.Select((line, i) => line with { ShowDivider = i > 0 }).ToList();
    }

    /// <summary>The street on one line and the town, region, postcode and country on the next.</summary>
    public static string? AddressText(SnapAddress? address)
    {
        if (address is null)
            return null;
        var town = ContactsText.Join([address.City, address.State, address.PostalCode, address.Country])?.Replace(" · ", ", ");
        var lines = new[] { address.Street?.Trim(), town }.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        return lines.Count == 0 ? null : string.Join('\n', lines);
    }

    /// <summary>A row for an item made on this phone that belongs on this page, with the engine's pill.</summary>
    protected static ContactRow PendingRow(PendingItem item, string title, Geometry icon, MoneyDirection direction = MoneyDirection.None)
    {
        var (text, kind, pillIcon, busy) = ContactRow.PendingPill(item);
        return new ContactRow
        {
            Key = item.Id,
            Route = Routes.Pending(item.Id),
            Title = title,
            Subtitle = item.Date is { } day ? ContactsText.Day(day, DateText.Today) : ContactsText.MadeOnPhone,
            Icon = icon,
            IconTint = -1,
            Amount = item.Amount,
            Direction = direction,
            Pending = item,
            PillText = text,
            PillKind = kind,
            PillIcon = pillIcon,
            PillBusy = busy
        };
    }

    /// <summary>A sale or expense row, with the amount in its own currency when its exchange rate is still missing.</summary>
    protected static ContactRow TransactionRow(SnapTransaction t, DateOnly today, string? title = null)
    {
        var money = t.Kind == SnapTransactionKind.Revenue ? MoneyDirection.In : MoneyDirection.Out;
        var (pill, kind) = t.PaymentStatus switch
        {
            "Unpaid" => ("Unpaid".Translate(), Controls.PillKind.Warning),
            "Partial" => ("Partial".Translate(), Controls.PillKind.Partial),
            _ => ((string?)null, Controls.PillKind.Neutral)
        };
        return new ContactRow
        {
            Key = t.Id,
            Route = Routes.Transaction(t.Id),
            Title = title ?? ContactsText.First(t.Description, t.CounterpartyName, t.CategoryName) ?? PendingDescriber.KindName(t.Kind == SnapTransactionKind.Revenue ? PhoneOpKinds.RevenueAdd : PhoneOpKinds.ExpenseAdd),
            Subtitle = ContactsText.Join([t.CategoryName, ContactsText.Day(t.Date, today)]),
            Meta = t.Pending ? ContactsText.RatePending : null,
            Icon = t.Kind == SnapTransactionKind.Revenue ? Icons.Sell : Icons.ShoppingBag,
            IconTint = Names.TintIndex(t.CategoryName),
            Amount = t.Pending ? null : t.Total,
            ValueText = t.Pending ? ContactsText.Foreign(t.OriginalTotal, t.Currency) : null,
            Direction = money,
            HasReceipt = t.HasReceipt,
            PillText = pill,
            PillKind = kind
        };
    }
}
