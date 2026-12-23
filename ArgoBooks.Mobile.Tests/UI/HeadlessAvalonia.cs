using Avalonia;
using Avalonia.Headless;

namespace ArgoBooks.Mobile.Tests.UI;

/// <summary>Starts Avalonia without a window once, so view models can build icons and brushes in tests.</summary>
internal static class HeadlessAvalonia
{
    private static readonly Lazy<bool> Started = new(() =>
    {
        AppBuilder.Configure<Application>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true })
            .SetupWithoutStarting();
        return true;
    });

    public static void Ensure() => _ = Started.Value;
}
