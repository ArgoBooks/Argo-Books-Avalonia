using ArgoBooks.Core.Services;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Mobile;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.Capture.Reading;

public enum ReadResult { Read, Offline, LimitReached, NotAReceipt, TryAgain }

public sealed record ReadOutcome(ReadResult Result, ReceiptRead? Read = null)
{
    public static ReadOutcome Offline { get; } = new(ReadResult.Offline);
}

/// <summary>Reads a saved receipt with the AI; never throws, and never touches the files it is given.</summary>
public interface IReceiptReader
{
    Task<ReadOutcome> ReadAsync(IReadOnlyList<string> files, bool fromScanner, CancellationToken ct = default);
}

/// <summary>How many free reads are left this month, for the free plan only.</summary>
public interface IReadAllowance
{
    /// <summary>Reads left, or null when the plan has no monthly count to show.</summary>
    Task<int?> RemainingAsync(PhoneSnapshot? books);

    Task UsedOneAsync();
}

/// <summary>Reads through the AI service the computer uses, signed in as this phone.</summary>
public sealed class AiReceiptReader : IReceiptReader
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(180) };

    public async Task<ReadOutcome> ReadAsync(IReadOnlyList<string> files, bool fromScanner, CancellationToken ct = default)
    {
        if (!MobileApp.Connectivity.IsOnline)
            return ReadOutcome.Offline;
        var copy = await ReadingCopy.MakeAsync(files, ct).ConfigureAwait(false);
        if (copy is null)
            return new ReadOutcome(ReadResult.NotAReceipt);

        var auth = await DeviceApiAuth.CreateAsync(MobileApp.SecureStore).ConfigureAwait(false);
        using var service = new GeminiReceiptScannerService(ApiConfig.BaseUrl, auth, httpClient: Http, phoneReads: true);
        // The scanner has already flattened and cleaned its pages, so they go as they are; imported photos get the usual clean-up.
        var result = await service.ScanReceiptAsync(copy.Value.Bytes, copy.Value.FileName, skipPreprocessing: fromScanner || copy.Value.IsPdf, ct)
            .ConfigureAwait(false);
        return Outcome(result, MobileApp.Connectivity.IsOnline);
    }

    /// <summary>Turns the service's answer into one of the plain outcomes the screens show.</summary>
    public static ReadOutcome Outcome(ReceiptScanResult result, bool online)
    {
        if (result.IsSuccess)
            return new ReadOutcome(ReadResult.Read, ReceiptRead.From(result));
        if (result.IsScanLimitReached)
            return new ReadOutcome(ReadResult.LimitReached);
        if (!online || result.ErrorMessage?.StartsWith("Network", StringComparison.OrdinalIgnoreCase) == true)
            return ReadOutcome.Offline;
        if (result.ErrorCode is null && result.ErrorMessage?.Contains("valid receipt", StringComparison.OrdinalIgnoreCase) == true)
            return new ReadOutcome(ReadResult.NotAReceipt);
        return new ReadOutcome(ReadResult.TryAgain);
    }
}

/// <summary>The month's count kept on the phone, as the server's count shows only when a read is refused.</summary>
public sealed class PhoneReadAllowance : IReadAllowance
{
    public async Task<int?> RemainingAsync(PhoneSnapshot? books)
    {
        if (books is null || !string.Equals(books.Company.Plan, SnapPlans.Free, StringComparison.OrdinalIgnoreCase))
            return null;
        var used = await ScanUsageStore.GetCountAsync(MobileApp.SecureStore).ConfigureAwait(false);
        return ScanQuota.Remaining(used);
    }

    public Task UsedOneAsync() => ScanUsageStore.IncrementAsync(MobileApp.SecureStore);
}
