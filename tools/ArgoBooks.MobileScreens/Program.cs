using System.Diagnostics;
using System.Globalization;
using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Localization;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.Platform.Fakes;
using ArgoBooks.Mobile.UI.Screens;
using ArgoBooks.Shared.Sync.V2;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;

namespace ArgoBooks.MobileScreens;

/// <summary>Renders the phone app's screens to PNG, light and dark, at real phone sizes, with no phone or emulator.</summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        var options = Options.Parse(args);
        if (options is null)
        {
            Console.WriteLine(Options.Usage);
            return 2;
        }

        // Fixed culture and clock, so the same commit always renders the same pixels.
        var culture = CultureInfo.GetCultureInfo("en-GB");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;

        MobileApp.UsePlatform(FakePlatform.Create(Path.Combine(Path.GetTempPath(), "argo-mobile-screens")));

        AppBuilder.Configure<MobileApp>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont()
            .SetupWithoutStarting();

        if (options.List)
        {
            foreach (var screen in ScreenCatalog.All)
                Console.WriteLine($"{screen.Name,-32} {screen.Description}");
            return 0;
        }

        var fixture = options.Fixture
            ?? SampleSnapshot.FindFixture(Environment.CurrentDirectory)
            ?? SampleSnapshot.FindFixture(AppContext.BaseDirectory);
        PhoneSnapshot snapshot;
        if (fixture is not null)
        {
            snapshot = SampleSnapshot.Load(fixture);
            Console.WriteLine($"Sample books: {fixture}");
        }
        else
        {
            snapshot = SampleSnapshot.Minimal();
            Console.WriteLine("Sample books: the small built-in company (no fixture found)");
        }
        // The clock stops at 9:41 on the books' own today, so "Today" and "Due in 3 days" match the sample data.
        var now = new DateTimeOffset(DateTime.SpecifyKind(snapshot.Today.ToDateTime(new TimeOnly(9, 41)), DateTimeKind.Local));

        var jobs = options.AppStore is { } storeFolder ? AppStoreJobs(storeFolder) : ScreenJobs(options);
        if (jobs is null)
            return 2;

        var failures = 0;
        foreach (var (screen, device, dark, path) in jobs)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var watch = Stopwatch.StartNew();
                var size = Render(screen, device, dark, snapshot, fixture, now, options.Language, path);
                var note = size == new PixelSize(device.PixelWidth, device.PixelHeight) ? string.Empty : $"  (came out {size.Width}x{size.Height})";
                Console.WriteLine($"{path}  {watch.ElapsedMilliseconds} ms{note}");
            }
            catch (Exception ex)
            {
                failures++;
                Console.WriteLine($"{screen.Name} {device.Name} {(dark ? "dark" : "light")} did not render: {ex}");
            }
        }
        return failures == 0 ? 0 : 1;
    }

    private static List<(ScreenDefinition Screen, ScreenDevice Device, bool Dark, string Path)>? ScreenJobs(Options options)
    {
        var screens = options.All || options.Screens.Count == 0
            ? ScreenCatalog.All.ToList()
            : ScreenCatalog.All.Where(s => options.Screens.Any(wanted =>
                s.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)
                || s.Name.StartsWith(wanted.TrimEnd('*'), StringComparison.OrdinalIgnoreCase) && wanted.EndsWith('*'))).ToList();
        if (screens.Count == 0)
        {
            Console.WriteLine("No screen matches. Use --list to see them; end a name with * to take every screen that starts with it.");
            return null;
        }

        IReadOnlyList<ScreenDevice> devices = options.Device switch
        {
            "pixel9a" => [ScreenDevice.Pixel9a],
            "compact" => [ScreenDevice.Compact],
            "iphone-6.9" => [ScreenDevice.IPhoneLarge],
            "iphone-6.3" => [ScreenDevice.IPhoneMedium],
            "iphone" => ScreenDevice.IPhones,
            "all" => [.. ScreenDevice.All, .. ScreenDevice.IPhones],
            _ => ScreenDevice.All
        };
        var themes = options.Theme switch
        {
            "light" => new[] { false },
            "dark" => new[] { true },
            _ => new[] { false, true }
        };

        return [.. from screen in screens
                   from device in devices
                   from dark in themes
                   select (screen, device, dark, Path.Combine(options.Out, $"{screen.Name}-{device.Name}-{(dark ? "dark" : "light")}{(options.Language is null ? string.Empty : "-" + options.Language)}.png"))];
    }

    private static List<(ScreenDefinition Screen, ScreenDevice Device, bool Dark, string Path)>? AppStoreJobs(string folder)
    {
        var missing = AppStore.Shots.Where(name => !ScreenCatalog.All.Any(s => s.Name == name)).ToList();
        if (missing.Count > 0)
        {
            Console.WriteLine($"The App Store set names screens that are not registered: {string.Join(", ", missing)}");
            return null;
        }

        var jobs = new List<(ScreenDefinition, ScreenDevice, bool, string)>();
        foreach (var (device, subfolder) in AppStore.Folders)
        {
            for (var i = 0; i < AppStore.Shots.Length; i++)
            {
                var screen = ScreenCatalog.All.First(s => s.Name == AppStore.Shots[i]);
                jobs.Add((screen, device, false, Path.Combine(folder, subfolder, $"{i + 1:00}_{screen.Name}.png")));
            }
        }
        return jobs;
    }

    private static PixelSize Render(ScreenDefinition screen, ScreenDevice device, bool dark, PhoneSnapshot snapshot, string? fixture, DateTimeOffset now, string? language, string path)
    {
        // Every screen starts from fresh fakes and the same clock, so one screen's states never leak into the next.
        MobileApp.UsePlatform(FakePlatform.Create(Path.Combine(Path.GetTempPath(), "argo-mobile-screens")));
        if (language is not null)
            PhoneLanguage.Use(language);
        MobileApp.Clock = new FixedClock(now);
        DisplaySettings.Current.HideAmounts = false;
        DisplaySettings.Current.ApplyCompany(snapshot.Company);
        var context = new ScreenContext(device, dark, snapshot, fixture);
        MobileApp.Hub = context.Hub;

        var size = device.LogicalSize;
        var window = new Window
        {
            Width = size.Width,
            Height = size.Height,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            Content = new PhoneFrame(screen.Build(context), device)
        };
        window.Show();
        window.SetRenderScaling(device.Scale);
        Settle();
        // Transitions that start on first layout (such as the active tab's pill) finish before the picture is taken.
        Thread.Sleep(400);
        Settle();

        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("The headless window rendered nothing.");
        var pixels = frame.PixelSize;
        var target = new PixelSize(device.PixelWidth, device.PixelHeight);
        var seeThrough = 0;
        if (pixels.Width >= target.Width && pixels.Height >= target.Height && pixels != target)
        {
            // The headless window rounds its size up a pixel or two, so the picture is cut to the phone's exact size.
            using var exact = new RenderTargetBitmap(target);
            using (var dc = exact.CreateDrawingContext())
            using (dc.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
            {
                var rect = new Rect(0, 0, target.Width, target.Height);
                dc.DrawImage(frame, rect, rect);
            }
            seeThrough = OpaquePng.Save(exact, path);
            pixels = exact.PixelSize;
        }
        else
        {
            seeThrough = OpaquePng.Save(frame, path);
        }
        window.Close();
        if (seeThrough > 0)
            Console.WriteLine($"{path} had {seeThrough} see-through pixels, saved as if over black");
        return pixels;
    }

    private static void Settle()
    {
        for (var i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }
}

internal sealed class Options
{
    public const string Usage = """
        ArgoBooks.MobileScreens renders the phone app's screens to PNG.

          --list                    list every registered screen
          --screen <names>          screens to render, comma separated; end a name with * for every screen starting with it
          --all                     render every screen (the default when no --screen is given)
          --theme light|dark|both   default both
          --device <name>           pixel9a, compact, iphone-6.9, iphone-6.3, android (the first two), iphone (the last two)
                                    or all; default android
          --out <folder>            default ./screens
          --fixture <path>          sample books JSON (default: .superpowers/mobile/fixtures/sample-snapshot.json found upwards)
          --language <code>         show the app in a language it ships, such as fr or zh-Hans (default English)
          --app-store <folder>      render the App Store listing's ten screenshots, light, at both iPhone sizes, into the
                                    size folders the App Store README names under <folder>

        Files are named <screen>-<device>-<theme>.png, with -<code> added when --language is given, or <order>_<screen>.png for --app-store.
        """;

    public List<string> Screens { get; } = [];
    public bool All { get; private set; }
    public bool List { get; private set; }
    public string Theme { get; private set; } = "both";
    public string Device { get; private set; } = "android";
    public string Out { get; private set; } = Path.Combine(Environment.CurrentDirectory, "screens");
    public string? Fixture { get; private set; }
    public string? Language { get; private set; }
    public string? AppStore { get; private set; }

    public static Options? Parse(string[] args)
    {
        var options = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
            switch (args[i])
            {
                case "--list": options.List = true; break;
                case "--all": options.All = true; break;
                case "--screen": options.Screens.AddRange(Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                case "--theme": options.Theme = Next().ToLowerInvariant(); break;
                case "--device": options.Device = Next().ToLowerInvariant(); break;
                case "--out": options.Out = Path.GetFullPath(Next()); break;
                case "--fixture": options.Fixture = Path.GetFullPath(Next()); break;
                case "--language": options.Language = Next(); break;
                case "--app-store": options.AppStore = Path.GetFullPath(Next()); break;
                case "-h" or "--help": return null;
                default:
                    Console.WriteLine($"Unknown option {args[i]}");
                    return null;
            }
        }
        return options;
    }
}
