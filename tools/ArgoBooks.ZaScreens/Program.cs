using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Threading;

namespace ArgoBooks.ZaScreens;

/// <summary>Renders the South African payroll design's screens from the real app to PNG, light and dark, and its documents to PDF and PNG, with no window.</summary>
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var options = Options.Parse(args);
        if (options is null)
        {
            Console.WriteLine(Options.Usage);
            return 2;
        }

        if (options.List)
        {
            foreach (var screen in ScreenCatalog.Screens)
                Console.WriteLine($"{screen.Name,-32} {screen.Group,-12} {screen.Description}");
            foreach (var document in ScreenCatalog.Documents)
                Console.WriteLine($"{document.Name,-32} {document.Group,-12} {document.Description} (PDF)");
            return 0;
        }

        var screens = ScreenCatalog.Screens.Where(s => options.Wants(s.Name, s.Group)).ToList();
        var documents = ScreenCatalog.Documents.Where(d => options.Wants(d.Name, d.Group)).ToList();
        if (screens.Count == 0 && documents.Count == 0)
        {
            Console.WriteLine("Nothing matches. Use --list to see every screen; end a name with * to take every screen starting with it.");
            return 2;
        }

        Sandbox.Prepare(Path.Combine(AppContext.BaseDirectory, "sandbox-appdata"));
        Sandbox.UseOwnTemp(Path.Combine(Path.GetTempPath(), "argo-za-screens"));
        var lifetime = new ClassicDesktopStyleApplicationLifetime { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false, Fps = 30 })
            .WithInterFont()
            .SetupWithLifetime(lifetime);
        Sandbox.SilenceTelemetry();
        Sandbox.ReleaseLinks();
        Sandbox.SkipRateChecks();

        var failures = 0;
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                failures = await RunAsync(lifetime.MainWindow!, options, screens, documents);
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

    private static async Task<int> RunAsync(Window window, Options options, List<ZaScreen> screens, List<ZaDocument> documents)
    {
        Directory.CreateDirectory(options.Out);
        var failures = 0;

        // Documents need the session too, for the open company that the app's renderers read from.
        var session = await AppSession.StartAsync(window);
        if (screens.Count > 0)
        {
            foreach (var dark in options.Themes)
            {
                session.UseTheme(dark);
                await Task.Delay(800);
                var theme = dark ? "dark" : "light";
                foreach (var screen in screens)
                {
                    var path = Path.Combine(options.Out, $"{screen.Name}-{theme}.png");
                    var failed = Path.Combine(options.Out, $"{screen.Name}-{theme}-failed.png");
                    var watch = Stopwatch.StartNew();
                    try
                    {
                        await session.ResetAsync();
                        await screen.Show(new ScreenContext(session, dark));
                        // Long enough for a window's opening animation and the page's layout to finish.
                        await Task.Delay(1200);
                        session.Save(path);
                        File.Delete(failed);
                        Console.WriteLine($"{path}  {watch.ElapsedMilliseconds} ms");
                    }
                    catch (Exception ex)
                    {
                        failures++;
                        session.Save(failed);
                        Console.WriteLine($"{screen.Name} ({theme}) did not render: {ex}");
                    }
                }
            }
            await session.ResetAsync();
        }

        foreach (var document in documents)
        {
            try
            {
                var context = new DocumentContext(options.Out, document.Name);
                await document.Make(context);
                if (context.Written.Count == 0)
                    throw new InvalidOperationException("It saved nothing: call SavePdfAsync.");
                foreach (var file in context.Written)
                    Console.WriteLine(file);
            }
            catch (Exception ex)
            {
                failures++;
                Console.WriteLine($"{document.Name} did not render: {ex}");
            }
        }
        return failures;
    }
}

internal sealed class Options
{
    public const string DefaultOut = @"C:\Users\evand\Desktop\Argo-Books-Avalonia\docs\superpowers\plans\za-sg-payroll\screens\za";

    public const string Usage = $"""
        ArgoBooks.ZaScreens renders the South African payroll design's screens to PNG and its documents to PDF and PNG.

          --list                    list every registered screen and document with its group
          --screen <names>          what to render, comma separated; end a name with * for everything starting with it (Z3*)
          --group <names>           every screen and document of these groups, comma separated (Filings)
          --theme light|dark|both   default both; documents have no theme
          --out <folder>            default {DefaultOut}

        With no --screen or --group, everything is rendered. Screens are saved as <name>-light.png and <name>-dark.png,
        documents as <name>.pdf and <name>.png, with <name>-page2.png and so on for longer ones.
        """;

    private readonly List<string> _screens = [];
    private readonly List<string> _groups = [];

    public bool List { get; private set; }

    public string Out { get; private set; } = DefaultOut;

    public bool[] Themes { get; private set; } = [false, true];

    public bool Wants(string name, string group) =>
        (_screens.Count == 0 && _groups.Count == 0)
        || _groups.Any(g => g.Equals(group, StringComparison.OrdinalIgnoreCase))
        || _screens.Any(wanted => wanted.EndsWith('*')
            ? name.StartsWith(wanted.TrimEnd('*'), StringComparison.OrdinalIgnoreCase)
            : name.Equals(wanted, StringComparison.OrdinalIgnoreCase));

    public static Options? Parse(string[] args)
    {
        var options = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
            string[] List() => Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            switch (args[i])
            {
                case "--list": options.List = true; break;
                case "--screen": options._screens.AddRange(List()); break;
                case "--group": options._groups.AddRange(List()); break;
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

        var unknown = options._groups.Where(g => !ScreenCatalog.Groups.Contains(g, StringComparer.OrdinalIgnoreCase)).ToList();
        if (unknown.Count > 0)
        {
            Console.WriteLine($"No group is called {string.Join(", ", unknown)}. The groups are {string.Join(", ", ScreenCatalog.Groups)}.");
            return null;
        }
        return options;
    }
}
