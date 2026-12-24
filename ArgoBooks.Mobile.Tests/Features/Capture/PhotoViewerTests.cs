using ArgoBooks.Mobile.Tests.UI;
using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Features.Capture.Photos;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Shell;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Features.Capture;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class PhotoViewerTests
{
    [Fact]
    public void ClosingTheViewer_LeavesTheReceiptBeingCheckedOpen()
    {
        var root = new AppRoot();
        MobileApp.Attach(root);
        var check = new DetailPage { ShowClose = true };
        root.Modals.Push(check, RouteRequest.Parse("capture/check"), null);
        var viewer = new PhotoViewerPage(new PhotoSet([], 0));
        root.Navigator.Push(viewer, PhotoViewerPage.Route);

        viewer.BackCommand!.Execute(null);

        Assert.Equal(1, root.Modals.Depth);
        Assert.Same(check, root.Modals.Top);
    }
}
