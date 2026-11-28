using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Models.Telemetry;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Centralized error logging service with telemetry integration.
/// </summary>
public partial class ErrorLogger : IErrorLogger
{
    private readonly ConcurrentQueue<ErrorLogEntry> _logEntries = new();
    private readonly int _maxEntries;
    private readonly Lock _trimLock = new();

    // Patterns for sanitizing PII from error messages and stack traces
    [GeneratedRegex(@"[A-Za-z]:\\Users\\[^\\]+", RegexOptions.IgnoreCase)]
    private static partial Regex WindowsUserPathRegex();

    [GeneratedRegex(@"/Users/[^/]+", RegexOptions.IgnoreCase)]
    private static partial Regex MacUserPathRegex();

    [GeneratedRegex(@"/home/[^/]+", RegexOptions.IgnoreCase)]
    private static partial Regex LinuxUserPathRegex();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Z|a-z]{2,}\b")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\b\d{3}[-.]?\d{3}[-.]?\d{4}\b")]
    private static partial Regex PhoneRegex();

    /// <summary>
    /// Gets or sets the telemetry manager for reporting errors to telemetry.
    /// This is set after construction to avoid circular dependencies.
    /// </summary>
    public ITelemetryManager? TelemetryManager { get; set; }

    /// <inheritdoc />
    public event EventHandler<ErrorLogEntry>? ErrorLogged;

    /// <summary>
    /// Initializes a new instance of the ErrorLogger.
    /// </summary>
    /// <param name="maxEntries">Maximum number of log entries to keep in memory.</param>
    public ErrorLogger(int maxEntries = 1000)
    {
        _maxEntries = maxEntries;
    }

    /// <inheritdoc />
    public void LogError(
        Exception exception,
        ErrorCategory category,
        string? context = null,
        [CallerFilePath] string callerFile = "",
        [CallerLineNumber] int callerLine = 0,
        [CallerMemberName] string callerMember = "")
    {
        // A cancellation isn't a failure: a request cancelled on app close / navigation, or one that timed out, is expected.
        if (exception is OperationCanceledException)
            return;

        // A failure rethrown up the stack passes through several catch blocks, and only the first one reports it.
        if (WasReported(exception))
            return;
        MarkReported(exception);

        if (EnvironmentFailure.Classify(exception) is { } cause)
        {
            LogWarning(cause.Description, context, cause.Category, cause.Code, callerFile, callerLine, callerMember);
            return;
        }

        var entry = CreateLogEntry(LogLevel.Error, category, WithDetail(context, exception), callerFile, callerLine, callerMember);
        entry.ErrorCode = exception.GetType().Name;
        entry.Message = SanitizeMessage(exception.Message);
        Locate(entry, new StackTrace(exception, true));

        // Sanitize and truncate stack trace
        entry.StackTrace = SanitizeStackTrace(exception.StackTrace, maxFrames: 5);

        // Append inner exception before enqueueing so subscribers see the full message
        if (exception.InnerException != null)
        {
            entry.Message += $" | Inner: {SanitizeMessage(exception.InnerException.Message)}";
        }

        AddEntry(entry);

        Debug.WriteLine($"[ERROR] [{category}] {entry.Message}");
    }

    /// <inheritdoc />
    public void LogError(
        string message,
        ErrorCategory category,
        string? context = null,
        string? code = null,
        [CallerFilePath] string callerFile = "",
        [CallerLineNumber] int callerLine = 0,
        [CallerMemberName] string callerMember = "")
    {
        var entry = CreateLogEntry(LogLevel.Error, category, context, callerFile, callerLine, callerMember);
        entry.Message = SanitizeMessage(message);
        entry.ErrorCode = code;

        AddEntry(entry);
        Debug.WriteLine($"[ERROR] [{category}] {message}");
    }

    /// <inheritdoc />
    public void LogWarning(
        string message,
        string? context = null,
        ErrorCategory category = ErrorCategory.Unknown,
        string? code = null,
        [CallerFilePath] string callerFile = "",
        [CallerLineNumber] int callerLine = 0,
        [CallerMemberName] string callerMember = "")
    {
        var entry = CreateLogEntry(LogLevel.Warning, category, context, callerFile, callerLine, callerMember);
        entry.Message = SanitizeMessage(message);
        entry.ErrorCode = code;

        AddEntry(entry);
        Debug.WriteLine($"[WARNING] [{category}] {message}");
    }

    /// <inheritdoc />
    public void LogInfo(string message)
    {
        var entry = CreateLogEntry(LogLevel.Info, ErrorCategory.Unknown, null);
        entry.Message = message;

        AddEntry(entry);
        Debug.WriteLine($"[INFO] {message}");
    }

    /// <inheritdoc />
    public void LogDebug(string message)
    {
#if DEBUG
        var entry = CreateLogEntry(LogLevel.Debug, ErrorCategory.Unknown, null);
        entry.Message = message;

        AddEntry(entry);
        Debug.WriteLine($"[DEBUG] {message}");
#endif
    }

    /// <inheritdoc />
    public IReadOnlyList<ErrorLogEntry> GetRecentErrors(int count = 50)
    {
        return _logEntries
            .Where(e => e.Level >= LogLevel.Warning)
            .OrderByDescending(e => e.Timestamp)
            .Take(count)
            .ToList();
    }

    private ErrorLogEntry CreateLogEntry(
        LogLevel level,
        ErrorCategory category,
        string? context,
        [CallerFilePath] string callerFile = "",
        [CallerLineNumber] int callerLine = 0,
        [CallerMemberName] string callerMember = "")
    {
        return new ErrorLogEntry
        {
            Level = level,
            Category = category,
            Context = context,
            SourceFile = Path.GetFileName(callerFile),
            LineNumber = callerLine,
            MethodName = callerMember
        };
    }

    private void AddEntry(ErrorLogEntry entry)
    {
        _logEntries.Enqueue(entry);

        // Trim if over capacity
        if (_logEntries.Count > _maxEntries)
        {
            lock (_trimLock)
            {
                while (_logEntries.Count > _maxEntries * 0.9) // Trim to 90%
                {
                    _logEntries.TryDequeue(out _);
                }
            }
        }

        // Raise event
        ErrorLogged?.Invoke(this, entry);

        // Report to telemetry. Errors always go up.
        var reportable = entry.Level == LogLevel.Error
            || (entry.Level == LogLevel.Warning && !string.IsNullOrEmpty(entry.ErrorCode));
        if (reportable && TelemetryManager != null)
        {
            _ = TelemetryManager.TrackErrorAsync(entry);
        }
    }

    private const string ReportedKey = "ArgoBooks.Reported";

    /// <summary>
    /// Marks <paramref name="exception"/> as reported, so a catch block further up the stack that
    /// logs it again, or logs an exception wrapping it, adds nothing.
    /// </summary>
    internal static void MarkReported(Exception exception)
    {
        try
        {
            exception.Data[ReportedKey] = true;
        }
        catch
        {
            // An exception type with read-only data is reported again rather than not at all.
        }
    }

    private static bool WasReported(Exception exception)
    {
        for (Exception? ex = exception; ex != null; ex = ex.InnerException)
        {
            if (ex.Data.Contains(ReportedKey))
            {
                return true;
            }
        }

        return false;
    }

    private const string DetailKey = "ArgoBooks.Detail";

    /// <summary>
    /// Attaches a note of our own wording to <paramref name="exception"/>, such as which file
    /// failed to parse, which its report then carries in its context. Never pass anything the
    /// user typed or a path, since the context is uploaded.
    /// </summary>
    public static void AddDetail(Exception exception, string detail)
    {
        try
        {
            exception.Data[DetailKey] = detail;
        }
        catch
        {
            // An exception type with read-only data is reported without the note.
        }
    }

    private static string? WithDetail(string? context, Exception exception)
    {
        for (Exception? ex = exception; ex != null; ex = ex.InnerException)
        {
            if (ex.Data[DetailKey] is string detail)
            {
                return string.IsNullOrEmpty(context) ? detail : $"{context} ({detail})";
            }
        }

        return context;
    }

    /// <summary>
    /// Points the entry at where the exception was thrown. A build with symbols gives the exact
    /// file and line. A released build has none, so the method is the first one of ours on the
    /// stack and the file and line stay those of the catch block that logged it.
    /// </summary>
    internal static void Locate(ErrorLogEntry entry, StackTrace stackTrace)
    {
        StackFrame? ours = null;
        for (int i = 0; i < stackTrace.FrameCount; i++)
        {
            StackFrame? candidate = stackTrace.GetFrame(i);
            if (candidate?.GetFileName() is { } fileName && candidate.GetFileLineNumber() > 0)
            {
                entry.SourceFile = Path.GetFileName(fileName);
                entry.LineNumber = candidate.GetFileLineNumber();
                entry.MethodName = DescribeMethod(candidate);
                return;
            }

            if (ours == null && IsOurs(candidate))
            {
                ours = candidate;
            }
        }

        // Frame 0 is usually inside .NET, such as ThrowHelper.ThrowJsonException, which says nothing about which of our features failed.
        var frame = ours ?? (stackTrace.FrameCount > 0 ? stackTrace.GetFrame(0) : null);
        if (frame != null)
        {
            entry.MethodName = DescribeMethod(frame);
        }
    }

    private static bool IsOurs(StackFrame? frame) =>
        frame?.GetMethod()?.DeclaringType?.Namespace?.StartsWith("ArgoBooks", StringComparison.Ordinal) == true;

    /// <summary>
    /// Names a frame's method, unwrapping the generated &lt;SendInvoiceAsync&gt;d__12 type
    /// an async method compiles to. Without this every async failure reports "MoveNext".
    /// </summary>
    private static string? DescribeMethod(StackFrame frame)
    {
        var method = frame.GetMethod();
        if (method == null)
        {
            return null;
        }

        var declaring = method.DeclaringType;
        if (declaring == null)
        {
            return method.Name;
        }

        if (declaring.Name.StartsWith('<'))
        {
            int close = declaring.Name.IndexOf('>');
            string inner = close > 1 ? declaring.Name[1..close] : declaring.Name;
            string? owner = declaring.DeclaringType?.Name;
            return owner != null ? $"{owner}.{inner}" : inner;
        }

        return $"{declaring.Name}.{method.Name}";
    }

    private static string SanitizeMessage(string? message)
    {
        if (string.IsNullOrEmpty(message))
            return string.Empty;

        var sanitized = message;

        // Remove user paths
        sanitized = WindowsUserPathRegex().Replace(sanitized, "[USER_PATH]");
        sanitized = MacUserPathRegex().Replace(sanitized, "[USER_PATH]");
        sanitized = LinuxUserPathRegex().Replace(sanitized, "[USER_PATH]");

        // Remove emails
        sanitized = EmailRegex().Replace(sanitized, "[EMAIL]");

        // Remove phone numbers
        sanitized = PhoneRegex().Replace(sanitized, "[PHONE]");

        // Truncate very long messages
        if (sanitized.Length > 500)
        {
            sanitized = sanitized[..497] + "...";
        }

        return sanitized;
    }

    private static string? SanitizeStackTrace(string? stackTrace, int maxFrames = 5)
    {
        if (string.IsNullOrEmpty(stackTrace))
            return null;

        var lines = stackTrace.Split('\n')
            .Take(maxFrames)
            .Select(line =>
            {
                var sanitized = WindowsUserPathRegex().Replace(line, "[USER_PATH]");
                sanitized = MacUserPathRegex().Replace(sanitized, "[USER_PATH]");
                sanitized = LinuxUserPathRegex().Replace(sanitized, "[USER_PATH]");
                return sanitized.Trim();
            })
            .Where(line => !string.IsNullOrWhiteSpace(line));

        return string.Join(" -> ", lines);
    }
}
