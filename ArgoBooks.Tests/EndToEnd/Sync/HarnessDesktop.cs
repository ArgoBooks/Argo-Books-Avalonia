using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Tests.Mobile.V2;

namespace ArgoBooks.Tests.EndToEnd.Sync;

/// <summary>The computer, headless: a real company file opened by CompanyManager, synced through the app's sync loop over the fault handler.</summary>
internal sealed class HarnessDesktop : IAsyncDisposable
{
    private readonly SyncServer _server;
    private bool _heldRetried;
    private bool _closed;

    private HarnessDesktop(SyncServer server, string filePath, string deviceIdentity, CompanyManager manager, SalesTaxRulesService rules)
    {
        _server = server;
        FilePath = filePath;
        DeviceIdentity = deviceIdentity;
        Manager = manager;
        Rules = rules;
        (Http, Faults, Harness) = HarnessClient.Create();
        Service = new SyncService(Http, server.BaseUrl)
        {
            AddLegacyIdentity = request => LicenseAuthHelper.AddAuthHeaders(request, null, DeviceIdentity)
        };
        Invoices = new PhoneInvoiceHandler(() => new InvoiceSendService(Portal, null), rules);
        Sync = new DesktopPhoneSync(Service, new Host(this), () => Invoices, () => new SnapshotSource(this), rules);
        Service.OwnerSecretFor = OwnerSecretFor;
    }

    public string FilePath { get; }

    /// <summary>The device id the app sends as its older identity; one per computer.</summary>
    public string DeviceIdentity { get; }

    /// <summary>The computer's name, which the receiving file's label shows.</summary>
    public string ComputerName => "PC-" + DeviceIdentity[^4..];

    public CompanyManager Manager { get; }

    public CompanyData Data => Manager.CompanyData ?? throw new InvalidOperationException("The company is closed.");

    public SalesTaxRulesService Rules { get; }

    public HttpClient Http { get; }

    public FaultHandler Faults { get; }

    public HarnessHandler Harness { get; }

    public SyncService Service { get; }

    public DesktopPhoneSync Sync { get; }

    /// <summary>The payment portal, not set up until a test sets it up; it never emails anyone.</summary>
    public FakeInvoicePortal Portal { get; } = new() { IsConfigured = false };

    public IPhoneInvoiceHandler Invoices { get; set; }

    /// <summary>Makes the sync loop's save fail, as a full disk or a locked file does.</summary>
    public bool SaveFails { get; set; }

    public string CompanyUid => Data.Settings.MobileSync.CompanyUid ?? throw new InvalidOperationException("No phone was ever connected.");

    /// <summary>What this file sends the server to show it is the one that receives.</summary>
    public PhoneReceiver Receiver => PhoneReceiver.For(new PhoneReceiverPlace(DeviceIdentity, Manager.CurrentFilePath!, ComputerName),
        Data.Settings.MobileSync.LineageId, Data.Settings.MobileSync.SyncKeyBase64!, CompanyUid);

    public static async Task<HarnessDesktop> CreateAsync(SyncServer server, Action<CompanyData>? fill = null, string currency = "USD",
        SalesTaxRulesService? rules = null, string? deviceIdentity = null)
    {
        var folder = TestTempFolder.New("argo-e2e-desk-");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "Harbour Supplies.argo");
        var manager = NewManager();
        await manager.CreateCompanyAsync(path, "Harbour Supplies", defaultCurrency: currency);
        var data = manager.CompanyData!;
        data.Settings.Localization.Currency = currency;
        fill?.Invoke(data);
        data.MarkAsModified();
        await manager.SaveCompanyAsync();
        return new HarnessDesktop(server, path, deviceIdentity ?? NewDeviceIdentity(), manager, rules ?? SalesTaxRulesService.BuiltInOnly());
    }

    /// <summary>Opens a company file as another run of the app does, on this computer unless a device identity is given.</summary>
    public static async Task<HarnessDesktop> OpenAsync(SyncServer server, string path, string deviceIdentity, SalesTaxRulesService? rules = null)
    {
        var manager = NewManager();
        if (!await manager.OpenCompanyAsync(path))
            throw new InvalidOperationException($"{path} didn't open.");
        await manager.EnsureReceiptsLoadedAsync();
        return new HarnessDesktop(server, path, deviceIdentity, manager, rules ?? SalesTaxRulesService.BuiltInOnly());
    }

    /// <summary>Ends this run of the app without saving, as a crash or a quit without saving does, and opens the file again.</summary>
    public async Task<HarnessDesktop> ReopenAsync()
    {
        var path = Manager.CurrentFilePath ?? FilePath;
        await CloseAsync();
        var reopened = await OpenAsync(_server, path, DeviceIdentity, Rules);
        reopened.Portal.IsConfigured = Portal.IsConfigured;
        reopened.Portal.Published.AddRange(Portal.Published);
        return reopened;
    }

    public static string NewDeviceIdentity() => "e2e-" + Guid.NewGuid().ToString("N");

    /// <summary>One run of the sync loop, as the app's timer starts it; the first after the company opens tries held items again.</summary>
    public async Task<PhoneSyncRun> RunAsync(bool retryHeld = false)
    {
        var run = await Sync.RunAsync(Data, new PhoneSyncOptions { RetryHeld = retryHeld || !_heldRetried });
        if (run.Stopped == PhoneSyncStop.None)
            _heldRetried = true;
        return run;
    }

    /// <summary>A save by the user, which writes every edit and counts a revision for the phone.</summary>
    public Task SaveAsync() => Manager.SaveCompanyAsync();

    /// <summary>What Connect a phone does: makes the company's sync identity, saves it, and asks the server for a pairing.</summary>
    public async Task<(string Token, string ShortCode, string QrPayload)> ConnectPhoneAsync()
    {
        var sync = Data.Settings.MobileSync;
        sync.CompanyUid ??= SyncCrypto.GenerateCompanyUid();
        sync.SyncKeyBase64 ??= SyncCrypto.GenerateSyncKey();
        sync.Enabled = true;
        await Manager.SaveSettingsNowOrLaterAsync();

        var label = string.IsNullOrWhiteSpace(Data.Settings.Company.Name) ? "My Company" : Data.Settings.Company.Name;
        var receiver = await Sync.PairingReceiverAsync(Data);
        var pairing = await Service.CreatePairingAsync(sync.CompanyUid, label, CancellationToken.None, receiver)
            ?? throw new InvalidOperationException("The server gave no pairing token.");
        return (pairing.Token, pairing.ShortCode, SyncCrypto.BuildQrPayload(pairing.Token, sync.CompanyUid, label, sync.SyncKeyBase64));
    }

    /// <summary>What the pairing screen does while it waits: hands a typed-code phone the key, then syncs so the phone gets its first books.</summary>
    public async Task<PhoneSyncRun> FinishPairingAsync(string pairingToken)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while (true)
        {
            var status = await Service.GetPairingStatusAsync(pairingToken, CancellationToken.None);
            if (status?.Status == "redeemed")
                break;
            if (status?.PhonePublicKey is { Length: > 0 } phoneKey)
            {
                var key = Convert.FromBase64String(Data.Settings.MobileSync.SyncKeyBase64!);
                await Service.DeliverKeyAsync(pairingToken, PairingKeyExchange.EncryptSyncKey(phoneKey, key), CancellationToken.None);
                break;
            }

            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("The phone never finished pairing.");
            await Task.Delay(100);
        }

        return await RunAsync();
    }

    public Task<List<ServerDevice>> DevicesAsync() => Service.ListDevicesAsync(CompanyUid, CancellationToken.None);

    public Task RevokeAsync(int serverDeviceId) => Service.RevokeDeviceAsync(CompanyUid, serverDeviceId, CancellationToken.None);

    /// <summary>The records the phone's op made, of any kind, so a test can count copies; a photo filed with its transaction is part of that copy.</summary>
    public int CopiesOf(string opId) =>
        Data.Expenses.Count(e => e.PhoneUid == opId) + Data.Revenues.Count(r => r.PhoneUid == opId) + Data.Trips.Count(t => t.PhoneUid == opId)
        + Data.Invoices.Count(i => i.PhoneUid == opId) + Data.Payments.Count(p => p.PhoneUid == opId)
        + Data.Receipts.Count(r => r.PhoneUid == opId && string.IsNullOrEmpty(r.TransactionId));

    public PhoneOpResult? ResultFor(string opId) => Data.PhoneSync.RecentResults.LastOrDefault(r => r.OpId == opId);

    /// <summary>Adds an expense on the computer, as the expense window does.</summary>
    public Expense AddExpense(decimal total, string description, DateTime date)
    {
        var expense = new Expense
        {
            Id = new IdGenerator(Data).NextExpenseId(date),
            Date = date,
            Description = description,
            Quantity = 1,
            UnitPrice = total,
            Amount = total,
            Total = total,
            TotalUSD = total,
            UnitPriceUSD = total,
            OriginalCurrency = Data.Settings.Localization.Currency ?? "USD",
            PaymentMethod = PaymentMethod.Cash
        };
        Data.Expenses.Add(expense);
        Data.MarkAsModified();
        return expense;
    }

    /// <summary>Adds a customer and an invoice owing its total, as the invoice window does when it sends one.</summary>
    public Invoice AddInvoice(decimal total, string customerName = "Acme Ltd")
    {
        var customer = Data.Customers.FirstOrDefault(c => c.Name == customerName);
        if (customer == null)
        {
            customer = new Customer { Id = new IdGenerator(Data).NextCustomerId(), Name = customerName, Email = "billing@acme.test" };
            Data.Customers.Add(customer);
        }

        var ids = new IdGenerator(Data);
        var invoice = new Invoice
        {
            Id = ids.NextInvoiceId(),
            CustomerId = customer.Id,
            IssueDate = DateTime.Today.AddDays(-3),
            DueDate = DateTime.Today.AddDays(27),
            LineItems = [new LineItem { Description = "Consulting", Quantity = 1, UnitPrice = total }],
            Subtotal = total,
            Total = total,
            TotalUSD = total,
            Balance = total,
            OriginalCurrency = Data.Settings.Localization.Currency ?? "USD",
            Status = InvoiceStatus.Sent
        };
        invoice.InvoiceNumber = ids.NextInvoiceNumber();
        Data.Invoices.Add(invoice);
        Data.MarkAsModified();
        return invoice;
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync();
        Http.Dispose();
    }

    private async Task CloseAsync()
    {
        if (_closed)
            return;
        _closed = true;
        if (Manager.IsCompanyOpen)
            await Manager.CloseCompanyAsync();
        Manager.Dispose();
    }

    private static CompanyManager NewManager()
    {
        var footer = new FooterService();
        return new CompanyManager(new FileService(new CompressionService(), footer, new EncryptionService()),
            new GlobalSettingsService(new TestPlatform()), footer);
    }

    // Mirrors the app: the secret goes only once it is safely in the company file.
    private string? OwnerSecretFor(string companyUid)
    {
        var data = Manager.CompanyData;
        var sync = data?.Settings.MobileSync;
        if (data == null || sync == null || string.IsNullOrEmpty(sync.OwnerSecretBase64))
            return null;
        if (companyUid.Length > 0 && companyUid != sync.CompanyUid)
            return null;
        if (Sync.IsSettlingIdentity(data))
            return null;
        return sync.OwnerSecretBase64;
    }

    /// <summary>The app's sync host over this run's CompanyManager, with fixed exchange rates so nothing reaches the network.</summary>
    private sealed class Host(HarnessDesktop desk) : IPhoneSyncHost
    {
        public bool IsCurrent(CompanyData data) => !desk._closed && ReferenceEquals(desk.Manager.CompanyData, data);

        public Task EnsureReceiptsLoadedAsync() => desk.Manager.EnsureReceiptsLoadedAsync();

        public Task<bool?> BookAndSaveAsync(CompanyData data, string receivingPath, Func<bool> book, CancellationToken ct) =>
            desk.Manager.SavePhoneBookingAsync(data, receivingPath, () =>
            {
                var changed = book();
                if (changed && desk.SaveFails)
                    throw new IOException("The harness made the disk refuse the save.");
                return changed;
            }, ct);

        public PhoneReceiverPlace? ReceiverPlace(CompanyData data) =>
            IsCurrent(data) && desk.Manager.CurrentFilePath is { } path ? new PhoneReceiverPlace(desk.DeviceIdentity, path, desk.ComputerName) : null;

        public async Task<bool> SaveSettingsAsync(CompanyData data, CancellationToken ct) =>
            !desk.SaveFails && IsCurrent(data) && await desk.Manager.SaveSettingsOnlyAsync(ct);

        public void MarkChanged(CompanyData data)
        {
            data.MarkAsModified();
            if (IsCurrent(data))
                desk.Manager.MarkChangedWithoutUndo();
        }

        public Task<decimal?> FetchRateAsync(string currency, DateTime date) => Task.FromResult<decimal?>(UsdConversion.IsUsd(currency) ? 1m : 0.75m);
    }

    /// <summary>The app's snapshot source, describing this computer the way the app does.</summary>
    private sealed class SnapshotSource(HarnessDesktop desk) : IPhoneSnapshotSource
    {
        public PhoneSnapshot Build(CompanyData data, PhoneSnapshotRequest request) =>
            SnapshotBuilderV2.Build(data, new SnapshotV2Context
            {
                CompanyUid = request.CompanyUid,
                LineageId = request.LineageId,
                Revision = request.Revision,
                FileSavedAt = desk.Manager.CurrentFilePath is { } path && File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null,
                InstallId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("ArgoBooks_PhoneInstall:" + desk.DeviceIdentity)), 0, 8)
                    .ToLowerInvariant(),
                DesktopVersion = "2.0.28",
                Plan = SnapPlans.Premium,
                InvoiceSend = desk.Invoices is not HeldPhoneInvoiceHandler && desk.Portal.IsConfigured,
                OpKinds = request.OpKinds,
                HistoryYears = request.HistoryYears,
                SalesTaxRules = desk.Rules
            });

        public string ContentHash(PhoneSnapshot snapshot) => SnapshotBuilderV2.ContentHash(snapshot);

        public string Seal(PhoneSnapshot snapshot, string syncKeyBase64) => SnapshotBuilderV2.Seal(snapshot, syncKeyBase64);
    }

    private sealed class TestPlatform : IPlatformService
    {
        private readonly string _appData = TestTempFolder.New("argo-e2e-appdata-");

        public PlatformType Platform => PlatformType.Linux;
        public string GetAppDataPath() => _appData;
        public string GetCachePath() => Path.GetTempPath();
        public void EnsureDirectoryExists(string path) => Directory.CreateDirectory(path);
        public bool SupportsFileSystem => true;
        public bool SupportsNativeDialogs => false;
        public bool SupportsBiometrics => false;
        public Task<bool> IsBiometricAvailableAsync() => Task.FromResult(false);
        public Task<string> GetBiometricAvailabilityDetailsAsync() => Task.FromResult("Not supported");
        public Task<bool> AuthenticateWithBiometricAsync(string reason) => Task.FromResult(false);
        public void StorePasswordForBiometric(string fileId, string password) { }
        public string? GetPasswordForBiometric(string fileId) => null;
        public void ClearPasswordForBiometric(string fileId) { }
        public bool SupportsAutoUpdate => false;
        public int MaxRecentCompanies => 10;
        public string NormalizePath(string path) => path;
        public string CombinePaths(params string[] paths) => Path.Combine(paths);
        public string GetMachineId() => "e2e-machine";
        public StringComparer PathComparer => StringComparer.OrdinalIgnoreCase;
    }
}
