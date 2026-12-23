namespace ArgoBooks.Shared.Mobile.V2;

// Every company paired with this phone, which one is shown, and pairing; one per app process.
public interface IBooksHub
{
    // The paired companies in the order they were paired, including revoked ones until the user removes them.
    IReadOnlyList<IBooks> Companies { get; }

    // The company shown, or null when none is paired.
    IBooks? Current { get; }

    bool IsInitialized { get; }

    // Raised on any thread when the companies or the current one change.
    event EventHandler? Changed;

    // Reads the paired companies and the current one's cached books, then refreshes in the background; calling it again does nothing.
    Task InitializeAsync(CancellationToken ct = default);

    // Makes another paired company current, its cached books read before this returns.
    Task SwitchToAsync(string companyUid, CancellationToken ct = default);

    // Pairs from the QR code on the computer; the company becomes current and its books start to arrive.
    Task<PairingOutcome> PairFromQrAsync(string qrPayload, string deviceLabel, CancellationToken ct = default);

    // Pairs from the short code typed off the computer, waiting up to two minutes for the computer to approve.
    Task<PairingOutcome> PairFromCodeAsync(string code, string deviceLabel, CancellationToken ct = default);

    // Removes a company and everything kept for it, unsent items included; warn with the count first.
    Task UnpairAsync(string companyUid, CancellationToken ct = default);

    // The app came to the front: refresh now and every minute while it stays there.
    void OnForegrounded();

    // The app went to the back: stop the minute timer.
    void OnBackgrounded();

    // The phone gained or lost its connection; regaining it refreshes and sends at once.
    void OnConnectivityChanged(bool online);
}
