using ArgoBooks.Mobile.UI.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

/// <summary>The full-screen viewer: a list of photo or document paths and the one shown.</summary>
public sealed partial class ViewerViewModel : ObservableObject
{
    private readonly TransactionsHost _host;

    public ViewerViewModel(IReadOnlyList<string> paths, int start = 0, TransactionsHost? host = null)
    {
        _host = host ?? TransactionsHost.Default;
        Paths = paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        Index = Paths.Count == 0 ? 0 : Math.Clamp(start, 0, Paths.Count - 1);
        Update();
    }

    /// <summary>Reads the route: the paths ride along as the parameter, "?start=n" picks the first one shown.</summary>
    public static ViewerViewModel From(RouteRequest request) =>
        new(request.GetParameter<IReadOnlyList<string>>()
            ?? request.GetParameter<string[]>()
            ?? (request.GetParameter<string>() is { } one ? [one] : []),
            request.GetInt("start") ?? 0);

    public IReadOnlyList<string> Paths { get; }

    [ObservableProperty]
    public partial int Index { get; private set; }

    [ObservableProperty]
    public partial string? Current { get; private set; }

    [ObservableProperty]
    public partial string CountText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsImage { get; private set; }

    [ObservableProperty]
    public partial string FileName { get; private set; } = string.Empty;

    public bool HasMany => Paths.Count > 1;

    public bool IsEmpty => Paths.Count == 0;

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private void Previous() => Show(Index - 1);

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private void Next() => Show(Index + 1);

    public bool CanGoPrevious => Index > 0;

    public bool CanGoNext => Index < Paths.Count - 1;

    [RelayCommand]
    private void Close() => _host.Back();

    /// <summary>Hands a PDF or another file the phone can't draw to an app that can.</summary>
    [RelayCommand]
    private async Task OpenElsewhereAsync()
    {
        if (Current is { } path)
            await _host.ShareFileAsync(path, MimeType(path));
    }

    public void Show(int index)
    {
        if (Paths.Count == 0 || index < 0 || index >= Paths.Count || index == Index && Current is not null)
            return;
        Index = index;
        Update();
    }

    public static string MimeType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".heic" => "image/heic",
        ".jpg" or ".jpeg" => "image/jpeg",
        _ => "application/octet-stream"
    };

    private void Update()
    {
        Current = Paths.Count == 0 ? null : Paths[Index];
        CountText = Paths.Count > 1 ? "{0} of {1}".TranslateFormat(Index + 1, Paths.Count) : string.Empty;
        IsImage = Current is not null && ReceiptPhotos.IsImage(Current);
        FileName = Current is null ? string.Empty : Path.GetFileName(Current);
        PreviousCommand.NotifyCanExecuteChanged();
        NextCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanGoPrevious));
        OnPropertyChanged(nameof(CanGoNext));
    }
}
