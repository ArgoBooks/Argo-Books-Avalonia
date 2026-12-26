using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Shared.Mobile.V2;

// In-memory companies for previews and view model tests; pairing adds an empty company unless told to fail.
public sealed class FakeBooksHub : IBooksHub
{
    private readonly object _gate = new();
    private List<FakeBooks> _companies;
    private FakeBooks? _current;

    public FakeBooksHub(params FakeBooks[] companies)
    {
        _companies = companies.ToList();
        _current = _companies.FirstOrDefault();
    }

    // Seeds one company from a snapshot, with sample items in every state when asked.
    public static FakeBooksHub FromSnapshot(PhoneSnapshot snapshot, bool withSamplePending = false)
    {
        var books = new FakeBooks(snapshot);
        if (withSamplePending)
            books.WithSamplePending();
        return new FakeBooksHub(books);
    }

    // The outcome the next pairing returns instead of adding a company.
    public PairingOutcome? NextPairingOutcome { get; set; }

    public bool Foreground { get; private set; }

    public bool? LastConnectivity { get; private set; }

    public IReadOnlyList<IBooks> Companies { get { lock (_gate) return _companies.ToList(); } }

    public IBooks? Current { get { lock (_gate) return _current; } }

    public bool IsInitialized { get; private set; }

    public event EventHandler? Changed;

    public Task InitializeAsync(CancellationToken ct = default)
    {
        IsInitialized = true;
        return Task.CompletedTask;
    }

    public Task SwitchToAsync(string companyUid, CancellationToken ct = default)
    {
        lock (_gate)
            _current = _companies.FirstOrDefault(c => c.CompanyUid == companyUid)
                ?? throw new ArgumentException($"No paired company '{companyUid}'.", nameof(companyUid));
        RaiseChanged();
        return Task.CompletedTask;
    }

    public Task<PairingOutcome> PairFromQrAsync(string qrPayload, string deviceLabel, CancellationToken ct = default) =>
        Task.FromResult(Pair("Paired company"));

    public Task<PairingOutcome> PairFromCodeAsync(string code, string deviceLabel, CancellationToken ct = default) =>
        Task.FromResult(Pair("Paired company"));

    public Task UnpairAsync(string companyUid, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _companies = _companies.Where(c => c.CompanyUid != companyUid).ToList();
            if (_current?.CompanyUid == companyUid)
                _current = _companies.FirstOrDefault();
        }
        RaiseChanged();
        return Task.CompletedTask;
    }

    public void OnForegrounded() => Foreground = true;

    public void OnBackgrounded() => Foreground = false;

    public void OnConnectivityChanged(bool online) => LastConnectivity = online;

    // Adds a company, as pairing would.
    public void Add(FakeBooks books)
    {
        lock (_gate)
        {
            _companies = _companies.Append(books).ToList();
            _current ??= books;
        }
        RaiseChanged();
    }

    private PairingOutcome Pair(string label)
    {
        if (NextPairingOutcome is { } outcome)
        {
            NextPairingOutcome = null;
            return outcome;
        }

        var books = new FakeBooks(null, Guid.NewGuid().ToString("N"), label);
        lock (_gate)
        {
            _companies = _companies.Append(books).ToList();
            _current = books;
        }
        RaiseChanged();
        return PairingOutcome.Ok(label, books.CompanyUid);
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
