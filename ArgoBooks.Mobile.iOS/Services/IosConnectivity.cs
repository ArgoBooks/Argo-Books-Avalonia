using ArgoBooks.Mobile.UI.Platform;
using CoreFoundation;
using Network;

namespace ArgoBooks.Mobile.iOS.Services;

public sealed class IosConnectivity : IConnectivity
{
    private readonly NWPathMonitor _monitor = new();
    private NWPath? _path;

    public IosConnectivity()
    {
        var first = new ManualResetEventSlim();
        _monitor.SnapshotHandler = path =>
        {
            var changed = _path is not null;
            _path = path;
            first.Set();
            if (changed)
                Changed?.Invoke(this, EventArgs.Empty);
        };
        _monitor.SetQueue(DispatchQueue.GetGlobalQueue(DispatchQualityOfService.Utility));
        _monitor.Start();
        // The first reading arrives within moments, and waiting for it keeps the app from starting out thinking it is offline.
        first.Wait(TimeSpan.FromMilliseconds(500));
    }

    public bool IsOnline => _path?.Status == NWPathStatus.Satisfied;

    public ConnectionKind Kind
    {
        get
        {
            if (_path is not { Status: NWPathStatus.Satisfied } path)
                return ConnectionKind.None;
            if (path.UsesInterfaceType(NWInterfaceType.Wifi) || path.UsesInterfaceType(NWInterfaceType.Wired))
                return ConnectionKind.Wifi;
            return path.UsesInterfaceType(NWInterfaceType.Cellular) ? ConnectionKind.Cellular : ConnectionKind.Other;
        }
    }

    // A personal hotspot counts as expensive and Low Data Mode as constrained; both are treated like mobile data.
    public bool IsMetered => _path is { } path && (path.IsExpensive || path.IsConstrained);

    public event EventHandler? Changed;
}
