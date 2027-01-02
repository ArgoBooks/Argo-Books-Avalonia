using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Xunit;

namespace ArgoBooks.Tests.EndToEnd.Sync;

/// <summary>A test that runs against the website's sync server, skipped with the reason whenever that server can't run here.</summary>
public sealed class SyncE2EFactAttribute : FactAttribute
{
    public SyncE2EFactAttribute()
    {
        if (SyncServerProbe.SkipReason is { } reason)
            Skip = reason;
    }
}

/// <summary>Decides once per run whether the website's sync server can run here, by starting it and asking it one question.</summary>
internal static class SyncServerProbe
{
    public const string WebsiteVariable = "ARGO_E2E_WEBSITE";
    public const string RouterPath = "tests/Integration/Sync/sync-router.php";
    public const string RefusalMarker = "sync harness refused to start";

    private static readonly Lazy<string?> Reason = new(Probe);

    /// <summary>Why the end-to-end tests are skipped, or null when the server answers on the test database.</summary>
    public static string? SkipReason => Reason.Value;

    public static string? Website => Environment.GetEnvironmentVariable(WebsiteVariable) is { Length: > 0 } path ? path.Trim() : null;

    /// <summary>php.exe on PATH, else the newest one Laragon installed.</summary>
    public static string? FindPhp()
    {
        var name = OperatingSystem.IsWindows() ? "php.exe" : "php";
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            try
            {
                var candidate = Path.Combine(folder.Trim('"'), name);
                if (folder.Length > 0 && File.Exists(candidate))
                    return candidate;
            }
            catch (ArgumentException)
            {
            }
        }

        const string laragon = @"C:\laragon\bin\php";
        if (!Directory.Exists(laragon))
            return null;
        return Directory.GetDirectories(laragon)
            .Select(d => Path.Combine(d, "php.exe"))
            .Where(File.Exists)
            .OrderByDescending(p => p, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    /// <summary>The skip message for what the router answered a request with no credentials, or null when it is ready.</summary>
    public static string? ReasonFor(int status, string body)
    {
        if (status == 500 && body.Contains(RefusalMarker, StringComparison.Ordinal))
        {
            var detail = ErrorOf(body) ?? body.Trim();
            return $"The website's sync router refused to run ({detail}). The sync end-to-end tests only run on the argo_books_test database named in .env.testing.";
        }

        if (status == 503)
            return "The website's sync server can't reach its test database (503). Start MySQL and check .env.testing.";

        if (status == 401 && body.Contains("\"errorCode\":\"UNAUTHORIZED\"", StringComparison.Ordinal))
            return null;

        var start = body.Length > 200 ? body[..200] : body;
        return $"The website's sync server answered {status} where it should ask for credentials: {start}";
    }

    private static string? ErrorOf(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String ? error.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Probe()
    {
        var website = Website;
        if (website == null)
            return $"Set {WebsiteVariable} to the website checkout to run the sync end-to-end tests.";
        if (!File.Exists(Path.Combine(website, RouterPath)))
            return $"{WebsiteVariable} ({website}) has no {RouterPath}.";
        var php = FindPhp();
        if (php == null)
            return @"PHP isn't on PATH or under C:\laragon\bin\php, so the sync server can't start.";

        try
        {
            using var server = SyncServer.Start(website, php);
            var (status, body) = server.AskWithoutCredentialsAsync().GetAwaiter().GetResult();
            return ReasonFor(status, body);
        }
        catch (Exception ex)
        {
            return "The website's sync server didn't start: " + ex.Message;
        }
    }
}

/// <summary>The website's sync endpoints on a throwaway PHP server on 127.0.0.1, one per test class, on the test database only.</summary>
public sealed class SyncServer : IDisposable
{
    // The site's .htaccess gives PHP these, and the built-in server doesn't read .htaccess.
    private static readonly string[] SiteLimits = ["post_max_size=10M", "upload_max_filesize=10M"];

    private readonly object _sync = new();
    private readonly ConcurrentQueue<string> _log = new();
    private Process? _process;
    private string? _baseUrl;

    public SyncServer()
    {
    }

    private SyncServer(Process? process, string baseUrl)
    {
        _process = process;
        _baseUrl = baseUrl;
    }

    /// <summary>A router started by someone else, such as one an emulator reaches; disposing it leaves that server running.</summary>
    internal static SyncServer External(string baseUrl) => new(null, baseUrl.TrimEnd('/'));

    /// <summary>The server's address, started on first use so a class whose tests are all skipped starts nothing.</summary>
    public string BaseUrl
    {
        get
        {
            lock (_sync)
            {
                if (_baseUrl != null)
                    return _baseUrl;
                var website = SyncServerProbe.Website ?? throw new InvalidOperationException("The sync end-to-end tests are switched off.");
                var php = SyncServerProbe.FindPhp() ?? throw new InvalidOperationException("PHP was not found.");
                var started = Start(website, php, _log);
                _process = started._process;
                _baseUrl = started._baseUrl;
                return _baseUrl!;
            }
        }
    }

    /// <summary>The last lines the server logged, for a failure message.</summary>
    public string RecentLog => string.Join(Environment.NewLine, _log.TakeLast(40));

    internal static SyncServer Start(string website, string php, ConcurrentQueue<string>? log = null)
    {
        var port = FreePort();
        var info = new ProcessStartInfo(php)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = website
        };
        foreach (var limit in SiteLimits)
        {
            info.ArgumentList.Add("-d");
            info.ArgumentList.Add(limit);
        }

        info.ArgumentList.Add("-S");
        info.ArgumentList.Add($"127.0.0.1:{port}");
        info.ArgumentList.Add("-t");
        info.ArgumentList.Add(website);
        info.ArgumentList.Add(Path.Combine(website, SyncServerProbe.RouterPath));

        var process = Process.Start(info) ?? throw new InvalidOperationException("php didn't start.");
        // The built-in server logs every request, and an unread pipe would fill up and stop it.
        log ??= new ConcurrentQueue<string>();
        process.OutputDataReceived += (_, e) => Keep(log, e.Data);
        process.ErrorDataReceived += (_, e) => Keep(log, e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (true)
        {
            if (process.HasExited)
                throw new InvalidOperationException($"php -S exited with {process.ExitCode}: {string.Join(" | ", log)}");
            try
            {
                using var client = new TcpClient();
                client.Connect(IPAddress.Loopback, port);
                return new SyncServer(process, $"http://127.0.0.1:{port}");
            }
            catch (SocketException) when (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(50);
            }
        }
    }

    /// <summary>Asks for a phone's snapshot with no token, which the router either refuses or answers with 401 UNAUTHORIZED.</summary>
    internal async Task<(int Status, string Body)> AskWithoutCredentialsAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        using var content = new StringContent("{}", Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(BaseUrl + "/api/sync/snapshot/get.php", content);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    public void Dispose()
    {
        Process? process;
        lock (_sync)
        {
            process = _process;
            _process = null;
        }

        if (process == null)
            return;
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            process.WaitForExit(5000);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
        finally
        {
            process.Dispose();
        }
    }

    private static void Keep(ConcurrentQueue<string> log, string? line)
    {
        if (line == null)
            return;
        log.Enqueue(line);
        while (log.Count > 400)
            log.TryDequeue(out _);
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }
}
