using System;
using System.Collections.Generic;
using System.Linq;
using ArgoBooks.Mobile.UI.Platform;
using Avalonia.Threading;

namespace ArgoBooks.Mobile.Services;

/// <summary>Files other apps shared to Argo Books, held until the capture screen takes them.</summary>
public sealed class SharedFileInbox : ISharedFileInbox
{
    private readonly object _gate = new();
    private readonly List<SharedFile> _pending = [];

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
            _pending.AddRange(files);
        Dispatcher.UIThread.Post(() => Received?.Invoke(this, EventArgs.Empty));
    }

    public IReadOnlyList<SharedFile> TakeAll()
    {
        lock (_gate)
        {
            var taken = _pending.ToList();
            _pending.Clear();
            return taken;
        }
    }
}
