using System.Diagnostics;
using System.Reflection;
using ArgoBooks.Core.Services;
using ArgoBooks.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace ArgoBooks.MadeWithScreens;

/// <summary>Prints an invoice page the way the app's invoice PDF service does, in a process of its own, because a web view needs the real window system and the rest of the tool runs without one.</summary>
internal static class PrintWorker
{
    public const string Flag = "--print-worker";

    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

    private static readonly MethodInfo PrintWithLine = typeof(InvoicePdfService).GetMethod("PrintWithLineAsync", Any)!;

    /// <summary>Prints the page in a new process running this tool as a worker, and returns the PDF.</summary>
    public static async Task<byte[]> PrintAsync(string html)
    {
        var work = Edge.WorkName();
        var htmlPath = Path.Combine(Edge.WorkFolder, work + ".html");
        var pdfPath = Path.Combine(Edge.WorkFolder, work + ".pdf");
        await File.WriteAllTextAsync(htmlPath, html);
        File.Delete(pdfPath);

        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in new[] { Flag, htmlPath, pdfPath })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("The print worker did not start.");
        var errors = process.StandardError.ReadToEndAsync();
        _ = process.StandardOutput.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"The print worker did not finish {htmlPath} within 90 seconds.");
        }
        if (process.ExitCode != 0 || !File.Exists(pdfPath))
            throw new InvalidOperationException($"The print worker could not print {htmlPath}. {await errors}");
        return await File.ReadAllBytesAsync(pdfPath);
    }

    /// <summary>The worker itself: prints the page in one file to a PDF in another, and returns the exit code.</summary>
    public static int Run(string htmlPath, string pdfPath)
    {
        AppBuilder.Configure<WorkerApp>().UsePlatformDetect().SetupWithoutStarting();
        typeof(MadeWithLineRelease).GetProperty(nameof(MadeWithLineRelease.Ready))!.SetValue(null, true);

        var exitCode = 1;
        using var done = new CancellationTokenSource();
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                var pdf = await PrintPageAsync(await File.ReadAllTextAsync(htmlPath));
                await File.WriteAllBytesAsync(pdfPath, pdf);
                exitCode = 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
            }
            finally
            {
                done.Cancel();
            }
        });
        Dispatcher.UIThread.MainLoop(done.Token);
        return exitCode;
    }

    // The steps of InvoicePdfService.PrintAsync, except that the web view keeps its profile beside this tool and never in the app's own data folder.
    private static async Task<byte[]> PrintPageAsync(string html)
    {
        var offscreen = new PixelPoint(-30000, -30000);
        var window = new Window
        {
            Width = 900,
            Height = 1200,
            ShowInTaskbar = false,
            WindowDecorations = WindowDecorations.None,
            ShowActivated = false,
            CanResize = false,
            Position = offscreen
        };
        var webView = new NativeWebView();
        webView.EnvironmentRequested += (_, e) =>
        {
            if (e is WindowsWebView2EnvironmentRequestedEventArgs windows)
                windows.UserDataFolder = Path.Combine(AppContext.BaseDirectory, "sandbox-webview");
        };
        window.Content = webView;
        window.Opened += (_, _) => window.Position = offscreen;

        var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        webView.NavigationCompleted += (_, e) => loaded.TrySetResult(e.IsSuccess);
        try
        {
            window.Show();
            webView.NavigateToString(html, new Uri("https://localhost/"));
            if (await Task.WhenAny(loaded.Task, Task.Delay(30000)) != loaded.Task || !loaded.Task.Result)
                throw new InvalidOperationException("The page did not load in the web view.");

            await webView.InvokeScript(PrintScripts.Wrap);
            await webView.InvokeScript(PrintScripts.PrintStyle);
            await webView.InvokeScript(PrintScripts.SheetPrintStyle);
            await using var pdf = html.Contains(MadeWithArgoBooks.ElementId, StringComparison.Ordinal)
                ? await (Task<Stream?>)PrintWithLine.Invoke(null, [webView])!
                : await webView.PrintToPdfStreamAsync();
            if (pdf == null)
                throw new InvalidOperationException("The web view printed nothing.");
            using var bytes = new MemoryStream();
            await pdf.CopyToAsync(bytes);
            return bytes.ToArray();
        }
        finally
        {
            window.Close();
        }
    }

    private sealed class WorkerApp : Application
    {
        public override void Initialize() => Styles.Add(new FluentTheme());
    }
}
