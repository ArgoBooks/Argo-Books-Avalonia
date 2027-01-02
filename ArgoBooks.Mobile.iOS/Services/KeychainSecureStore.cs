using ArgoBooks.Shared.Mobile;
using Foundation;
using Security;

namespace ArgoBooks.Mobile.iOS.Services;

/// <summary>The sync keys and pairing secrets in the iPhone's keychain, readable after the first unlock so background sending works, and never copied to another phone.</summary>
public sealed class KeychainSecureStore : ISecureStore
{
    private const string Service = "com.argorobots.argobooks.secure";

    public Task SetAsync(string key, string value)
    {
        Check(key);
        SecKeyChain.Remove(Query(key));
        var record = new SecRecord(SecKind.GenericPassword)
        {
            Service = Service,
            Account = key,
            ValueData = NSData.FromString(value ?? string.Empty, NSStringEncoding.UTF8),
            Accessible = SecAccessible.AfterFirstUnlockThisDeviceOnly,
        };
        var status = SecKeyChain.Add(record);
        if (status != SecStatusCode.Success)
            throw new InvalidOperationException($"The keychain refused to save an item ({status}).");
        return Task.CompletedTask;
    }

    public Task<string?> GetAsync(string key)
    {
        Check(key);
        var match = SecKeyChain.QueryAsRecord(Query(key), out var status);
        var value = status == SecStatusCode.Success && match?.ValueData is { } data
            ? NSString.FromData(data, NSStringEncoding.UTF8)?.ToString()
            : null;
        return Task.FromResult(value);
    }

    public Task RemoveAsync(string key)
    {
        Check(key);
        SecKeyChain.Remove(Query(key));
        return Task.CompletedTask;
    }

    /// <summary>Deletes every item this app saved.</summary>
    public void RemoveAll() => SecKeyChain.Remove(new SecRecord(SecKind.GenericPassword) { Service = Service });

    private static SecRecord Query(string key) => new(SecKind.GenericPassword) { Service = Service, Account = key };

    private static void Check(string key)
    {
        if (string.IsNullOrEmpty(key))
            throw new ArgumentException("Key cannot be empty.", nameof(key));
    }
}
