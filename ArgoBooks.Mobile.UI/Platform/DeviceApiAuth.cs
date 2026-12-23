using ArgoBooks.Core.Services;
using ArgoBooks.Shared.Mobile;

namespace ArgoBooks.Mobile.UI.Platform;

/// <summary>The phone's own identity for the AI receipt reader: a stable id sent as X-Device-Id, so scans count against this phone's free allowance.</summary>
public sealed class DeviceApiAuth : IApiAuth
{
    private const string DeviceIdKey = "ai_proxy_device_id";

    private readonly string _deviceId;

    private DeviceApiAuth(string deviceId)
    {
        _deviceId = deviceId;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_deviceId);

    public void AddAuthHeaders(HttpRequestMessage request)
    {
        request.Headers.Remove("X-Device-Id");
        request.Headers.Add("X-Device-Id", _deviceId);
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
