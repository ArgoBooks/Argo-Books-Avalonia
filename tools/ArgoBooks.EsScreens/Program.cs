using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Threading;

namespace ArgoBooks.EsScreens;

/// <summary>Renders the Spain design's screens from the real app to PNG, with no window.</summary>
internal static class Program
{
    // The sample businesses are in Spain, so every time on screen shows as it would on a computer in Madrid.
    private static void ShowTimesAsInMadrid()
    {
        var cache = typeof(TimeZoneInfo).GetField("s_cachedData", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null)
                    ?? throw new InvalidOperationException("TimeZoneInfo no longer keeps its cache where the screens tool expects it.");
        var local = cache.GetType().GetField("_localTimeZone", BindingFlags.NonPublic | BindingFlags.Instance)
                    ?? throw new InvalidOperationException("TimeZoneInfo no longer keeps the local zone where the screens tool expects it.");
        local.SetValue(cache, TimeZoneInfo.FindSystemTimeZoneById("Romance Standard Time"));
    }

    [STAThread]
    public static int Main(string[] args)
    {
        ShowTimesAsInMadrid();
        var options = Options.Parse(args);
        if (options is null)
        {
            Console.WriteLine(Options.Usage);
            return 2;
        }

        if (options.List)
        {
            foreach (var screen in ScreenCatalog.Screens)
                Console.WriteLine($"{screen.Name,-32} {screen.Description}");
            return 0;
        }

        var screens = ScreenCatalog.Screens.Where(s => options.Wants(s.Name)).ToList();
        if (screens.Count == 0)
        {
            Console.WriteLine("Nothing matches. Use --list to see every screen; end a name with * to take every screen starting with it.");
            return 2;
        }

        Sandbox.Prepare(Path.Combine(AppContext.BaseDirectory, "sandbox-appdata"));
        Sandbox.UseOwnTemp(Path.Combine(AppContext.BaseDirectory, "sandbox-temp"));
        var lifetime = new ClassicDesktopStyleApplicationLifetime { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false, Fps = 30 })
            .WithInterFont()
            .SetupWithLifetime(lifetime);
        Sandbox.SilenceTelemetry();
        Sandbox.ReleaseLinks();

        var failures = 0;
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                failures = await RunAsync(lifetime.MainWindow!, options, screens);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                failures++;
            }
            lifetime.Shutdown(failures == 0 ? 0 : 1);
        });
        lifetime.Start();
        return failures == 0 ? 0 : 1;
    }

    private static async Task<int> RunAsync(Window window, Options options, List<EsScreen> screens)
    {
        var failures = 0;
        var session = await AppSession.StartAsync(window);
        SpanishScreens.Session = session;
        foreach (var dark in options.Themes)
        {
            session.UseTheme(dark);
            await Task.Delay(800);
            var theme = dark ? "dark" : "light";
            var folder = Path.Combine(options.Out, theme);
            Directory.CreateDirectory(folder);
            foreach (var screen in screens)
            {
                var path = Path.Combine(folder, $"{screen.Name}.png");
                var watch = Stopwatch.StartNew();
                if (screen.Document is { } document)
                {
                    try
                    {
                        var context = new DocumentContext(folder, screen.Name);
                        await document(context);
                        foreach (var written in context.Written)
                            Console.WriteLine($"{written}  {watch.ElapsedMilliseconds} ms");
                    }
                    catch (Exception ex)
                    {
                        failures++;
                        Console.WriteLine($"{screen.Name} did not render: {ex}");
                    }
                    continue;
                }
                try
                {
                    await session.ResetAsync();
                    await screen.Show!(new ScreenContext(session, dark));
                    session.ParkPointer();
                    // Long enough for a window's opening animation and the page's layout to finish.
                    await Task.Delay(1200);
                    session.Save(path);
                    Console.WriteLine($"{path}  {watch.ElapsedMilliseconds} ms");
                }
                catch (Exception ex)
                {
                    failures++;
                    session.Save(Path.Combine(folder, $"{screen.Name}-failed.png"));
                    Console.WriteLine($"{screen.Name} ({theme}) did not render: {ex}");
                }
            }
        }
        await session.ResetAsync();
        return failures;
    }
}

internal sealed class Options
{
    public const string DefaultOut = @"C:\Users\evand\Downloads\Argo Books new screens\03 Spain";

    public const string Usage = $"""
        ArgoBooks.EsScreens renders the Spain design's screens to PNG.

          --list                    list every registered screen
          --screen <names>          what to render, comma separated; end a name with * for everything starting with it (14*)
          --theme light|dark|both   default both
          --out <folder>            default {DefaultOut}

        With no --screen, everything but the 99-check screens is rendered. Screens are saved as <out>\light\<name>.png and <out>\dark\<name>.png;
        documents, which have no theme, are saved as a PDF and a PNG of each page in each theme's folder.
        """;

    private readonly List<string> _screens = [];

    public bool List { get; private set; }

    public string Out { get; private set; } = DefaultOut;

    public bool[] Themes { get; private set; } = [false, true];

    // The shared-window checks are drawn only when asked for, since they aren't part of the design.
    public bool Wants(string name) =>
        _screens.Count == 0 ? !name.StartsWith(SharedCheckScreens.Prefix, StringComparison.Ordinal)
        : _screens.Any(wanted => wanted.EndsWith('*')
            ? name.StartsWith(wanted.TrimEnd('*'), StringComparison.OrdinalIgnoreCase)
            : name.Equals(wanted, StringComparison.OrdinalIgnoreCase));

    public static Options? Parse(string[] args)
    {
        var options = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
            switch (args[i])
            {
                case "--list": options.List = true; break;
                case "--screen": options._screens.AddRange(Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                case "--out": options.Out = Path.GetFullPath(Next()); break;
                case "--theme":
                    options.Themes = Next().ToLowerInvariant() switch
                    {
                        "light" => [false],
                        "dark" => [true],
                        _ => [false, true]
                    };
                    break;
                case "-h" or "--help": return null;
                default:
                    Console.WriteLine($"Unknown option {args[i]}");
                    return null;
            }
        }
        return options;
    }
}
