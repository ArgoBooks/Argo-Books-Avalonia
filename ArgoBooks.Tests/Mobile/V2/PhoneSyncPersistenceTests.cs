using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>What the file remembers about its phones survives closing and reopening it, since losing it would book a phone's items twice.</summary>
public class PhoneSyncPersistenceTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"argo-phone-sync-{Guid.NewGuid():N}.argo");
    private readonly List<string> _temps = [];

    private static FileService Service() => new(new CompressionService(), new FooterService(), new EncryptionService());

    [Fact]
    public async Task PhoneSyncStateAndPhoneUids_SurviveASaveAndReopen()
    {
        var service = Service();
        await service.CreateCompanyAsync(_file, "Phone Sync Co");
        var temp = await Open(service);
        var data = await service.LoadCompanyDataAsync(temp);

        var at = new DateTime(2026, 11, 3, 14, 5, 6, DateTimeKind.Utc);
        data.PhoneSync.AppliedOpIds.UnionWith(["op-1", "op-2", "op-3"]);
        data.PhoneSync.RecentResults.Add(new PhoneOpResult
        {
            OpId = "op-1", Status = PhoneOpStatus.Booked, RecordKind = PhoneRecordKinds.Expense, RecordId = "EXP-1",
            RecordLabel = "Paper Co $12.50", At = at
        });
        data.PhoneSync.RecentResults.Add(new PhoneOpResult
        {
            OpId = "op-2", Status = PhoneOpStatus.Rejected, Code = PhoneOpCodes.AlreadyPaid, Message = "INV-7 is already paid.", At = at.AddMinutes(1)
        });
        data.PhoneSync.Held.Add(new HeldPhoneItem
        {
            ServerId = 42, Ciphertext = "v2.AAAA", OpId = "op-9", Reason = PhoneOpCodes.UnsupportedKind,
            Message = "Update Argo Books to book this.", FirstSeenAt = at, Attempts = 3
        });

        data.Expenses.Add(new Expense { Id = "EXP-1", Date = new DateTime(2026, 11, 3), Total = 12.5m, PhoneUid = "phone-expense" });
        data.Revenues.Add(new Revenue { Id = "REV-1", Date = new DateTime(2026, 11, 3), Total = 40m, PhoneUid = "phone-revenue" });
        data.Receipts.Add(new Receipt { Id = "RCT-1", TransactionId = "EXP-1", TransactionType = "Expense", FileName = "receipt.jpg", PhoneUid = "phone-receipt" });
        data.Payments.Add(new Payment { Id = "PAY-1", InvoiceId = "INV-1", Date = new DateTime(2026, 11, 3), Amount = 40m, PhoneUid = "phone-payment" });
        data.Invoices.Add(new Invoice { Id = "INV-1", InvoiceNumber = "INV-1", IssueDate = new DateTime(2026, 11, 1), DueDate = new DateTime(2026, 12, 1), Total = 40m, PhoneUid = "phone-invoice" });
        data.Trips.Add(new Trip { Id = "TRIP-1", Date = new DateTime(2026, 11, 2), WhereTo = "Client", Distance = 10m, PhoneUid = "phone-trip" });

        var sync = data.Settings.MobileSync;
        sync.Enabled = true;
        sync.CompanyUid = "company-uid";
        sync.SyncKeyBase64 = SnapshotV2TestSupport.SyncKey;
        sync.OwnerSecretBase64 = Convert.ToBase64String(new byte[32]);
        sync.LineageId = "lineage-1";
        sync.SyncRevision = 17;
        sync.LastUploadedSnapshotHash = "abc123";
        sync.ReceiveOnThisCopy = false;

        await service.SaveCompanyDataAsync(temp, data);
        await service.SaveCompanyAsync(_file, temp);

        var reopened = Service();
        var loaded = await reopened.LoadCompanyDataAsync(await Open(reopened));

        Assert.Equal(new[] { "op-1", "op-2", "op-3" }, loaded.PhoneSync.AppliedOpIds.Order());
        Assert.Collection(loaded.PhoneSync.RecentResults,
            booked => Assert.Equal(("op-1", PhoneOpStatus.Booked, (string?)null, PhoneRecordKinds.Expense, "EXP-1", "Paper Co $12.50", at),
                (booked.OpId, booked.Status, booked.Code, booked.RecordKind, booked.RecordId, booked.RecordLabel, booked.At.ToUniversalTime())),
            rejected => Assert.Equal(("op-2", PhoneOpStatus.Rejected, PhoneOpCodes.AlreadyPaid, "INV-7 is already paid."),
                (rejected.OpId, rejected.Status, rejected.Code, rejected.Message)));
        var held = Assert.Single(loaded.PhoneSync.Held);
        Assert.Equal((42L, "v2.AAAA", "op-9", PhoneOpCodes.UnsupportedKind, "Update Argo Books to book this.", at, 3),
            (held.ServerId, held.Ciphertext, held.OpId, held.Reason, held.Message, held.FirstSeenAt.ToUniversalTime(), held.Attempts));

        Assert.Equal("phone-expense", Assert.Single(loaded.Expenses).PhoneUid);
        Assert.Equal("phone-revenue", Assert.Single(loaded.Revenues).PhoneUid);
        Assert.Equal("phone-receipt", Assert.Single(loaded.Receipts).PhoneUid);
        Assert.Equal("phone-payment", Assert.Single(loaded.Payments).PhoneUid);
        Assert.Equal("phone-invoice", Assert.Single(loaded.Invoices).PhoneUid);
        Assert.Equal("phone-trip", Assert.Single(loaded.Trips).PhoneUid);

        var reloaded = loaded.Settings.MobileSync;
        Assert.Equal((true, "company-uid", SnapshotV2TestSupport.SyncKey, sync.OwnerSecretBase64, "lineage-1", 17L, "abc123", false),
            (reloaded.Enabled, reloaded.CompanyUid, reloaded.SyncKeyBase64, reloaded.OwnerSecretBase64, reloaded.LineageId,
                reloaded.SyncRevision, reloaded.LastUploadedSnapshotHash, reloaded.ReceiveOnThisCopy));
    }

    [Fact]
    public async Task AFileSavedBeforePhoneSync_OpensWithAnEmptyState()
    {
        var service = Service();
        await service.CreateCompanyAsync(_file, "Older Co");
        var temp = await Open(service);
        File.Delete(Path.Combine(temp, "phoneSync.json"));

        var data = await service.LoadCompanyDataAsync(temp);

        Assert.Empty(data.PhoneSync.AppliedOpIds);
        Assert.Empty(data.PhoneSync.RecentResults);
        Assert.Empty(data.PhoneSync.Held);
        Assert.True(data.Settings.MobileSync.ReceiveOnThisCopy);
    }

    private async Task<string> Open(FileService service)
    {
        var temp = await service.OpenCompanyAsync(_file);
        _temps.Add(temp);
        return temp;
    }

    public void Dispose()
    {
        foreach (var temp in _temps)
        {
            try { if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        try { if (File.Exists(_file)) File.Delete(_file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        GC.SuppressFinalize(this);
    }
}
