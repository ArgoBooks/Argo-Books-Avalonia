using System.Security.Cryptography;
using System.Text.Json;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Localization;

namespace ArgoBooks.Shared.Mobile.V2.Engine;

// Pairs with a computer over the v2 client: from the QR code, or from the typed code with the sync key sent back encrypted.
internal sealed class PhonePairing(IMobileSyncTransport transport, TimeProvider time)
{
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(2);

    public TimeSpan PollTimeout { get; init; } = TimeSpan.FromMinutes(2);

    public async Task<(PairingOutcome Outcome, PairedCompanyRecord? Record)> FromQrAsync(string payload, string deviceLabel, CancellationToken ct)
    {
        if (!TryReadQr(payload, out var token, out var uid, out var label, out var key))
            return Fail(PairingText.NotAQrCode);

        var answer = await transport.RedeemAsync(token, LabelOf(deviceLabel), ct).ConfigureAwait(false);
        if (!answer.IsOk)
        {
            return Fail(answer.Kind switch
            {
                SyncAnswerKind.Unreachable => PairingText.CantReach,
                SyncAnswerKind.RateLimited => PairingText.TooManyTries,
                SyncAnswerKind.Refused or SyncAnswerKind.NotFound => PairingText.QrExpired,
                _ => PairingText.ServerProblem
            });
        }

        // The key in the QR code only fits the company it was made for, so a server bound to another one means a mixed-up code.
        if (!string.IsNullOrEmpty(answer.CompanyUid) && !string.Equals(answer.CompanyUid, uid, StringComparison.Ordinal))
            return Fail(PairingText.Mismatch);

        var record = new PairedCompanyRecord
        {
            CompanyUid = uid,
            CompanyLabel = string.IsNullOrWhiteSpace(label) ? answer.CompanyLabel : label,
            DeviceToken = answer.DeviceToken,
            SyncKeyBase64 = key,
            DeviceId = answer.DeviceId
        };
        return (PairingOutcome.Ok(record.CompanyLabel, record.CompanyUid), record);
    }

    public async Task<(PairingOutcome Outcome, PairedCompanyRecord? Record)> FromCodeAsync(string code, string deviceLabel, CancellationToken ct)
    {
        var normalized = PairingCode.Normalize(code ?? string.Empty);
        if (normalized.Length == 0)
            return Fail(PairingText.EnterCode);

        using var keys = PairingKeyExchange.GenerateKeyPair();
        var claim = await transport.ClaimAsync(normalized, keys.PublicKeyBase64, LabelOf(deviceLabel), ct).ConfigureAwait(false);
        if (!claim.IsOk || string.IsNullOrEmpty(claim.CompanyUid))
        {
            return Fail(claim.Kind switch
            {
                SyncAnswerKind.Unreachable => PairingText.CantReach,
                SyncAnswerKind.RateLimited => PairingText.TooManyTries,
                SyncAnswerKind.Refused or SyncAnswerKind.NotFound => PairingText.CodeNotMatched,
                _ => PairingText.ServerProblem
            });
        }

        var deadline = time.GetUtcNow() + PollTimeout;
        var dropped = false;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var answer = await transport.FetchPairingKeyAsync(claim.DeviceToken, ct).ConfigureAwait(false);
            if (answer.IsOk && !answer.Pending && !string.IsNullOrEmpty(answer.EncryptedSyncKey))
            {
                byte[] key;
                try
                {
                    key = keys.DecryptSyncKey(answer.EncryptedSyncKey);
                }
                catch (Exception ex) when (ex is FormatException or CryptographicException)
                {
                    return Fail(PairingText.NotFinished);
                }

                if (key.Length != 32)
                    return Fail(PairingText.NotFinished);

                var record = new PairedCompanyRecord
                {
                    CompanyUid = claim.CompanyUid,
                    CompanyLabel = claim.CompanyLabel,
                    DeviceToken = claim.DeviceToken,
                    SyncKeyBase64 = Convert.ToBase64String(key),
                    DeviceId = claim.DeviceId
                };
                return (PairingOutcome.Ok(record.CompanyLabel, record.CompanyUid), record);
            }

            // The server hands the key out once, so after a dropped reply it is gone and only a new pairing helps.
            if (answer.Kind == SyncAnswerKind.NotFound)
                return Fail(dropped ? PairingText.Dropped : PairingText.Ended);
            if (answer.Kind == SyncAnswerKind.Revoked)
                return Fail(PairingText.Cancelled);
            if (answer.Kind is SyncAnswerKind.Unreachable or SyncAnswerKind.BadAnswer)
                dropped = true;
            if (time.GetUtcNow() >= deadline)
                return Fail(dropped ? PairingText.Dropped : PairingText.TimedOut);

            var wait = answer.RetryAfter is { } asked && asked > PollInterval ? asked : PollInterval;
            await Task.Delay(wait, time, ct).ConfigureAwait(false);
        }
    }

    internal static bool TryReadQr(string payload, out string token, out string uid, out string label, out string key)
    {
        token = uid = label = key = string.Empty;
        if (string.IsNullOrWhiteSpace(payload))
            return false;
        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;
            token = StringOf(root, "t");
            uid = StringOf(root, "u");
            label = StringOf(root, "l");
            key = StringOf(root, "k");
        }
        catch (JsonException)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(uid) || string.IsNullOrWhiteSpace(key))
            return false;
        try
        {
            return Convert.FromBase64String(key).Length == 32;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string StringOf(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private static string LabelOf(string deviceLabel)
    {
        var label = string.IsNullOrWhiteSpace(deviceLabel) ? "Phone" : deviceLabel.Trim();
        return label.Length > 64 ? label[..64] : label;
    }

    private static (PairingOutcome, PairedCompanyRecord?) Fail(string message) => (PairingOutcome.Fail(message), null);

    internal static class PairingText
    {
        public static string NotAQrCode => SharedText.Translate("That isn't a pairing code from Argo Books. Scan the QR code in your computer's phone settings again.");
        public static string QrExpired => SharedText.Translate("This pairing code has expired. Show a new QR code on your computer and scan it again.");
        public static string Mismatch => SharedText.Translate("This code doesn't match its company. Show a new QR code on your computer and scan it again.");
        public static string EnterCode => SharedText.Translate("Enter the code shown on your computer.");
        public static string CodeNotMatched => SharedText.Translate("That code doesn't match one on your computer, or it has expired. Check it, or make a new one on your computer.");
        public static string CantReach => SharedText.Translate("Can't reach the server. Check your connection and try again.");
        public static string TooManyTries => SharedText.Translate("Too many tries for now. Wait a few minutes and try again.");
        public static string ServerProblem => SharedText.Translate("The server couldn't finish pairing right now. Try again in a few minutes.");
        public static string TimedOut => SharedText.Translate("Make sure Argo Books is open on your computer with the pairing screen showing, then try again.");
        public static string Dropped => SharedText.Translate("The connection dropped just as pairing finished. Start pairing again on your computer and enter the new code.");
        public static string Ended => SharedText.Translate("This pairing has ended. Start again on your computer to get a new code.");
        public static string Cancelled => SharedText.Translate("Pairing was cancelled on your computer. Start again to get a new code.");
        public static string NotFinished => SharedText.Translate("Pairing didn't finish. Start pairing again on your computer and enter the new code.");
    }
}
