using System.Collections.ObjectModel;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Shopify preview: what a sync brings in and where each part goes, so nothing is saved until the merchant chooses Import.</summary>
public partial class ShopifyImportPreviewViewModel : ViewModelBase
{
    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    public ObservableCollection<ShopifyPreviewRow> Rows { get; } = [];

    private TaskCompletionSource<bool>? _completionSource;

    /// <summary>Shows the rows and returns true when the merchant chooses Import.</summary>
    public Task<bool> ShowAsync(IReadOnlyList<ShopifyPreviewRow> rows, string subtitle)
    {
        _completionSource?.TrySetResult(false);

        Rows.Clear();
        foreach (var row in rows)
            Rows.Add(row);
        Subtitle = subtitle;

        _completionSource = new TaskCompletionSource<bool>();
        IsOpen = true;
        return _completionSource.Task;
    }

    /// <summary>"Since your last sync on December 19. Nothing is saved until you choose Import.", or since the first day offered before the first sync.</summary>
    public static string SubtitleFor(ShopifyIntegrationSettings shopify, DateTime today)
    {
        string Day(DateTime d) => d.ToString(d.Year == today.Year ? "MMMM d" : "MMMM d, yyyy");

        if (shopify.LastSyncTime is { } last)
            return "Since your last sync on {0}. Nothing is saved until you choose Import.".TranslateFormat(Day(last));
        if (shopify.ImportFrom is { } from)
            return "Since {0}. Nothing is saved until you choose Import.".TranslateFormat(Day(from));
        return "Nothing is saved until you choose Import.".Translate();
    }

    [RelayCommand]
    private void Import() => Close(true);

    [RelayCommand]
    private void Cancel() => Close(false);

    private void Close(bool import)
    {
        IsOpen = false;
        _completionSource?.TrySetResult(import);
        _completionSource = null;
    }
}
