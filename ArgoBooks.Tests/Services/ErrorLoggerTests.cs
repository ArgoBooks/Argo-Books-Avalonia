using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Shared.Telemetry;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Tests for the ErrorLogger class.
/// </summary>
public class ErrorLoggerTests
{
    private readonly ErrorLogger _errorLogger = new(maxEntries: 100);

    #region LogError Tests

    [Fact]
    public void LogError_WithException_CreatesLogEntry()
    {
        var exception = new InvalidOperationException("Test error message");

        _errorLogger.LogError(exception, ErrorCategory.Validation, "Test context");

        var errors = _errorLogger.GetRecentErrors(1);
        Assert.Single(errors);
        Assert.Equal("InvalidOperationException", errors[0].ErrorCode);
        Assert.Equal(ErrorCategory.Validation, errors[0].Category);
        Assert.Contains("Test error message", errors[0].Message);
        Assert.Equal("Test context", errors[0].Context);
        Assert.Equal(LogLevel.Error, errors[0].Level);
    }

    [Fact]
    public void LogError_WithCancellation_IsNotRecorded()
    {
        // Cancellations aren't failures and shouldn't clutter the error log.
        _errorLogger.LogError(new TaskCanceledException(), ErrorCategory.Network, "cancelled request");
        _errorLogger.LogError(new OperationCanceledException(), ErrorCategory.Network);

        Assert.Empty(_errorLogger.GetRecentErrors(int.MaxValue));
    }

    [Fact]
    public void LogError_WithMessage_CreatesLogEntry()
    {
        _errorLogger.LogError("Custom error message", ErrorCategory.Network, "Network context");

        var errors = _errorLogger.GetRecentErrors(1);
        Assert.Single(errors);
        Assert.Equal("Custom error message", errors[0].Message);
        Assert.Equal(ErrorCategory.Network, errors[0].Category);
        Assert.Equal("Network context", errors[0].Context);
    }

    [Fact]
    public void LogError_RaisesErrorLoggedEvent()
    {
        ErrorLogEntry? raisedEntry = null;
        _errorLogger.ErrorLogged += (_, entry) => raisedEntry = entry;

        _errorLogger.LogError(new Exception("Test"), ErrorCategory.Api);

        Assert.NotNull(raisedEntry);
        Assert.Equal(ErrorCategory.Api, raisedEntry.Category);
    }

    #endregion

    #region Message Sanitization Tests

    [Fact]
    public void LogError_SanitizesWindowsUserPaths()
    {
        var exception = new Exception(@"File not found at C:\Users\JohnDoe\Documents\secret.txt");

        _errorLogger.LogError(exception, ErrorCategory.FileSystem);

        var errors = _errorLogger.GetRecentErrors(1);
        Assert.DoesNotContain("JohnDoe", errors[0].Message);
        Assert.Contains("[USER_PATH]", errors[0].Message);
    }

    [Fact]
    public void LogError_SanitizesMacUserPaths()
    {
        var exception = new Exception("File not found at /Users/JohnDoe/Documents/secret.txt");

        _errorLogger.LogError(exception, ErrorCategory.FileSystem);

        var errors = _errorLogger.GetRecentErrors(1);
        Assert.DoesNotContain("JohnDoe", errors[0].Message);
        Assert.Contains("[USER_PATH]", errors[0].Message);
    }

    [Fact]
    public void LogError_SanitizesLinuxUserPaths()
    {
        var exception = new Exception("File not found at /home/johndoe/documents/secret.txt");

        _errorLogger.LogError(exception, ErrorCategory.FileSystem);

        var errors = _errorLogger.GetRecentErrors(1);
        Assert.DoesNotContain("johndoe", errors[0].Message);
        Assert.Contains("[USER_PATH]", errors[0].Message);
    }

    [Fact]
    public void LogError_SanitizesEmailAddresses()
    {
        var exception = new Exception("Invalid email: test@example.com");

        _errorLogger.LogError(exception, ErrorCategory.Validation);

        var errors = _errorLogger.GetRecentErrors(1);
        Assert.DoesNotContain("test@example.com", errors[0].Message);
        Assert.Contains("[EMAIL]", errors[0].Message);
    }

    [Fact]
    public void LogError_SanitizesPhoneNumbers()
    {
        var exception = new Exception("Call failed for number 555-123-4567");

        _errorLogger.LogError(exception, ErrorCategory.Network);

        var errors = _errorLogger.GetRecentErrors(1);
        Assert.DoesNotContain("555-123-4567", errors[0].Message);
        Assert.Contains("[PHONE]", errors[0].Message);
    }

    [Fact]
    public void LogError_TruncatesLongMessages()
    {
        var longMessage = new string('A', 1000);
        var exception = new Exception(longMessage);

        _errorLogger.LogError(exception, ErrorCategory.Unknown);

        var errors = _errorLogger.GetRecentErrors(1);
        Assert.True(errors[0].Message.Length <= 500);
        Assert.EndsWith("...", errors[0].Message);
    }

    #endregion

    #region Log Level Tests

    [Fact]
    public void LogWarning_CreatesWarningEntry()
    {
        _errorLogger.LogWarning("Test warning", "Warning context");

        var errors = _errorLogger.GetRecentErrors(int.MaxValue);
        var warning = errors.FirstOrDefault(e => e.Level == LogLevel.Warning);
        Assert.NotNull(warning);
        Assert.Equal("Test warning", warning.Message);
    }

    [Fact]
    public void LogInfo_CreatesInfoEntry()
    {
        _errorLogger.LogInfo("Test info message");

        // Info messages are stored but not returned by GetRecentErrors (which filters to Warning+)
        var allErrors = _errorLogger.GetRecentErrors(int.MaxValue);
        Assert.Empty(allErrors);
    }

    [Fact]
    public void GetRecentErrors_OnlyReturnsWarningsAndErrors()
    {
        _errorLogger.LogInfo("Info message");
        _errorLogger.LogWarning("Warning message");
        _errorLogger.LogError("Error message", ErrorCategory.Unknown);

        var errors = _errorLogger.GetRecentErrors(10);
        Assert.Equal(2, errors.Count);
        Assert.All(errors, e => Assert.True(e.Level >= LogLevel.Warning));
    }

    #endregion

    #region Capacity Tests

    [Fact]
    public void LogError_TrimsOldEntriesWhenOverCapacity()
    {
        var smallLogger = new ErrorLogger(maxEntries: 10);

        for (int i = 0; i < 20; i++)
        {
            smallLogger.LogError($"Error {i}", ErrorCategory.Unknown);
        }

        var errors = smallLogger.GetRecentErrors(int.MaxValue);
        Assert.True(errors.Count <= 10, "Logger should trim to capacity");
    }

    #endregion

    #region Unique ID Tests

    [Fact]
    public void LogError_GeneratesUniqueIds()
    {
        _errorLogger.LogError("Error 1", ErrorCategory.Unknown);
        _errorLogger.LogError("Error 2", ErrorCategory.Unknown);

        var errors = _errorLogger.GetRecentErrors(2);
        Assert.Equal(2, errors.Count);
        Assert.NotEqual(errors[0].Id, errors[1].Id);
    }

    #endregion

    #region Telemetry Forwarding Tests

    // A warning reaches telemetry only when the caller gives it a code, which is what makes it groupable on the dashboard.

    [Fact]
    public void LogWarning_WithCode_IsReportedToTelemetry()
    {
        var telemetry = new RecordingTelemetryManager();
        var logger = new ErrorLogger(maxEntries: 100) { TelemetryManager = telemetry };

        logger.LogWarning("Scan timed out", "ctx", ErrorCategory.Api, "ReceiptScanTimeout");

        var reported = Assert.Single(telemetry.Reported);
        Assert.Equal(LogLevel.Warning, reported.Level);
        Assert.Equal("ReceiptScanTimeout", reported.ErrorCode);
        Assert.Equal(ErrorCategory.Api, reported.Category);
    }

    [Fact]
    public void LogWarning_WithoutCode_StaysLocal()
    {
        var telemetry = new RecordingTelemetryManager();
        var logger = new ErrorLogger(maxEntries: 100) { TelemetryManager = telemetry };

        logger.LogWarning("Just a local diagnostic");

        Assert.Empty(telemetry.Reported);
        // Still recorded in the in-app log, which is where support reads it from.
        Assert.Single(logger.GetRecentErrors(int.MaxValue));
    }

    private static System.Text.Json.JsonException ParseFailure()
    {
        try
        {
            System.Text.Json.JsonSerializer.Deserialize<int>("not json");
        }
        catch (System.Text.Json.JsonException ex)
        {
            return ex;
        }

        throw new InvalidOperationException("The parse was expected to fail.");
    }

    /// <summary>
    /// A released build has no line numbers, and the first frame of a failure inside .NET is
    /// something like ThrowHelper.ThrowJsonException, which says nothing about what we were doing.
    /// </summary>
    [Fact]
    public void Locate_WithoutSymbols_NamesOurMethodAndKeepsTheCatchSite()
    {
        var entry = new ErrorLogEntry { SourceFile = "Caller.cs", LineNumber = 12, MethodName = "Caller" };

        ErrorLogger.Locate(entry, new System.Diagnostics.StackTrace(ParseFailure(), fNeedFileInfo: false));

        Assert.Equal("ErrorLoggerTests.ParseFailure", entry.MethodName);
        Assert.Equal("Caller.cs", entry.SourceFile);
        Assert.Equal(12, entry.LineNumber);
    }

    [Fact]
    public void LogError_CarriesTheDetailAttachedWhereItFailed()
    {
        var failure = ParseFailure();
        ErrorLogger.AddDetail(failure, "customers.json line 1, byte 0");

        _errorLogger.LogError(failure, ErrorCategory.FileSystem, "Failed to open company");

        Assert.Equal("Failed to open company (customers.json line 1, byte 0)", Assert.Single(_errorLogger.GetRecentErrors()).Context);
    }

    [Fact]
    public void LogError_IsAlwaysReportedToTelemetry()
    {
        var telemetry = new RecordingTelemetryManager();
        var logger = new ErrorLogger(maxEntries: 100) { TelemetryManager = telemetry };

        logger.LogError("Something broke", ErrorCategory.FileSystem);

        var reported = Assert.Single(telemetry.Reported);
        Assert.Equal(LogLevel.Error, reported.Level);
    }

    #endregion

    #region What Counts as Our Defect

    // An Error on the dashboard means something in Argo Books to fix, so the user's own machine or connection must not produce one.

    [Fact]
    public void LogError_SameFailureCaughtTwice_IsReportedOnce()
    {
        var telemetry = new RecordingTelemetryManager();
        var logger = new ErrorLogger(maxEntries: 100) { TelemetryManager = telemetry };
        var failure = new InvalidOperationException("broken");

        logger.LogError(failure, ErrorCategory.FileSystem, "Failed to open company");
        logger.LogError(failure, ErrorCategory.FileSystem, "Failed to open company file");

        Assert.Single(telemetry.Reported);
    }

    [Fact]
    public void LogError_AWrapperOfAReportedFailure_IsNotReportedAgain()
    {
        var telemetry = new RecordingTelemetryManager();
        var logger = new ErrorLogger(maxEntries: 100) { TelemetryManager = telemetry };
        var failure = new InvalidOperationException("broken");

        logger.LogError(failure, ErrorCategory.Import);
        logger.LogError(new Exception("Import failed", failure), ErrorCategory.Import);

        Assert.Single(telemetry.Reported);
    }

    [Theory]
    [InlineData(unchecked((int)0x80070020), "FileLocked")]
    [InlineData(unchecked((int)0x80070070), "DiskFull")]
    [InlineData(unchecked((int)0x80070015), "DriveUnavailable")]
    public void LogError_TheUsersOwnFileProblem_IsACodedWarning(int hResult, string code)
    {
        var telemetry = new RecordingTelemetryManager();
        var logger = new ErrorLogger(maxEntries: 100) { TelemetryManager = telemetry };

        logger.LogError(new IOException(@"The process cannot access the file 'D:\Books\Acme Ltd.argo'", hResult), ErrorCategory.Export);

        var reported = Assert.Single(telemetry.Reported);
        Assert.Equal(LogLevel.Warning, reported.Level);
        Assert.Equal(code, reported.ErrorCode);
        Assert.DoesNotContain("Acme", reported.Message);
    }

    [Fact]
    public void LogError_AccessDenied_IsACodedWarning()
    {
        var telemetry = new RecordingTelemetryManager();
        var logger = new ErrorLogger(maxEntries: 100) { TelemetryManager = telemetry };

        logger.LogError(new UnauthorizedAccessException(), ErrorCategory.FileSystem);

        var reported = Assert.Single(telemetry.Reported);
        Assert.Equal(LogLevel.Warning, reported.Level);
        Assert.Equal("AccessDenied", reported.ErrorCode);
    }

    [Fact]
    public void LogError_ARequestThatNeverReachedAServer_IsACodedWarning()
    {
        var telemetry = new RecordingTelemetryManager();
        var logger = new ErrorLogger(maxEntries: 100) { TelemetryManager = telemetry };

        logger.LogError(new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known."), ErrorCategory.Api);

        var reported = Assert.Single(telemetry.Reported);
        Assert.Equal(LogLevel.Warning, reported.Level);
        Assert.Equal("DnsFailure", reported.ErrorCode);
        Assert.Equal(ErrorCategory.Network, reported.Category);
    }

    [Fact]
    public void LogError_AServerThatAnsweredWithAFailure_IsAnError()
    {
        var telemetry = new RecordingTelemetryManager();
        var logger = new ErrorLogger(maxEntries: 100) { TelemetryManager = telemetry };

        logger.LogError(new HttpRequestException("Internal Server Error", null, System.Net.HttpStatusCode.InternalServerError), ErrorCategory.Api);

        Assert.Equal(LogLevel.Error, Assert.Single(telemetry.Reported).Level);
    }

    [Fact]
    public void LogError_AMissingFile_StaysAnError()
    {
        var telemetry = new RecordingTelemetryManager();
        var logger = new ErrorLogger(maxEntries: 100) { TelemetryManager = telemetry };

        logger.LogError(new FileNotFoundException(), ErrorCategory.FileSystem);

        Assert.Equal(LogLevel.Error, Assert.Single(telemetry.Reported).Level);
    }

    #endregion

    /// <summary>Captures what ErrorLogger hands to telemetry. Every other member is unused.</summary>
    private sealed class RecordingTelemetryManager : ITelemetryManager
    {
        public List<ErrorLogEntry> Reported { get; } = [];

        public Task TrackErrorAsync(ErrorLogEntry errorEntry, CancellationToken cancellationToken = default)
        {
            Reported.Add(errorEntry);
            return Task.CompletedTask;
        }

        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task EndSessionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void MarkActivity() { }
        public void NoteCurrentPage(string? pageName) { }
        public Task TrackFeatureAsync(FeatureName featureName, string? context = null, long? durationMs = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task TrackPageViewAsync(string pageName, long activeSeconds, long durationSeconds, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task TrackExportAsync(ExportType exportType, long durationMs, long fileSize, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task TrackApiCallAsync(ApiName apiName, long durationMs, bool success, string? model = null, int? tokensUsed = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task TrackCompanyProfileAsync(string? companyName, string? businessType, string? industry, string? country, string? currency, string? language, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task TrackCompanyScaleAsync(CompanyScaleCounts counts, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task TrackStartupAsync(long? toMainMs, long? toFirstPaintMs, long? toServicesReadyMs, long? toShellViewModelMs, long? toViewModelsReadyMs, long? toWindowBuiltMs, long? toReadyMs, bool coldStart, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<TelemetryUploadResult> UploadPendingDataAsync(CancellationToken cancellationToken = default) => Task.FromResult(new TelemetryUploadResult());
        public Task ClearAllDataAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<TelemetryStatistics> GetStatisticsAsync(CancellationToken cancellationToken = default) => Task.FromResult(new TelemetryStatistics());
    }
}
