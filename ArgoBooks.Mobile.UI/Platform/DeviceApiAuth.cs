using ArgoBooks.Core.Services;
using ArgoBooks.Shared.Mobile;
using ArgoBooks.Shared.Sync;

namespace ArgoBooks.Mobile.UI.Platform;

/// <summary>The phone's identity for the AI receipt reader: its pairing's device token, so reads count against the company's plan, and a stable id as X-Device-Id.</summary>
public sealed class DeviceApiAuth : IApiAuth
{
    private const string DeviceIdKey = "ai_proxy_device_id";

    private readonly string _deviceId;
    private readonly string? _syncToken;

    private DeviceApiAuth(string deviceId, string? syncToken = null)
    {
        _deviceId = deviceId;
        _syncToken = syncToken;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_deviceId);

    /// <summary>The same identity, signed in as the paired company with this device token; null leaves only the phone's id.</summary>
    public DeviceApiAuth ForCompany(string? deviceToken) => new(_deviceId, string.IsNullOrWhiteSpace(deviceToken) ? null : deviceToken);

    public void AddAuthHeaders(HttpRequestMessage request)
    {
        request.Headers.Remove("X-Device-Id");
        request.Headers.Add("X-Device-Id", _deviceId);
        request.Headers.Remove(MobileSyncClientV2.DeviceTokenHeader);
        if (_syncToken != null)
            request.Headers.Add(MobileSyncClientV2.DeviceTokenHeader, _syncToken);
    }

    /// <summary>Reads the id from the secure store, making and saving one the first time; create it once and reuse it.</summary>
    public static async Task<DeviceApiAuth> CreateAsync(ISecureStore secureStore)
    {
        ArgumentNullException.ThrowIfNull(secureStore);
        var existing = await secureStore.GetAsync(DeviceIdKey);
        if (!string.IsNullOrWhiteSpace(existing))
            return new DeviceApiAuth(existing);

        var generated = Guid.NewGuid().ToString("N");
        await secureStore.SetAsync(DeviceIdKey, generated);
        return new DeviceApiAuth(generated);
    }
}
