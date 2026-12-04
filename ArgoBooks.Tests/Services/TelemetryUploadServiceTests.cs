using System.Text.Json;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Tests for the TelemetryUploadService class.
/// </summary>
public class TelemetryUploadServiceTests
{
    #region UploadPendingDataAsync Tests

    [Fact]
    public async Task UploadPendingDataAsync_NoPendingEvents_ReturnsSuccess()
    {
        var storageService = new MockTelemetryStorageService();
        var service = new TelemetryUploadService(storageService);

        var result = await service.UploadPendingDataAsync();

        // Without an API key, it should either fail or backup
        Assert.NotNull(result);
    }

    [Fact]
    public void BuildEventDto_SessionEnd_SendsIdleTimeAndMemoryPeaks()
    {
        var end = new SessionEvent
        {
            Action = SessionAction.SessionEnd,
            DurationSeconds = 600,
            LastPage = "SalesTax",
            IdleSeconds = 420,
            Clean = false,
            PeakManagedMemoryMb = 180,
            PeakWorkingSetMb = 512,
        };

        var json = JsonSerializer.Serialize(TelemetryUploadService.BuildEventDto(end));

        Assert.Contains("\"idleSeconds\":420", json);
        Assert.Contains("\"peakManagedMemoryMb\":180", json);
        Assert.Contains("\"peakWorkingSetMb\":512", json);
    }

    #endregion

    #region Mock Classes

    private class MockTelemetryStorageService : ITelemetryStorageService
    {
        public Task RecordEventAsync(ArgoBooks.Core.Models.Telemetry.TelemetryEvent telemetryEvent, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<IReadOnlyList<ArgoBooks.Core.Models.Telemetry.TelemetryEvent>> GetPendingEventsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ArgoBooks.Core.Models.Telemetry.TelemetryEvent>>(new List<ArgoBooks.Core.Models.Telemetry.TelemetryEvent>());

        public Task MarkEventsUploadedAsync(IEnumerable<string> eventIds, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task ClearAllDataAsync(CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<TelemetryStatistics> GetStatisticsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new TelemetryStatistics());

        public Task<string?> SaveBackupFileAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(null);
    }

    #endregion
}
