using Avalonia.Controls.Primitives;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Services;

/// <summary>Scales the whole app, text and layout together, by a percentage kept in the computer's settings.</summary>
public class ZoomService
{
    /// <summary>The zoom levels offered, as percentages.</summary>
    public static IReadOnlyList<int> Levels { get; } = [90, 100, 110, 125, 150];

    public const int Default = 100;

    private IGlobalSettingsService? _globalSettingsService;

    public static ZoomService Instance => field ??= new ZoomService();

    /// <summary>The current zoom, as a percentage.</summary>
    public int CurrentZoom { get; private set; } = Default;

    public double Scale => CurrentZoom / 100.0;

    public event EventHandler? ZoomChanged;

    /// <summary>Loads the saved zoom. Runs before any window is built, so the first frame is already at that size.</summary>
    public void Initialize(IGlobalSettingsService? settingsService)
    {
        _globalSettingsService = settingsService;

        // Pop-ups open in windows of their own, so they take the zoom from the control they open from.
        Popup.InheritsTransformProperty.OverrideDefaultValue<Popup>(true);

        CurrentZoom = Nearest(settingsService?.GetSettings()?.Ui.Zoom ?? Default);
    }

    public void SetZoom(int percent)
    {
        var zoom = Nearest(percent);
        if (zoom == CurrentZoom)
            return;

        CurrentZoom = zoom;
        if (_globalSettingsService?.GetSettings() is { } settings)
        {
            settings.Ui.Zoom = zoom;
            _globalSettingsService.SaveSettings(settings);
        }
        ZoomChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ZoomIn() => SetZoom(Levels.FirstOrDefault(l => l > CurrentZoom, Levels[^1]));

    public void ZoomOut() => SetZoom(Levels.LastOrDefault(l => l < CurrentZoom, Levels[0]));

    public void Reset() => SetZoom(Default);

    /// <summary>The offered level closest to a percentage, so a hand-edited settings file cannot set a size the screens were never checked at.</summary>
    public static int Nearest(int percent) => Levels.MinBy(l => Math.Abs(l - percent));
}
