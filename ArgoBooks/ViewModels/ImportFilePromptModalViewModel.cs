using System.Collections.ObjectModel;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>What an import prompt says before the file picker opens.</summary>
public sealed class ImportFilePromptOptions
{
    public string Title { get; init; } = "";

    public string Description { get; init; } = "";

    /// <summary>What to fetch and where, one line each.</summary>
    public List<string> Points { get; init; } = [];

    public string ChooseButtonText { get; init; } = "";

    /// <summary>Names the prompt, so "Don't show again" can be remembered for it.</summary>
    public string Key { get; init; } = "";

    /// <summary>
    /// Offers a ready-made file beside the user's own, for the sample company, where someone
    /// exploring has no file of their own. Empty offers none.
    /// </summary>
    public string SampleButtonText { get; init; } = "";
}

/// <summary>What the person picked in an import prompt.</summary>
public enum ImportFileChoice
{
    Cancel,
    ChooseFile,
    UseSample
}

/// <summary>
/// Stands in front of the file pickers, because an operating system dialog over an empty
/// company says nothing about which file to find, and somebody without one can only cancel.
/// </summary>
public partial class ImportFilePromptModalViewModel : ViewModelBase
{
    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string _description = "";

    [ObservableProperty]
    private string _chooseButtonText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSample))]
    private string _sampleButtonText = "";

    public bool HasSample => SampleButtonText.Length > 0;

    public ObservableCollection<string> Points { get; } = [];

    [ObservableProperty]
    private bool _dontShowAgain = true;

    public string DontShowAgainLabel => "Don't show again".Translate();

    private TaskCompletionSource<ImportFileChoice>? _completion;
    private string _key = "";

    /// <summary>Returns what the person wants to do next: pick their own file, use the sample, or stop.</summary>
    public Task<ImportFileChoice> ShowAsync(ImportFilePromptOptions options)
    {
        // An import cannot start while another is on screen, so a queue would never
        // be used; replacing a live prompt would silently strand its caller instead.
        if (_completion != null)
        {
            return Task.FromResult(ImportFileChoice.Cancel);
        }

        // A prompt offering the sample always shows, since the sample button is the reason for it.
        if (options.SampleButtonText.Length == 0 && options.Key.Length > 0
            && App.SettingsService?.GlobalSettings.HiddenImportPrompts.Contains(options.Key) == true)
        {
            return Task.FromResult(ImportFileChoice.ChooseFile);
        }

        _key = options.SampleButtonText.Length == 0 ? options.Key : "";
        DontShowAgain = true;
        Title = options.Title;
        Description = options.Description;
        ChooseButtonText = options.ChooseButtonText.Length > 0
            ? options.ChooseButtonText
            : "Choose file".Translate();
        SampleButtonText = options.SampleButtonText;

        Points.Clear();
        foreach (var point in options.Points)
        {
            Points.Add(point);
        }

        _completion = new TaskCompletionSource<ImportFileChoice>();
        IsOpen = true;
        return _completion.Task;
    }

    [RelayCommand]
    private void Choose() => Complete(ImportFileChoice.ChooseFile);

    [RelayCommand]
    private void UseSample() => Complete(ImportFileChoice.UseSample);

    [RelayCommand]
    private void Cancel() => Complete(ImportFileChoice.Cancel);

    private void Complete(ImportFileChoice choice)
    {
        // Only going on to the file remembers the choice, so a prompt cancelled before it was read comes back.
        if (choice == ImportFileChoice.ChooseFile && DontShowAgain && _key.Length > 0 && App.SettingsService is { } settings
            && !settings.GlobalSettings.HiddenImportPrompts.Contains(_key))
        {
            settings.GlobalSettings.HiddenImportPrompts.Add(_key);
            _ = settings.SaveGlobalSettingsAsync();
        }

        IsOpen = false;
        var completion = _completion;
        _completion = null;
        completion?.TrySetResult(choice);
    }
}
