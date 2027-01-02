using ArgoBooks.Mobile.Tests.Features.Capture;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Features.More;
using ArgoBooks.Shared.Mobile.V2;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Features.More;

public class CompanyRemovalFilesTests
{
    [Fact]
    public async Task Removing_a_company_deletes_its_receipt_reads_and_keeps_the_other_companys()
    {
        var store = CaptureSample.Store();
        await store.SaveAsync(new CaptureRecord { DraftId = "d1", CompanyUid = "co-1", ReadState = ReadState.Read, Read = CaptureSample.BistroRead() });
        await store.SaveAsync(new CaptureRecord { DraftId = "d2", CompanyUid = "co-2", ReadState = ReadState.Read, Read = CaptureSample.BistroRead() });
        var hub = FakeBooksHub.FromSnapshot(CaptureSample.Snapshot());

        await CompanyRemoval.RemoveAsync(hub, "co-1", store);

        Assert.Empty(await store.LoadAllAsync("co-1"));
        Assert.Single(await store.LoadAllAsync("co-2"));
    }
}
