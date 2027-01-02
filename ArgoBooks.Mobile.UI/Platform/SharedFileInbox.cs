using System.Text.Json;
using Avalonia.Threading;

namespace ArgoBooks.Mobile.UI.Platform;

/// <summary>Files other apps shared to Argo Books, held until the capture screen takes them, and kept on disk so a restart loses none.</summary>
public sealed class SharedFileInbox : ISharedFileInbox
{
    private readonly object _gate = new();
    private readonly List<SharedFile> _pending = [];
    private readonly string _listFile;
    private readonly Func<bool> _screensRunning;
    private readonly Action<string>? _warn;

    /// <param name="dataPath">The app's private data folder; the list lives in its shared folder.</param>
    /// <param name="screensRunning">False before the first screen, when Avalonia isn't running and nothing can be listening.</param>
    /// <param name="warn">Where problems reading or saving the list are logged.</param>
    public SharedFileInbox(string dataPath, Func<bool> screensRunning, Action<string>? warn = null)
    {
        _listFile = Path.Combine(dataPath, "shared", "inbox.json");
        _screensRunning = screensRunning;
        _warn = warn;
        try
        {
            if (File.Exists(_listFile)
                && JsonSerializer.Deserialize<List<SharedFile>>(File.ReadAllText(_listFile)) is { } saved)
                _pending.AddRange(saved.Where(f => File.Exists(f.Path)));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _warn?.Invoke($"The list of shared files could not be read: {ex.Message}");
        }
    }

    public IReadOnlyList<SharedFile> Pending
    {
        get
        {
            lock (_gate)
                return _pending.ToList();
        }
    }

    public event EventHandler? Received;

    /// <summary>Adds files that are already copied into app storage.</summary>
    public void Add(IEnumerable<SharedFile> files)
    {
        lock (_gate)
        {
            _pending.AddRange(files);
            Save();
        }

        if (_screensRunning())
            Dispatcher.UIThread.Post(() => Received?.Invoke(this, EventArgs.Empty));
    }

    public IReadOnlyList<SharedFile> TakeAll()
    {
        lock (_gate)
        {
            var taken = _pending.ToList();
            _pending.Clear();
            Save();
            return taken;
        }
    }

    /// <summary>The files still waiting, so housekeeping leaves them alone.</summary>
    public IEnumerable<string> PendingPaths()
    {
        lock (_gate)
            return _pending.Select(f => f.Path).ToList();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_listFile)!);
            var temp = _listFile + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_pending));
            File.Move(temp, _listFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _warn?.Invoke($"The list of shared files could not be saved: {ex.Message}");
        }
    }
}
