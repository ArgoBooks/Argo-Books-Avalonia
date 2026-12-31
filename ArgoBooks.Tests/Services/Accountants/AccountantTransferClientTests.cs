using System.Text.Json;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountants;
using Xunit;

namespace ArgoBooks.Tests.Services.Accountants;

/// <summary>Reading what the website lists as sent through Argo, and refusing downloads from anywhere else.</summary>
public class AccountantTransferClientTests
{
    [Fact]
    public void ReadTransfers_ReadsChangesWaitingForTheClient()
    {
        using var json = JsonDocument.Parse("""
            {"success":true,"transfers":[
              {"transfer_id":"abc123","kind":"changes","copy_id":"copy-1","state":"ready","created_at":"2026-12-30 10:00:00",
               "accepted_at":null,"download_url":"https://argorobots.com/api/accountant/transfer/download.php?token=t","from":"Priya Shah","note":"Done"},
              {"transfer_id":"def456","kind":"copy","copy_id":"copy-1","state":"downloaded","accepted_at":null,"download_url":null},
              {"kind":"changes"}
            ]}
            """);

        var transfers = AccountantTransferClient.ReadTransfers(json.RootElement);

        Assert.Equal(2, transfers.Count);
        var changes = transfers[0];
        Assert.Equal(TransferKind.Changes, changes.Kind);
        Assert.Equal("copy-1", changes.CopyId);
        Assert.Equal("Priya Shah", changes.From);
        Assert.Equal("ready", changes.State);
        Assert.Equal(new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc), changes.SentAt);
        Assert.Null(changes.AcceptedAt);
        Assert.Equal(TransferKind.Copy, transfers[1].Kind);
    }

    [Fact]
    public async Task Download_RefusesAnAddressOutsideArgo()
    {
        var client = new AccountantTransferClient();
        var path = Path.Combine(Path.GetTempPath(), "argo-transfer-" + Guid.NewGuid().ToString("N"));

        var ex = await Assert.ThrowsAsync<AccountantTransferException>(() => client.DownloadAsync("https://example.com/file.argochanges", path));

        Assert.Equal("NOT_ARGO", ex.Code);
        Assert.False(File.Exists(path));
    }
}
