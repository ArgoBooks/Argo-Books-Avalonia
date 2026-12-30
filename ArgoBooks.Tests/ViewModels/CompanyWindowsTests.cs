using System.Reflection;
using ArgoBooks.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Closing a company closes every window that shows or changes its records, for every country, so none is left open on the next company.</summary>
public class CompanyWindowsTests : ModalViewModelTestBase
{
    // The app's own windows, which stay open while one company closes and the next opens.
    private static readonly HashSet<Type> AppWindows =
    [
        typeof(CreateCompanyViewModel), typeof(PasswordPromptModalViewModel), typeof(UnsavedChangesDialogViewModel),
        typeof(CheckForUpdateModalViewModel), typeof(UpgradeModalViewModel), typeof(UpdateEmailModalViewModel)
    ];

    [Fact]
    public void ClosingTheCompany_ClosesEveryCompanyWindow_AndLeavesTheAppsOwn()
    {
        var shell = new AppShellViewModel();
        var opened = new List<(object Window, PropertyInfo Flag)>();
        foreach (var property in typeof(AppShellViewModel).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(p => typeof(ObservableObject).IsAssignableFrom(p.PropertyType) && p.GetIndexParameters().Length == 0))
        {
            if (property.GetValue(shell) is not { } window)
                continue;
            foreach (var flag in CompanyWindows.OpenFlags(window.GetType()))
            {
                flag.SetValue(window, true);
                if (flag.GetValue(window) is true)
                    opened.Add((window, flag));
            }
        }
        Assert.Contains(opened, o => o.Window is IndiaPayRunModalViewModel);
        Assert.Contains(opened, o => o.Window is PayRunModalsViewModel);
        Assert.Contains(opened, o => o.Window is EwayBillsModalViewModel);
        Assert.Contains(opened, o => o.Window is Gstr1ModalViewModel);

        shell.CloseCompanyWindows();

        var stillOpen = opened.Where(o => o.Flag.GetValue(o.Window) is true).ToList();
        Assert.All(stillOpen, o => Assert.Contains(o.Window.GetType(), AppWindows));
        Assert.Contains(stillOpen, o => o.Window is PasswordPromptModalViewModel);
    }

    [Fact]
    public async Task ClosingTheCompany_CancelsTheShopifyPreview_AndClosesTheReceiptViewer()
    {
        var preview = new ShopifyImportPreviewViewModel();
        var answer = preview.ShowAsync([], "December");
        var viewer = new ReceiptViewerModalViewModel { IsOpen = true };

        CompanyWindows.Close(preview);
        CompanyWindows.Close(viewer);

        Assert.True(answer.IsCompleted);
        Assert.False(await answer);
        Assert.False(preview.IsOpen);
        Assert.False(viewer.IsOpen);
    }
}
