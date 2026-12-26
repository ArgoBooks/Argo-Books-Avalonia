using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Tests.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>The sample company's snapshot seals under the server's limit and opens to the same books; ARGO_SNAPSHOT_FIXTURE names a file to also write it to as readable JSON for the phone app.</summary>
public class SampleSnapshotFixtureTests(ITestOutputHelper output) : ModalViewModelTestBase
{
    private const long MaxSealedBytes = 2 * 1024 * 1024;

    [Fact]
    public async Task SampleSnapshot_SealsUnder2MB_AndOpensToTheSameBooks()
    {
        UseNoExchangeRates();
        var rules = SalesTaxRulesService.BuiltInOnly();
        var data = await SnapshotV2TestSupport.OpenShippedSampleAsync(rules);
        SnapshotV2TestSupport.UseRates(data.Settings.Localization.Currency, SnapshotV2TestSupport.DaysToPrice(data).Select(d => (d, 1m)));

        // Examples of each result the phone shows, and one expense it sent, so the fixture covers them.
        var at = DateTime.UtcNow.AddMinutes(-30);
        var fromPhone = data.Expenses.OrderByDescending(e => e.Date).First();
        fromPhone.PhoneUid = "3f2a9c1e-phone-sample";
        data.PhoneSync.RecentResults.Add(new PhoneOpResult
        {
            OpId = "op-sample-booked", Status = PhoneOpStatus.Booked, RecordKind = PhoneRecordKinds.Expense, RecordId = fromPhone.Id,
            RecordLabel = fromPhone.Description, At = at
        });
        data.PhoneSync.RecentResults.Add(new PhoneOpResult
        {
            OpId = "op-sample-rejected", Status = PhoneOpStatus.Rejected, Code = PhoneOpCodes.AlreadyPaid,
            Message = "This invoice was already paid in full.", RecordKind = PhoneRecordKinds.Invoice, At = at.AddMinutes(5)
        });
        data.PhoneSync.RecentResults.Add(new PhoneOpResult
        {
            OpId = "op-sample-held", Status = PhoneOpStatus.Held, Code = PhoneOpCodes.UnsupportedKind,
            Message = "Update Argo Books on your computer to add this.", At = at.AddMinutes(10)
        });

        var snapshot = SnapshotBuilderV2.Build(data, SnapshotV2TestSupport.Context(rules, revision: 42));
        var envelope = SnapshotBuilderV2.Seal(snapshot, SnapshotV2TestSupport.SyncKey);
        var sealedBytes = envelope.Length;
        var jsonBytes = SnapshotBuilderV2.Serialize(snapshot).Length;
        output.WriteLine($"Sample snapshot: {jsonBytes:N0} bytes of JSON, {sealedBytes:N0} bytes sealed.");

        Assert.True(sealedBytes < MaxSealedBytes, $"The sealed sample snapshot is {sealedBytes:N0} bytes.");

        var header = SyncEnvelope.PeekHeader(envelope)!;
        Assert.Equal((EnvelopeKinds.Snapshot, SnapshotBuilderV2.EnvelopeId(snapshot), SnapshotV2TestSupport.CompanyUid, true),
            (header.Kind, header.Id, header.CompanyUid, header.Gzip));
        var opened = SyncJson.Deserialize<PhoneSnapshot>(SyncEnvelope.Open(envelope, SnapshotV2TestSupport.SyncKey,
            new EnvelopeExpectation(EnvelopeKinds.Snapshot, SnapshotV2TestSupport.CompanyUid, SnapshotBuilderV2.EnvelopeId(snapshot))));
        Assert.Equal(SnapshotBuilderV2.ContentHash(snapshot), SnapshotBuilderV2.ContentHash(opened));
        Assert.Equal(3, opened.AppliedOps.Count);
        Assert.Contains(opened.Lists.Transactions, t => t.PhoneUid == "3f2a9c1e-phone-sample");

        if (Environment.GetEnvironmentVariable("ARGO_SNAPSHOT_FIXTURE") is { Length: > 0 } path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            await File.WriteAllBytesAsync(path, SnapshotBuilderV2.Serialize(snapshot, indented: true));
            output.WriteLine($"Wrote {path}");
        }
    }

    [Fact]
    public async Task ContentHash_IgnoresWhenItWasBuiltAndTheSaveCount_ButNotTheBooks()
    {
        UseNoExchangeRates();
        var rules = SalesTaxRulesService.BuiltInOnly();
        var data = await SnapshotV2TestSupport.OpenShippedSampleAsync(rules);

        var first = SnapshotBuilderV2.Build(data, SnapshotV2TestSupport.Context(rules, revision: 1, generatedAt: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
        var later = SnapshotBuilderV2.Build(data, SnapshotV2TestSupport.Context(rules, revision: 2, generatedAt: new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc)));
        Assert.NotEqual(SnapshotBuilderV2.EnvelopeId(first), SnapshotBuilderV2.EnvelopeId(later));
        Assert.Equal(SnapshotBuilderV2.ContentHash(first), SnapshotBuilderV2.ContentHash(later));

        var invoice = data.Invoices.First(i => first.Lists.Invoices.Any(shown => shown.Id == i.Id));
        var revision = SnapshotBuilderV2.InvoiceRevision(invoice);
        invoice.Notes += " Thanks again.";
        Assert.Equal(revision, SnapshotBuilderV2.InvoiceRevision(invoice));
        invoice.Total += 1m;
        Assert.NotEqual(revision, SnapshotBuilderV2.InvoiceRevision(invoice));

        var changed = SnapshotBuilderV2.Build(data, SnapshotV2TestSupport.Context(rules, revision: 2));
        Assert.NotEqual(SnapshotBuilderV2.ContentHash(first), SnapshotBuilderV2.ContentHash(changed));
    }
}
