using ArgoBooks.Shared.Sync;

namespace ArgoBooks.Shared.Mobile.V2.Engine;

// What every company's books share: the clock, this install and this app version.
internal sealed record EngineContext(TimeProvider Time, string AppVersion, string InstallId, TimeSpan RefreshInterval)
{
    // Lets tests pin the jitter; production takes a fresh random number each time.
    public Func<double> Random { get; init; } = () => System.Random.Shared.NextDouble();

    public Func<bool> HoldPhotos { get; init; } = () => false;

    // How long a push may go unanswered before the phone gives up on it, a little past the client's own timeout in case that never fires.
    public TimeSpan PushWatchdog { get; init; } = MobileSyncClientV2.PushTimeout + TimeSpan.FromSeconds(30);
}

// One company's pairing as the engine uses it.
internal sealed record CompanyCredentials(string CompanyUid, string Label, string DeviceToken, string SyncKeyBase64, string? DeviceId)
{
    public bool IsComplete => !string.IsNullOrWhiteSpace(CompanyUid) && !string.IsNullOrWhiteSpace(DeviceToken)
        && !string.IsNullOrWhiteSpace(SyncKeyBase64);

    // The envelope key id of the sync key, or null when the stored key isn't a usable 32-byte key.
    public string? KeyId
    {
        get
        {
            try
            {
                return SyncEnvelope.KeyId(SyncKeyBase64);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }

    public static CompanyCredentials From(PairedCompanyRecord record) =>
        new(record.CompanyUid, record.CompanyLabel, record.DeviceToken, record.SyncKeyBase64, record.DeviceId);
}
