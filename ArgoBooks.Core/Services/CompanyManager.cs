using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Utilities;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Central manager for company file operations and state.
/// Coordinates FileService (read/write), GlobalSettingsService (device-wide settings),
/// FooterService (recent-companies list) and CompanyInstanceLock (stops two instances
/// holding the same .argo file). Encryption is applied inside FileService, not here.
/// </summary>
public class CompanyManager : IDisposable
{
    private readonly FileService _fileService;
    private readonly GlobalSettingsService _settingsService;
    private readonly FooterService _footerService;
    private readonly IErrorLogger? _errorLogger;

    // Held for the whole of every save, because a save packs the temp directory on the thread pool while the UI runs on.
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private string? _currentTempDirectory;
    private string? _currentPassword;
    private FileStream? _fileLock;
    // Keeps the open company's working directory from being deleted underneath it; see
    // SecureTempDirectory.Hold.
    private FileStream? _workingDirectoryLock;
    // Cross-instance guard: prevents the same company being opened in a second running instance,
    // which would race auto-saves and corrupt the .argo file.
    private readonly CompanyInstanceLock _instanceLock = new();
    private bool _isDisposed;

    // Receipts are loaded off the critical open path (they carry base64 image data).
    private readonly object _receiptsLock = new();
    private Task<List<Models.Tracking.Receipt>>? _receiptsLoadTask;
    // The CompanyData the in-flight load belongs to. The merge only proceeds if this is still the
    // current company, so a company switch during the load can't merge old receipts into the new one.
    private CompanyData? _receiptsLoadTarget;
    private string? _receiptsLoadDirectory;
    private bool _receiptsMerged;

    // True while the working folder holds records or images the company's file does not, after a save that failed part way, a backup of unsaved edits, or a new logo or photo.
    private bool _workingFolderAheadOfFile;

    // The company that holds an unsaved change with no undo entry, and the change count it was made at.
    private CompanyData? _changedWithoutUndoIn;
    private long _changedWithoutUndoAt;

    /// <summary>Reads receipts.json from a working directory. Tests replace it to make a read fail.</summary>
    internal Func<string, Task<List<Models.Tracking.Receipt>>>? ReceiptsReaderOverride { get; set; }

    /// <summary>
    /// Gets whether a company is currently open.
    /// </summary>
    public bool IsCompanyOpen => CompanyData != null && _currentTempDirectory != null;

    private int _isOpening;

    /// <summary>
    /// Gets whether <see cref="OpenCompanyAsync"/> is still running. Only one open runs at a time.
    /// </summary>
    public bool IsOpening => Volatile.Read(ref _isOpening) == 1;

    /// <summary>
    /// Gets the current company data.
    /// </summary>
    public CompanyData? CompanyData { get; private set; }

    /// <summary>
    /// Gets the current company file path.
    /// </summary>
    public string? CurrentFilePath { get; private set; }

    public string? CurrentCompanyName => CompanyData?.Settings.Company.Name;

    /// <summary>
    /// Gets whether the current company has unsaved changes.
    /// </summary>
    public bool HasUnsavedChanges => CompanyData?.ChangesMade ?? false;

    /// <summary>
    /// Gets whether the open company holds an unsaved change that has no undo entry, which undoing
    /// back to the last save does not take away.
    /// </summary>
    public bool HasChangesWithoutUndo => CompanyData != null && ReferenceEquals(_changedWithoutUndoIn, CompanyData);

    /// <summary>
    /// Gets whether the current company file is encrypted.
    /// </summary>
    public bool IsEncrypted => !string.IsNullOrEmpty(_currentPassword);

    /// <summary>
    /// Gets whether the currently open company is the sample company.
    /// The sample company should not be modified directly; use Save As instead.
    /// </summary>
    public bool IsSampleCompany => CurrentFilePath != null &&
        string.Equals(CurrentFilePath, SampleCompanyService.GetSampleCompanyPath(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Verifies if the provided password matches the current company's password.
    /// </summary>
    /// <param name="password">The password to verify.</param>
    /// <returns>True if the password matches, false otherwise.</returns>
    public bool VerifyCurrentPassword(string? password)
    {
        if (!IsCompanyOpen) return false;
        if (!IsEncrypted) return string.IsNullOrEmpty(password);

        // Use constant-time comparison to prevent timing attacks
        if (_currentPassword == null || password == null)
            return _currentPassword == null && password == null;

        var storedBytes = Encoding.UTF8.GetBytes(_currentPassword);
        var inputBytes = Encoding.UTF8.GetBytes(password);
        return CryptographicOperations.FixedTimeEquals(storedBytes, inputBytes);
    }

    /// <summary>
    /// Gets the current password for the open company file.
    /// Used for storing password securely for biometric unlock.
    /// </summary>
    /// <returns>The current password, or null if no company is open or it's not encrypted.</returns>
    public string? GetCurrentPassword()
    {
        return _currentPassword;
    }

    public CompanySettings? CurrentCompanySettings => CompanyData?.Settings;

    /// <summary>
    /// Gets the current company logo file path, if one exists.
    /// </summary>
    public string? CurrentCompanyLogoPath
    {
        get
        {
            if (CompanyData?.Settings.Company.LogoFileName == null || _currentTempDirectory == null)
                return null;

            var logoPath = Path.Combine(_currentTempDirectory, CompanyData.Settings.Company.LogoFileName);
            return File.Exists(logoPath) ? logoPath : null;
        }
    }

    /// <summary>The path of a file kept with the company, such as a nonprofit's receipt signature, or null when it is not there.</summary>
    public string? CompanyFilePath(string fileName, string? folder = null)
    {
        if (KeptFilePath(fileName, folder) is not { } path)
            return null;
        return File.Exists(path) ? path : null;
    }

    // Both parts are cut to a bare name, so a crafted name in a company file can't reach outside its working folder.
    private string? KeptFilePath(string fileName, string? folder)
    {
        if (_currentTempDirectory == null || string.IsNullOrWhiteSpace(Path.GetFileName(fileName)))
            return null;
        var directory = string.IsNullOrWhiteSpace(folder) ? _currentTempDirectory : Path.Combine(_currentTempDirectory, Path.GetFileName(folder));
        return Path.Combine(directory, Path.GetFileName(fileName));
    }

    /// <summary>Writes files kept with the company, such as issued donation receipts, so the next save packs them into the company file.</summary>
    public Task WriteCompanyFilesAsync(IReadOnlyList<(string Name, byte[] Bytes)> files, string? folder = null)
    {
        if (CompanyData == null || _currentTempDirectory == null)
            throw new InvalidOperationException("No company is currently open.");

        return WriteTempFilesAsync(() => Task.Run(() =>
        {
            foreach (var (name, bytes) in files)
            {
                if (KeptFilePath(name, folder) is not { } path)
                    continue;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, bytes);
            }
        }));
    }

    /// <summary>Puts a kept file back as it was, for undo and redo: writes the bytes, or deletes the file when there are none.</summary>
    public void RestoreCompanyFile(string fileName, byte[]? bytes, Action? whenWritten = null, string? folder = null)
    {
        if (CompanyData == null || _currentTempDirectory == null) return;

        WriteTempFilesWhenFree(() =>
        {
            if (KeptFilePath(fileName, folder) is { } path)
            {
                if (bytes != null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllBytes(path, bytes);
                }
                else if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            whenWritten?.Invoke();
        });
    }

    private const string CustomerAvatarSubdirectory = "customer_avatars";
    private const string SupplierAvatarSubdirectory = "supplier_avatars";
    private const int AvatarMaxDimension = 256;

    /// <summary>
    /// Resolves an avatar's relative path to an absolute path within the company temp
    /// directory, or null if the relative path escapes that directory. Defends against
    /// crafted .argo files that set <c>avatarFileName</c> to a traversal path
    /// (e.g. <c>../../etc/passwd</c>) which would otherwise let a load read, or a
    /// remove/rename operation delete or move, files outside the temp directory.
    /// </summary>
    private string? ResolveAvatarPathSafely(string? relativeAvatarPath)
    {
        if (string.IsNullOrEmpty(relativeAvatarPath) || _currentTempDirectory == null)
            return null;

        if (Path.IsPathRooted(relativeAvatarPath))
            return null;

        var candidate = Path.GetFullPath(Path.Combine(_currentTempDirectory, relativeAvatarPath));
        var tempRoot = Path.GetFullPath(_currentTempDirectory);

        // Path.GetRelativePath rather than a string prefix, because the right comparison differs by filesystem and a mismatch rejects or accepts wrongly.
        var relativeFromRoot = Path.GetRelativePath(tempRoot, candidate);
        if (Path.IsPathRooted(relativeFromRoot)
            || relativeFromRoot == ".."
            || relativeFromRoot.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || relativeFromRoot.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
        {
            return null;
        }

        return candidate;
    }

    private string? GetEntityAvatarPath(IAvatarOwner? entity)
    {
        if (entity == null) return null;
        var path = ResolveAvatarPathSafely(entity.AvatarFileName);
        return path != null && File.Exists(path) ? path : null;
    }

    /// <summary>
    /// Runs <paramref name="write"/> against the open company's temp directory once no save holds
    /// it. A file written or deleted while a save is packing the directory could reach the .argo
    /// file half-written, or make the save fail.
    /// </summary>
    /// <exception cref="InvalidOperationException">The company closed while this waited.</exception>
    private async Task WriteTempFilesAsync(Func<Task> write)
    {
        var data = CompanyData;
        await _saveLock.WaitAsync();
        try
        {
            if (data == null || !ReferenceEquals(CompanyData, data) || _currentTempDirectory == null)
                throw new InvalidOperationException("No company is currently open.");

            try
            {
                await write();
            }
            catch (Exception ex) when (MayHaveChangedFiles(ex))
            {
                _workingFolderAheadOfFile = true;
                throw;
            }
            _workingFolderAheadOfFile = true;
        }
        finally
        {
            _saveLock.Release();
        }
    }

    /// <summary>A write that stops on a file system failure, a full disk say, can leave a file part written; any other failure comes before a file is touched.</summary>
    private static bool MayHaveChangedFiles(Exception ex) => ex is IOException or UnauthorizedAccessException;

    private void RunTempWrite(Action write)
    {
        try
        {
            write();
        }
        catch (Exception ex) when (MayHaveChangedFiles(ex))
        {
            _workingFolderAheadOfFile = true;
            throw;
        }
        _workingFolderAheadOfFile = true;
    }

    /// <summary>
    /// The same guarantee as <see cref="WriteTempFilesAsync"/> for callers that cannot wait, such
    /// as undo and redo: runs <paramref name="write"/> now when no save is running, and otherwise
    /// queues it to run as soon as that save finishes, in the order it was asked for.
    /// </summary>
    private void WriteTempFilesWhenFree(Action write)
    {
        if (_saveLock.Wait(0))
        {
            try
            {
                RunTempWrite(write);
            }
            finally
            {
                _saveLock.Release();
            }
            return;
        }

        _ = WriteTempFilesLaterAsync(write);
    }

    private async Task WriteTempFilesLaterAsync(Action write)
    {
        var data = CompanyData;
        await _saveLock.WaitAsync();
        try
        {
            if (data == null || !ReferenceEquals(CompanyData, data) || _currentTempDirectory == null)
                return;

            RunTempWrite(write);

            // The save this waited for may have written the company before the change reached it.
            data.ChangesMade = true;
            CompanyDataChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _errorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to update company files after a save");
        }
        finally
        {
            _saveLock.Release();
        }
    }

    private async Task SetEntityAvatarFromPathAsync(IAvatarOwner entity, string sourceImagePath, string subdirectory)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentException.ThrowIfNullOrEmpty(sourceImagePath);
        if (CompanyData == null || _currentTempDirectory == null)
            throw new InvalidOperationException("No company is currently open.");
        if (!File.Exists(sourceImagePath))
            throw new FileNotFoundException("Avatar source file not found.", sourceImagePath);

        await WriteTempFilesAsync(async () =>
        {
            var (destPath, relativePath) = PrepareAvatarDestination(entity, entity.Id, subdirectory);
            var ok = await Task.Run(() => ReceiptImageHelper.ResizeAndSaveAsPng(sourceImagePath, destPath, AvatarMaxDimension));
            if (!ok)
                throw new InvalidOperationException("Selected file could not be loaded as an image.");

            FinalizeAvatarUpdate(entity, relativePath);
        });
    }

    private async Task SetEntityAvatarFromBytesAsync(IAvatarOwner entity, byte[] sourceBytes, string subdirectory)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(sourceBytes);
        if (CompanyData == null || _currentTempDirectory == null)
            throw new InvalidOperationException("No company is currently open.");

        await WriteTempFilesAsync(async () =>
        {
            var (destPath, relativePath) = PrepareAvatarDestination(entity, entity.Id, subdirectory);
            var ok = await Task.Run(() => ReceiptImageHelper.ResizeBytesAndSaveAsPng(sourceBytes, destPath, AvatarMaxDimension));
            if (!ok)
                throw new InvalidOperationException("Provided bytes could not be decoded as an image.");

            FinalizeAvatarUpdate(entity, relativePath);
        });
    }

    /// <summary>
    /// Where to write <paramref name="entity"/>'s avatar. Its current file is reused when no
    /// other entity points at it; otherwise the name comes from the Id. Ids are free text and
    /// sanitising can map two of them to one name ("CUS/002" and "CUS-002"), so a name another
    /// entity references, or a file already on disk, is skipped by adding "-2", "-3", ...
    /// </summary>
    private (string DestPath, string RelativePath) PrepareAvatarDestination(IAvatarOwner entity, string entityId, string subdirectory)
    {
        var inUse = AvatarPathsReferencedByOthers(entity);

        var avatarsDir = Path.GetFullPath(Path.Combine(_currentTempDirectory!, subdirectory));
        var ownPath = ResolveAvatarPathSafely(entity.AvatarFileName);
        if (ownPath != null && !inUse.Contains(ownPath)
            && string.Equals(Path.GetDirectoryName(ownPath), avatarsDir, StringComparison.OrdinalIgnoreCase))
        {
            Directory.CreateDirectory(avatarsDir);
            return (ownPath, entity.AvatarFileName!);
        }

        return FreeAvatarDestination(entityId, subdirectory, ".png", inUse, ownPath: null);
    }

    /// <summary>
    /// A path in <paramref name="subdirectory"/> named after <paramref name="entityId"/> that no
    /// other entity references and no file occupies, except <paramref name="ownPath"/>, which is
    /// the caller's own file and may be kept.
    /// </summary>
    private (string DestPath, string RelativePath) FreeAvatarDestination(
        string entityId, string subdirectory, string extension, HashSet<string> inUse, string? ownPath)
    {
        var avatarsDir = Path.Combine(_currentTempDirectory!, subdirectory);
        Directory.CreateDirectory(avatarsDir);
        var stem = SafeFileName.Create(entityId, "avatar");

        for (var n = 1; ; n++)
        {
            var fileName = n == 1 ? stem + extension : $"{stem}-{n}{extension}";
            var destPath = Path.GetFullPath(Path.Combine(avatarsDir, fileName));
            var isOwn = string.Equals(destPath, ownPath, StringComparison.OrdinalIgnoreCase);
            if (inUse.Contains(destPath) || (!isOwn && File.Exists(destPath)))
                continue;
            return (destPath, $"{subdirectory}/{fileName}");
        }
    }

    // Case-insensitive because the Windows and macOS default file systems are, so "cus-1.png"
    // and "CUS-1.png" are the same file there.
    private HashSet<string> AvatarPathsReferencedByOthers(IAvatarOwner entity)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (CompanyData == null) return paths;

        IEnumerable<IAvatarOwner> owners = CompanyData.Customers;
        foreach (var owner in owners.Concat(CompanyData.Suppliers))
        {
            if (ReferenceEquals(owner, entity)) continue;
            var path = ResolveAvatarPathSafely(owner.AvatarFileName);
            if (path != null) paths.Add(path);
        }
        return paths;
    }

    private void FinalizeAvatarUpdate(IAvatarOwner entity, string relativePath)
    {
        entity.AvatarFileName = relativePath;
        entity.UpdatedAt = DateTime.UtcNow;
        CompanyData!.ChangesMade = true;
        CompanyDataChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task RemoveEntityAvatarAsync(IAvatarOwner entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (CompanyData == null || _currentTempDirectory == null)
            throw new InvalidOperationException("No company is currently open.");

        if (string.IsNullOrEmpty(entity.AvatarFileName))
            return;

        await WriteTempFilesAsync(async () =>
        {
            var existing = entity.AvatarFileName;
            if (string.IsNullOrEmpty(existing))
                return;

            // Only delete files that resolve safely under the temp directory, guard against
            // a crafted AvatarFileName escaping into the rest of the filesystem.
            var fullPath = ResolveAvatarPathSafely(existing);
            if (fullPath != null && File.Exists(fullPath) && !AvatarPathsReferencedByOthers(entity).Contains(fullPath))
            {
                await Task.Run(() => File.Delete(fullPath));
            }

            entity.AvatarFileName = null;
            entity.UpdatedAt = DateTime.UtcNow;
            CompanyData!.ChangesMade = true;
            CompanyDataChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>
    /// Reads the bytes of an entity's avatar file, or null if there's no avatar set or
    /// the file can't be read. Used by the undo system to capture a snapshot before
    /// the avatar is changed so it can be restored later.
    /// </summary>
    private byte[]? ReadEntityAvatarBytes(IAvatarOwner entity)
    {
        var path = GetEntityAvatarPath(entity);
        if (path == null) return null;
        try { return File.ReadAllBytes(path); }
        catch { return null; }
    }

    /// <summary>
    /// Restores an avatar to an exact prior state. Pass <paramref name="bytes"/> = null
    /// to restore "no avatar" (deletes the file and clears AvatarFileName); pass bytes
    /// to write them back as the avatar (no resize, the bytes are already a resized
    /// PNG captured by an earlier <see cref="ReadEntityAvatarBytes"/>). Synchronous so
    /// it can be called directly from undo/redo callbacks; while a save is running the
    /// change waits for it (see <see cref="WriteTempFilesWhenFree"/>).
    /// </summary>
    private void RestoreEntityAvatarSync(IAvatarOwner entity, byte[]? bytes, string subdirectory)
    {
        if (CompanyData == null || _currentTempDirectory == null) return;

        WriteTempFilesWhenFree(() =>
        {
            if (bytes == null)
            {
                var existing = entity.AvatarFileName;
                if (!string.IsNullOrEmpty(existing))
                {
                    var path = ResolveAvatarPathSafely(existing);
                    if (path != null && File.Exists(path) && !AvatarPathsReferencedByOthers(entity).Contains(path))
                    {
                        try { File.Delete(path); } catch { /* best effort */ }
                    }
                }
                entity.AvatarFileName = null;
            }
            else
            {
                var (destPath, relativePath) = PrepareAvatarDestination(entity, entity.Id, subdirectory);
                try
                {
                    File.WriteAllBytes(destPath, bytes);
                    entity.AvatarFileName = relativePath;
                }
                catch
                {
                    // If the write fails, leave the entity without an avatar reference rather
                    // than pointing at a partially-written file.
                    entity.AvatarFileName = null;
                }
            }

            entity.UpdatedAt = DateTime.UtcNow;
            CompanyData!.ChangesMade = true;
            CompanyDataChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>Reads the customer's avatar file as bytes, or null if none/unreadable.</summary>
    public byte[]? ReadCustomerAvatarBytes(Customer customer) => ReadEntityAvatarBytes(customer);

    /// <summary>Reads the supplier's avatar file as bytes, or null if none/unreadable.</summary>
    public byte[]? ReadSupplierAvatarBytes(Supplier supplier) => ReadEntityAvatarBytes(supplier);

    /// <summary>
    /// Restores a customer's avatar to a prior state captured via
    /// <see cref="ReadCustomerAvatarBytes"/>. Null restores "no avatar".
    /// </summary>
    public void RestoreCustomerAvatar(Customer customer, byte[]? bytes)
        => RestoreEntityAvatarSync(customer, bytes, CustomerAvatarSubdirectory);

    /// <summary>
    /// Restores a supplier's avatar to a prior state captured via
    /// <see cref="ReadSupplierAvatarBytes"/>. Null restores "no avatar".
    /// </summary>
    public void RestoreSupplierAvatar(Supplier supplier, byte[]? bytes)
        => RestoreEntityAvatarSync(supplier, bytes, SupplierAvatarSubdirectory);

    /// <summary>
    /// Move the avatar file to track a renamed entity Id. Failure is non-fatal: if the
    /// file move can't complete, AvatarFileName is left at its previous value and the
    /// avatar simply won't load until the user re-uploads. While a save is running the
    /// move waits for it (see <see cref="WriteTempFilesWhenFree"/>).
    /// </summary>
    private void TryMoveEntityAvatarOnRename(IAvatarOwner entity, string newId, string subdirectory)
    {
        if (string.IsNullOrEmpty(entity.AvatarFileName) || _currentTempDirectory == null)
            return;

        WriteTempFilesWhenFree(() =>
        {
            // Checked again: a queued move runs later, after an undo may have removed the avatar.
            if (string.IsNullOrEmpty(entity.AvatarFileName))
                return;

            try
            {
                var oldPath = ResolveAvatarPathSafely(entity.AvatarFileName);
                var inUse = AvatarPathsReferencedByOthers(entity);
                var ext = Path.GetExtension(entity.AvatarFileName);
                var (newPath, newRelative) = FreeAvatarDestination(newId, subdirectory, ext, inUse, oldPath);

                if (string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase))
                    return;

                if (oldPath != null && File.Exists(oldPath))
                {
                    // Files written before avatar names were kept unique can be shared by two
                    // entities; the other one still needs its copy.
                    if (inUse.Contains(oldPath))
                        File.Copy(oldPath, newPath);
                    else
                        File.Move(oldPath, newPath);
                }
                // Always update AvatarFileName to the new relative path: even if the old file was missing or unsafe, the entity record should now point inside the temp dir using the new Id.
                entity.AvatarFileName = newRelative;
            }
            catch
            {
                // Leave AvatarFileName as-is.
            }
        });
    }

    /// <summary>
    /// Gets the absolute on-disk path to a customer's avatar image, or null when there is no
    /// avatar set, the file is missing, or the stored path escapes the company temp directory.
    /// </summary>
    public string? GetCustomerAvatarPath(Customer customer) => GetEntityAvatarPath(customer);

    /// <summary>
    /// Gets the absolute on-disk path to a supplier's avatar image, or null when there is no
    /// avatar set, the file is missing, or the stored path escapes the company temp directory.
    /// </summary>
    public string? GetSupplierAvatarPath(Supplier supplier) => GetEntityAvatarPath(supplier);

    /// <summary>
    /// Whether another running instance has <paramref name="filePath"/> open. False for the
    /// company this instance has open.
    /// </summary>
    public bool IsOpenInAnotherInstance(string filePath) => _instanceLock.IsHeldByAnotherInstance(filePath);

    /// <summary>
    /// Whether the open company's file can be renamed to <paramref name="newPath"/>: a name it
    /// doesn't already have, with no other file there. A change of capitalization alone counts as
    /// free, since where file names ignore case the file found there is this one. Where they
    /// don't and another file has that name, the move is refused and the save keeps the old name.
    /// </summary>
    public bool CanRenameTo(string newPath) =>
        CurrentFilePath != null && CurrentFilePath != newPath
        && (string.Equals(CurrentFilePath, newPath, StringComparison.OrdinalIgnoreCase) || !File.Exists(newPath));

    /// <summary>
    /// Schedules a file rename to be applied on the next save.
    /// The rename is deferred so that closing without saving leaves the original file untouched.
    /// </summary>
    public void SetPendingRename(string newPath)
    {
        PendingRenamePath = newPath;
    }

    /// <summary>
    /// Clears any pending rename (e.g., when changes are undone or discarded).
    /// </summary>
    public void ClearPendingRename()
    {
        PendingRenamePath = null;
    }

    /// <summary>
    /// Puts back the rename that was queued at an earlier point, or none, as undoing or redoing an edit does.
    /// </summary>
    public void RestorePendingRename(string? path)
    {
        PendingRenamePath = path;
    }

    /// <summary>
    /// Gets the path the file will be renamed to on next save, or null if no rename is pending.
    /// </summary>
    public string? PendingRenamePath { get; private set; }

    /// <summary>
    /// Event raised when a company is opened.
    /// </summary>
    public event EventHandler<CompanyOpenedEventArgs>? CompanyOpened;

    /// <summary>
    /// Event raised when a company is closed.
    /// </summary>
    public event EventHandler? CompanyClosed;

    /// <summary>
    /// Event raised just before a company is saved, allowing listeners to sync
    /// in-memory state (like the event log) to CompanyData before persistence.
    /// </summary>
    public event EventHandler<CompanySavingEventArgs>? CompanySaving;

    /// <summary>
    /// Event raised when a company is saved, with how long the save took.
    /// </summary>
    public event EventHandler<CompanySavedEventArgs>? CompanySaved;

    private static CompanySavedEventArgs CreateSavedEventArgs(string kind, Stopwatch stopwatch, string? filePath, bool isEncrypted)
    {
        long fileSize = 0;
        try
        {
            if (filePath != null)
                fileSize = new FileInfo(filePath).Length;
        }
        catch (IOException)
        {
            // Only reported with the timing, so an unreadable size is left at zero.
        }
        catch (UnauthorizedAccessException)
        {
        }

        return new CompanySavedEventArgs(kind, stopwatch.ElapsedMilliseconds, fileSize, isEncrypted);
    }

    /// <summary>
    /// Event raised when the open company's file was renamed during a save.
    /// Listeners should refresh any cached recent-company UI to reflect the new path.
    /// </summary>
    public event EventHandler<CompanyRenamedEventArgs>? CompanyRenamed;

    /// <summary>
    /// Event raised when the company data changes.
    /// </summary>
    public event EventHandler? CompanyDataChanged;

    /// <summary>
    /// Event raised when a password is needed to open an encrypted file.
    /// </summary>
    public event EventHandler<PasswordRequiredEventArgs>? PasswordRequired;

    /// <summary>
    /// Async callback for requesting password from UI. Set this to enable async password prompts.
    /// </summary>
    public Func<string, Task<string?>>? PasswordRequestCallback { get; set; }

    /// <summary>Runs while the company is still open at the start of a close, so a signed-in BIR user can be signed out of the file.</summary>
    public Func<Task>? BeforeClose { get; set; }

    /// <summary>
    /// Creates a new CompanyManager instance.
    /// </summary>
    public CompanyManager(
        FileService fileService,
        GlobalSettingsService settingsService,
        FooterService footerService,
        IErrorLogger? errorLogger = null)
    {
        _fileService = fileService ?? throw new ArgumentNullException(nameof(fileService));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _footerService = footerService ?? throw new ArgumentNullException(nameof(footerService));
        _errorLogger = errorLogger;
    }

    // Test-only constructor: leaves the file-system services unset.
    private CompanyManager()
    {
        _fileService = null!;
        _settingsService = null!;
        _footerService = null!;
        _errorLogger = null;
    }

    /// <summary>
    /// Creates a CompanyManager wrapping an existing in-memory <see cref="CompanyData"/> for unit
    /// tests, with no file-system dependencies. Lets tests drive ViewModels that read
    /// <c>App.CompanyManager.CompanyData</c> without opening a real company file.
    /// </summary>
    internal static CompanyManager CreateForTesting(CompanyData data)
    {
        return new CompanyManager { CompanyData = data };
    }

    /// <summary>
    /// Creates a new company file.
    /// </summary>
    /// <param name="filePath">Path where the file will be saved.</param>
    /// <param name="companyName">Name of the company.</param>
    /// <param name="password">Optional password for encryption.</param>
    /// <param name="companyInfo">Optional company information.</param>
    /// <param name="openingBalance">The bank balance the company starts from, if the user gave one.</param>
    /// <param name="language">The language the app is in, which the company starts in.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task CreateCompanyAsync(
        string filePath,
        string companyName,
        string? password = null,
        CompanyInfo? companyInfo = null,
        string? defaultCurrency = null,
        OpeningBalance? openingBalance = null,
        string? language = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);
        ArgumentException.ThrowIfNullOrEmpty(companyName);

        // Refuse to overwrite a file another running instance holds open (the Create/Save-As dialog lets the user pick any existing .argo path).
        if (_instanceLock.IsHeldByAnotherInstance(filePath))
        {
            throw new CompanyAlreadyOpenException(filePath);
        }

        // Close any existing company
        if (IsCompanyOpen)
        {
            await CloseCompanyAsync(cancellationToken);
        }

        // Create temporary directory for the new company
        _currentTempDirectory = SecureTempDirectory.Create();
        _workingDirectoryLock = SecureTempDirectory.Hold(_currentTempDirectory);

        try
        {
            // Create company directory inside temp
            var companyDir = Path.Combine(_currentTempDirectory, ToCompanyFileName(companyName));
            Directory.CreateDirectory(companyDir);

            // Create default company data
            CompanyData = new CompanyData();
            CompanyData.Settings.Company.Name = companyName;
            CompanyData.Settings.AppVersion = AppInfo.VersionNumber;

            // Apply company info if provided
            if (companyInfo != null)
            {
                CompanyData.Settings.Company = companyInfo;
                StarterCategories.AddTo(CompanyData, companyInfo.Industry);
            }
            MexicoRegimen.Follow(CompanyData);

            // A new company has no records to give codes, and its registrations are the ones the owner confirmed, so the update never adds any back.
            CompanyData.Settings.TaxCodesHealedVersion = TaxCodesHealVersion;

            if (string.IsNullOrEmpty(CompanyData.Settings.Company.Name))
                CompanyData.Settings.Company.Name = companyName;

            // Before CompanyOpened is raised below, so its subscribers see the chosen currency and language.
            if (!string.IsNullOrEmpty(defaultCurrency))
                CompanyData.Settings.Localization.Currency = defaultCurrency;
            if (!string.IsNullOrEmpty(language))
                CompanyData.Settings.Localization.Language = language;

            CompanyData.Settings.OpeningBalance = openingBalance;

            // Save all data to temp directory first (before creating receipts subdirectory,
            // otherwise GetCompanyDirectory will incorrectly find receipts/ as the company dir)
            await _fileService.SaveCompanyDataAsync(companyDir, CompanyData, cancellationToken);

            // Create receipts subdirectory after saving data files
            Directory.CreateDirectory(Path.Combine(companyDir, "receipts"));

            var tempDirectory = _currentTempDirectory;
            await Task.Run(() => _fileService.SaveCompanyAsync(filePath, tempDirectory, password, cancellationToken), cancellationToken);

            // The new company is now durably on disk, so it starts with no unsaved changes.
            CompanyData.MarkAsSaved();

            CurrentFilePath = filePath;
            _currentPassword = password;

            // Hold a read lock on the file to prevent deletion while the company is open
            AcquireFileLock(filePath);
            // Claim the cross-instance lock (the held-elsewhere case was already rejected above).
            _instanceLock.TryAcquire(filePath);

            // Add to recent companies
            _settingsService.AddRecentCompany(filePath);
            await _settingsService.SaveGlobalSettingsAsync(cancellationToken);

            // Raise event
            CompanyOpened?.Invoke(this, new CompanyOpenedEventArgs(companyName, filePath, false));
        }
        catch (Exception ex)
        {
            // Clean up on failure
            _instanceLock.Release();
            // A security block is recoverable and the caller logs which outcome the user
            // chose, so logging here as well recorded every blocked create twice.
            if (!FileAccessHelper.IsLikelySecurityBlock(ex))
                _errorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to create company");
            DeleteTempDirectoryAfterFailure();
            CompanyData = null;
            throw;
        }
    }

    /// <summary>
    /// Opens an existing company file.
    /// </summary>
    /// <param name="filePath">Path to the .argo file.</param>
    /// <param name="password">Password if the file is encrypted (or null to prompt).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="InvalidOperationException">Another open has not finished yet.</exception>
    public async Task<bool> OpenCompanyAsync(
        string filePath,
        string? password = null,
        CancellationToken cancellationToken = default)
    {
        // The UI stays responsive while a file opens, so a second request (a file double-clicked in Finder, say) can arrive mid-open.
        if (Interlocked.Exchange(ref _isOpening, 1) == 1)
            throw new InvalidOperationException("Another company is still being opened.");

        try
        {
            return await OpenCompanyCoreAsync(filePath, password, cancellationToken);
        }
        finally
        {
            Volatile.Write(ref _isOpening, 0);
        }
    }

    private async Task<bool> OpenCompanyCoreAsync(
        string filePath,
        string? password,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);

        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("Company file not found.", filePath);
        }

        // Checked before the current company closes, or a blocked open still closes it and drops the user on the welcome screen.
        if (_instanceLock.IsHeldByAnotherInstance(filePath))
        {
            throw new CompanyAlreadyOpenException(filePath);
        }

        // The new file is unlocked and read before the current company closes, so a cancelled password prompt or a file that cannot be opened leaves the current company open.
        string? tempDirectory = null;
        FileStream? workingDirectoryLock = null;
        var claimed = false;
        var opened = false;
        try
        {
            var isEncrypted = await _fileService.IsFileEncryptedAsync(filePath);

            if (isEncrypted && string.IsNullOrEmpty(password))
            {
                // Try async callback first (preferred)
                if (PasswordRequestCallback != null)
                {
                    password = await PasswordRequestCallback(filePath);
                    if (string.IsNullOrEmpty(password))
                    {
                        return false;
                    }
                }
                else
                {
                    // Fall back to synchronous event (for backwards compatibility)
                    var args = new PasswordRequiredEventArgs();
                    PasswordRequired?.Invoke(this, args);

                    if (args.IsCancelled || string.IsNullOrEmpty(args.Password))
                    {
                        return false;
                    }

                    password = args.Password;
                }
            }

            // Key derivation, decryption, decompression, extraction and parsing all run on the thread pool: parts of them complete synchronously, which froze the UI for the whole open.
            var openedDirectory = await Task.Run(
                () => _fileService.OpenCompanyAsync(filePath, password, cancellationToken));
            tempDirectory = openedDirectory;
            workingDirectoryLock = SecureTempDirectory.Hold(openedDirectory);

            // Load company data, but defer receipts (they carry base64 image data and aren't needed to show the dashboard).
            var companyData = await Task.Run(
                () => _fileService.LoadCompanyDataAsync(openedDirectory, cancellationToken, loadReceipts: false));
            companyData.Settings.CreatedAt ??= (await _footerService.ReadFooterAsync(filePath, cancellationToken))?.CreatedAt;

            // Checked again because another window can open the file while the password prompt is up.
            if (_instanceLock.IsHeldByAnotherInstance(filePath))
            {
                throw new CompanyAlreadyOpenException(filePath);
            }

            // Close any existing company (this releases the previous company's instance lock).
            if (IsCompanyOpen)
            {
                await CloseCompanyAsync(cancellationToken);
            }

            // Claimed for real now that the current company is closed, since the peek above can race another window opening the same file.
            if (!_instanceLock.TryAcquire(filePath))
            {
                throw new CompanyAlreadyOpenException(filePath);
            }

            claimed = true;
            _currentTempDirectory = openedDirectory;
            _workingDirectoryLock = workingDirectoryLock;
            CompanyData = companyData;
            StartReceiptsBackgroundLoad(openedDirectory, CompanyData);

            // Runs before the heal: it removes Payment rows, and the heal
            // recalculates invoice totals from whatever is left.
            MigrateRevenueLinkedPayments(CompanyData);

            // One-time recalc: heal any historic drift between Invoice
            // totals and the Payment rows that drive them.
            HealInvoiceTotalsIfNeeded(CompanyData);

            // Stock already on hand was expensed when bought, so it must not count as cost of
            // goods sold again when it sells.
            StartCostOfGoodsIfNeeded(CompanyData);

            RecordImportedRefundsIfNeeded(CompanyData);
            LinkRecurringSourcesIfNeeded(CompanyData);
            ReactivateArchivedCustomers(CompanyData);
            AssignTaxCodePartIds(CompanyData);
            SalesTax.TaxCodeHeal.HealIfNeeded(CompanyData, SalesTax.SalesTaxRulesService.Shared);
            // A corrected rules file on the server reaches the owner without a new release of the app.
            SalesTax.SalesTaxRulesUpdateService.CheckForUpdates(CompanyData, _errorLogger);

            // Not marked as a change, so opening a file never asks to save it; the next open gives the same trips the same car.
            MileageLog.AssignCarless(CompanyData);
            MileageLog.KeepKilometresFromBefore(CompanyData);
            BusinessTypes.MarkCorporationFromBefore(CompanyData.Settings);
            MexicoRegimen.Follow(CompanyData);

            CurrentFilePath = filePath;
            _currentPassword = password;

            // Sync the company name from the file name so that external renames (e.g., via the OS file explorer) are reflected in the app.
            var fileBaseName = Path.GetFileNameWithoutExtension(filePath);
            if (!string.IsNullOrEmpty(fileBaseName) && !IsFileNameFor(CompanyData.Settings.Company.Name, fileBaseName))
            {
                CompanyData.Settings.Company.Name = fileBaseName;
            }

            // Hold a read lock on the file to prevent deletion while the company is open
            AcquireFileLock(filePath);

            // Add to recent companies
            _settingsService.AddRecentCompany(filePath);
            await _settingsService.SaveGlobalSettingsAsync(cancellationToken);

            // Raise event
            CompanyOpened?.Invoke(this, new CompanyOpenedEventArgs(
                CompanyData.Settings.Company.Name,
                filePath,
                isEncrypted));

            opened = true;
            return true;
        }
        catch (CompanyPasswordException)
        {
            // Invalid password - let UI handle retry.
            throw;
        }
        catch (Exception ex)
        {
            // The app asks the user to update instead, so an older copy opening a newer file is not a fault.
            if (ex is not (CompanyFileTooNewException or CompanyAlreadyOpenException))
                UserFileFailure.Report(_errorLogger, ex, "Failed to open company", ErrorCategory.FileSystem, "CompanyFileUnreadable");
            if (claimed)
            {
                ReleaseFileLock();
                CompanyData = null;
            }
            throw;
        }
        finally
        {
            if (!opened)
            {
                if (claimed)
                {
                    _instanceLock.Release();
                    DeleteTempDirectoryAfterFailure();
                }
                else
                {
                    workingDirectoryLock?.Dispose();
                    DeleteDirectoryAfterFailure(tempDirectory);
                }
            }
        }
    }

    /// <summary>
    /// Removes the temp directory of a create or open that failed. A file still held by antivirus or
    /// the indexer makes the delete throw on Windows, and that must not replace the exception the
    /// user needs to see, such as the one asking them to update Argo Books.
    /// </summary>
    private void DeleteTempDirectoryAfterFailure()
    {
        var tempDirectory = _currentTempDirectory;
        _currentTempDirectory = null;
        _workingDirectoryLock?.Dispose();
        _workingDirectoryLock = null;
        DeleteDirectoryAfterFailure(tempDirectory);
    }

    private void DeleteDirectoryAfterFailure(string? tempDirectory)
    {
        if (tempDirectory == null)
            return;

        try
        {
            if (Directory.Exists(tempDirectory))
                Directory.Delete(tempDirectory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _errorLogger?.LogWarning($"Could not remove the temp directory of a failed open: {ex.Message}", "CompanyManager");
        }
    }

    /// <summary>
    /// Current version of the invoice-totals healing logic. Bump this when the
    /// healing rules change so the pass re-runs once on the next open.
    /// </summary>
    public const string InvoiceTotalsHealVersion = "4";

    /// <summary>
    /// One-time recalc that heals any historic drift between Invoice totals and
    /// the Payment rows that drive them. Only runs for invoices that actually
    /// have Payment rows; spreadsheet imports without payments record AmountPaid
    /// directly on the invoice and would otherwise be wiped to zero here. Uses
    /// Recalculate (not just RecalculateFromPayments) so stored Status is also
    /// healed, e.g. Paid to PartiallyRefunded for historic invoices saved before
    /// the refund-status rules.
    ///
    /// Skipped once <see cref="CompanySettings.InvoiceTotalsHealedVersion"/>
    /// matches <see cref="InvoiceTotalsHealVersion"/>. The marker persists on the
    /// next save; the pass is idempotent, so re-running it before then is harmless.
    /// </summary>
    public static void HealInvoiceTotalsIfNeeded(CompanyData data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (data.Settings.InvoiceTotalsHealedVersion == InvoiceTotalsHealVersion)
            return;

        var invoicesWithPayments = data.Payments
            .Select(p => p.InvoiceId)
            .Where(id => !string.IsNullOrEmpty(id))
            .ToHashSet();

        // Track whether the heal actually changed anything.
        var healed = false;
        foreach (var invoice in data.Invoices)
        {
            if (invoicesWithPayments.Contains(invoice.Id))
            {
                var before = (invoice.AmountPaid, invoice.AmountRefunded, invoice.AmountCredited, invoice.Balance,
                    invoice.BalanceUSD, invoice.Status);
                // Version 4: what is still owed in USD is valued at the invoice's own rate.
                InvoiceTotalsService.Recalculate(invoice, data.Payments);
                var after = (invoice.AmountPaid, invoice.AmountRefunded, invoice.AmountCredited, invoice.Balance,
                    invoice.BalanceUSD, invoice.Status);
                if (!before.Equals(after))
                    healed = true;
            }
        }

        // Version 2: an invoice paid in full counts its revenue as collected. Payments recorded by hand never marked it, and a portal refund took a paid invoice's revenue out.
        foreach (var revenue in data.Revenues)
        {
            if (string.IsNullOrEmpty(revenue.InvoiceId) || RevenueAggregator.IsCollected(revenue))
                continue;

            if (data.GetInvoice(revenue.InvoiceId) is { } invoice && invoice.IsPaidInFull)
            {
                revenue.PaymentStatus = RevenuePaymentStatus.Paid;
                healed = true;
            }
        }

        // Version 3: a security deposit is held, not earned (Calculations.md §4).
        if (HealedVersionNumber(data.Settings.InvoiceTotalsHealedVersion) < 3)
        {
            foreach (var invoice in data.Invoices.Where(i => i.SecurityDeposit > 0))
                healed |= TakeDepositOutOfRevenue(data, invoice) | SplitDepositOutOfRefunds(data, invoice);
        }

        data.Settings.InvoiceTotalsHealedVersion = InvoiceTotalsHealVersion;
        if (healed)
            data.ChangesMade = true;
    }

    private static int HealedVersionNumber(string? version) =>
        int.TryParse(version, out var number) ? number : 0;

    private static bool TakeDepositOutOfRevenue(CompanyData data, Invoice invoice)
    {
        var deposit = invoice.SecurityDeposit;
        var pendingKeys = new List<PendingConversionKey>();
        var changed = false;

        // Only revenue still carrying the invoice's whole total counted the deposit. Revenue the user
        // entered before making the invoice from it never did.
        foreach (var revenue in data.Revenues.Where(r => r.InvoiceId == invoice.Id && !r.IsKeptDeposit
                     && r.Total > 0 && Math.Abs(r.Total - invoice.Total) < 0.01m))
        {
            var total = revenue.Total - deposit;
            var depositUSD = revenue.TotalUSD * deposit / revenue.Total;
            revenue.TotalUSD = revenue.TotalUSD * total / revenue.Total;
            revenue.FeeUSD = Math.Max(0m, revenue.FeeUSD - depositUSD);
            revenue.Fee = Math.Max(0m, revenue.Fee - deposit);
            revenue.Total = total;

            // A revenue still waiting for its rate converts from its queue entry, not the row.
            if (UsdConversion.Queued(data, UsdConversion.KeyOf(revenue)) is { } pending)
            {
                pending.Total = total;
                pending.Fee = Math.Max(0m, pending.Fee - deposit);
                pendingKeys.Add(pending.Key);
            }
            changed = true;
        }

        if (pendingKeys.Count > 0)
            UsdConversion.Mirror(data, pendingKeys);
        return changed;
    }

    private static bool SplitDepositOutOfRefunds(CompanyData data, Invoice invoice)
    {
        var refunds = data.Payments
            .Where(p => p.IsRefund && p.InvoiceId == invoice.Id)
            .OrderBy(p => p.Date)
            .ToList();
        if (refunds.Count == 0 || refunds.Any(p => p.DepositAmount > 0))
            return false;

        var held = invoice.SecurityDeposit;
        foreach (var refund in refunds)
        {
            refund.DepositAmount = SecurityDeposits.RefundPortion(Math.Abs(refund.Amount), null, held);
            held -= refund.DepositAmount;
        }
        return true;
    }

    public const string RevenuePaymentsMigrationVersion = "1";

    /// <summary>
    /// Folds payments that were attached to a Revenue into the Revenue itself, then
    /// removes them. Payments became invoice-only in v2.0.12, so these rows have
    /// nowhere to live. Any file last written by v2.0.11 or earlier can contain them.
    /// </summary>
    /// <remarks>
    /// The Revenue is marked collected before its payments go, otherwise money the user
    /// genuinely received would vanish from cash: a Revenue left Pending is excluded from
    /// the cash figures, and the payments were the only record it had arrived. For a sale
    /// only part-collected this counts the whole amount early, which is the accepted
    /// trade: Revenue has a status but no amount-paid field, so partial collection cannot
    /// be represented once the payments are gone.
    ///
    /// Deleting these also removes a double-count. A collected Revenue and its payments
    /// were both being summed into Balance Sheet cash and Cash Flow.
    ///
    /// Same version-marker approach as <see cref="HealInvoiceTotalsIfNeeded"/>: the marker
    /// lives in appSettings.json while the rows live elsewhere, so ChangesMade is flagged
    /// to force a full save rather than a settings-only one.
    /// </remarks>
    public static void MigrateRevenueLinkedPayments(CompanyData data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (data.Settings.RevenuePaymentsMigratedVersion == RevenuePaymentsMigrationVersion)
            return;

        List<Payment> revenueLinked = data.Payments
            .Where(p => !string.IsNullOrEmpty(p.RevenueId) && string.IsNullOrEmpty(p.InvoiceId))
            .ToList();

        if (revenueLinked.Count > 0)
        {
            foreach (string revenueId in revenueLinked.Select(p => p.RevenueId).Distinct())
            {
                Revenue? revenue = data.Revenues.FirstOrDefault(r => r.Id == revenueId);
                if (revenue != null && !RevenueAggregator.IsCollected(revenue))
                {
                    revenue.PaymentStatus = RevenuePaymentStatus.Paid;
                }
            }

            foreach (Payment payment in revenueLinked)
            {
                data.Payments.Remove(payment);
            }

            data.ChangesMade = true;
        }

        data.Settings.RevenuePaymentsMigratedVersion = RevenuePaymentsMigrationVersion;
    }

    /// <summary>
    /// Version of <see cref="StartCostOfGoodsIfNeeded"/>. Changing it sets opening units again.
    /// </summary>
    public const string CostOfGoodsStartVersion = "1";

    /// <summary>
    /// Stock on hand before cost of goods sold began was counted as an expense when it was bought.
    /// Recording it as opening units lets sales use it up at no cost rather than counting it twice
    /// (docs/Calculations.md §14).
    ///
    /// Same version-marker approach as <see cref="HealInvoiceTotalsIfNeeded"/>. Only a company
    /// holding stock is flagged for a full save; one without stock has nothing to set aside, so
    /// running the pass again on a later open changes nothing until it has stock.
    /// </summary>
    public static void StartCostOfGoodsIfNeeded(CompanyData data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (data.Settings.CostOfGoodsStartedVersion == CostOfGoodsStartVersion)
            return;

        foreach (var item in data.Inventory.Where(i => i.InStock > 0))
        {
            item.OpeningUnits = item.InStock;
            data.ChangesMade = true;
        }

        data.Settings.CostOfGoodsStartedVersion = CostOfGoodsStartVersion;
    }

    /// <summary>
    /// Version of <see cref="RecordImportedRefundsIfNeeded"/>. Changing it runs the pass again.
    /// </summary>
    public const string ImportedRefundsVersion = "1";

    /// <summary>
    /// Records the refund for each return a Stripe or Argo Books API sync brought in without one, so the
    /// money it gave back comes off revenue, tax and cash on the return's date (docs/Calculations.md §10).
    /// Only returns with no items on a sale those syncs imported are touched: one made in the app lists
    /// what came back and records its refund itself.
    ///
    /// Same version-marker approach as <see cref="HealInvoiceTotalsIfNeeded"/>.
    /// </summary>
    public static void RecordImportedRefundsIfNeeded(CompanyData data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (data.Settings.ImportedRefundsRecordedVersion == ImportedRefundsVersion)
            return;

        var imported = data.Revenues
            .Where(ImportTracking.IsFromSync)
            .Select(r => r.Id)
            .ToHashSet();
        var waiting = data.Returns
            .Where(r => r.ReturnType == "Customer" && r.Status == ReturnStatus.Completed && r.Items.Count == 0
                        && string.IsNullOrEmpty(r.RefundRecordId) && string.IsNullOrEmpty(r.CreditNoteId)
                        && imported.Contains(r.OriginalTransactionId))
            .OrderBy(r => r.ReturnDate)
            .ToList();

        foreach (var returnRecord in waiting)
        {
            if (ReturnRefunds.Record(data, returnRecord) != null)
                data.ChangesMade = true;
        }

        data.Settings.ImportedRefundsRecordedVersion = ImportedRefundsVersion;
    }

    /// <summary>Version of <see cref="LinkRecurringSourcesIfNeeded"/>. Changing it runs the pass again.</summary>
    public const string RecurringSourcesLinkVersion = "1";

    /// <summary>Links older schedules to the draft they were set up from, so finishing that draft still updates what later invoices copy.</summary>
    public static void LinkRecurringSourcesIfNeeded(CompanyData data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (data.Settings.RecurringSourcesLinkedVersion == RecurringSourcesLinkVersion)
            return;

        foreach (var schedule in data.RecurringInvoices.Where(s => string.IsNullOrEmpty(s.SourceInvoiceId) && s.LastGeneratedAt == null))
        {
            // A schedule that has made no invoice of its own yet has only the one it was set up from.
            var invoices = data.Invoices.Where(i => i.RecurringInvoiceId == schedule.Id).Take(2).ToList();
            if (invoices is [{ Status: InvoiceStatus.Draft } source])
            {
                schedule.SourceInvoiceId = source.Id;
                data.ChangesMade = true;
            }
        }

        data.Settings.RecurringSourcesLinkedVersion = RecurringSourcesLinkVersion;
    }

    /// <summary>Version of <see cref="SalesTax.TaxCodeHeal"/>. Changing it runs the update again; 2 redoes the recurring templates version 1 left without tax.</summary>
    public const string TaxCodesHealVersion = "2";

    /// <summary>Makes a customer stored as Archived Active, because a customer is only Active or Inactive and nothing in the app can change an Archived one.</summary>
    public static void ReactivateArchivedCustomers(CompanyData data)
    {
        ArgumentNullException.ThrowIfNull(data);

        foreach (var customer in data.Customers.Where(c => c.Status == EntityStatus.Archived))
        {
            customer.Status = EntityStatus.Active;
            data.ChangesMade = true;
        }
    }

    /// <summary>Gives each custom tax part without an id one and marks it to be saved, so the records charged under it keep matching it.</summary>
    public static void AssignTaxCodePartIds(CompanyData data)
    {
        ArgumentNullException.ThrowIfNull(data);

        foreach (var part in data.TaxCodes.SelectMany(c => c.Parts).Where(p => string.IsNullOrEmpty(p.Id)))
        {
            part.Id = Models.SalesTax.TaxCodePart.NewId();
            data.ChangesMade = true;
        }
    }

    /// <summary>
    /// Starts reading receipts.json on a background thread. The read does no shared-state
    /// mutation; the merge into CompanyData.Receipts happens in EnsureReceiptsLoadedAsync.
    /// </summary>
    private void StartReceiptsBackgroundLoad(string tempDirectory, CompanyData target)
    {
        lock (_receiptsLock)
        {
            _receiptsMerged = false;
            _receiptsLoadTarget = target;
            _receiptsLoadDirectory = tempDirectory;
            _receiptsLoadTask = ReadReceiptsInBackground(tempDirectory);
        }
    }

    private Task<List<Models.Tracking.Receipt>> ReadReceiptsInBackground(string tempDirectory)
    {
        var reader = ReceiptsReaderOverride;
        return Task.Run(() => reader != null ? reader(tempDirectory) : _fileService.LoadReceiptsAsync(tempDirectory));
    }

    /// <summary>
    /// Awaits the background receipts load started on open and merges the persisted
    /// receipts into <see cref="CompanyData"/> exactly once. Must be awaited before any
    /// save that writes receipts.json and before the receipts UI reads attachments, so
    /// the deferred load can never drop receipt data.
    ///
    /// The continuation (the merge) runs on the caller's context. All real callers are on
    /// the UI thread, so this preserves the app-wide invariant that CompanyData.Receipts
    /// is only mutated on the UI thread. Receipts added by the user during the load window
    /// are already in the list and are preserved (the persisted ones are appended).
    /// </summary>
    public async Task EnsureReceiptsLoadedAsync()
    {
        Task<List<Models.Tracking.Receipt>>? task;
        CompanyData? target;
        lock (_receiptsLock)
        {
            if (_receiptsMerged)
                return;
            // A read that failed, for example while antivirus held the file, is tried again, so one failure does not block every save for the rest of the session.
            if (_receiptsLoadTask is { IsFaulted: true } failed && _receiptsLoadDirectory is { } directory
                && ReferenceEquals(CompanyData, _receiptsLoadTarget))
            {
                // Read here so the replaced read's failure is handled, rather than reported later as a crash.
                _ = failed.Exception;
                _receiptsLoadTask = ReadReceiptsInBackground(directory);
            }
            task = _receiptsLoadTask;
            target = _receiptsLoadTarget;
        }
        if (task == null)
            return;

        List<Models.Tracking.Receipt> loaded;
        try
        {
            loaded = await task;
        }
        catch
        {
            // A company switch can delete the temp directory mid-read, faulting the load. That's expected and harmless because we'd skip the merge anyway (different company).
            lock (_receiptsLock)
            {
                if (_receiptsMerged || !ReferenceEquals(CompanyData, target))
                    return;
            }
            throw;
        }

        lock (_receiptsLock)
        {
            if (_receiptsMerged)
                return;
            // Only merge if the company hasn't changed since the load started; otherwise these
            // receipts belong to a company that is no longer open.
            if (!ReferenceEquals(CompanyData, target))
                return;
            CompanyData?.Receipts.AddRange(loaded);
            _receiptsMerged = true;
        }
    }

    /// <summary>
    /// Saves the current company to its file.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="kind">What prompted the save, reported with its timing on <see cref="CompanySaved"/>.
    /// Saves made as a side effect of an action, such as sending an invoice, leave the default.</param>
    public async Task SaveCompanyAsync(CancellationToken cancellationToken = default, string kind = "automatic")
    {
        await _saveLock.WaitAsync(cancellationToken);
        var stopwatch = Stopwatch.StartNew();
        try
        {
            if (!IsCompanyOpen || CurrentFilePath == null || _currentTempDirectory == null)
            {
                throw new InvalidOperationException("No company is currently open.");
            }

            // Make sure the deferred receipts have been merged before we write
            // receipts.json, otherwise the save would drop them.
            await EnsureReceiptsLoadedAsync();

            // Notify listeners to sync in-memory state before saving
            CompanySaving?.Invoke(this, new CompanySavingEventArgs(isBackup: false));

            // An edit made during the awaits below may miss the file, so it must stay unsaved.
            var changeCount = CompanyData!.ChangeCount;

            // Save data to temp directory. The flag goes up first, because a write that stops part way, on a full disk say, leaves files the company's file does not match.
            var companyDir = GetCompanyDirectory(_currentTempDirectory);
            _workingFolderAheadOfFile = true;
            CountSaveForPhone(CompanyData!);
            await _fileService.SaveCompanyDataAsync(companyDir, CompanyData!, cancellationToken);

            // Apply pending rename before saving so the file is saved at the new path.
            string? renamedFrom = null;

            if (PendingRenamePath != null && PendingRenamePath != CurrentFilePath)
            {
                var oldPath = CurrentFilePath;
                ReleaseFileLock();
                try
                {
                    // overwrite: false makes File.Move atomic: the OS rejects an existing
                    // destination, so there's no TOCTOU window between the check and the move.
                    File.Move(CurrentFilePath, PendingRenamePath, overwrite: false);
                    CurrentFilePath = PendingRenamePath;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                               or ArgumentException or NotSupportedException)
                {
                    // The file keeps its name. The data still gets saved, and the rename is dropped
                    // below rather than left to fail every save after this one.
                    _errorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to rename company file");
                }
                finally
                {
                    AcquireFileLock(CurrentFilePath);
                }

                // Update the recent companies list so the old path is replaced with the new one
                if (CurrentFilePath != oldPath)
                {
                    // Move the cross-instance lock onto the new path so a second instance is
                    // blocked from the renamed file (and freed from the old one).
                    _instanceLock.TryAcquire(CurrentFilePath);
                    _settingsService.RemoveRecentCompany(oldPath);
                    _settingsService.AddRecentCompany(CurrentFilePath);
                    await _settingsService.SaveGlobalSettingsAsync(cancellationToken);
                    renamedFrom = oldPath;
                }

                PendingRenamePath = null;
            }

            // Release file lock before saving (save uses exclusive access), then re-acquire
            ReleaseFileLock();
            try
            {
                await PackTempDirectoryAsync(CurrentFilePath, _currentPassword, cancellationToken);
            }
            finally
            {
                AcquireFileLock(CurrentFilePath);
            }
            _workingFolderAheadOfFile = false;

            CompanyData!.MarkAsSaved(changeCount);
            ForgetChangesWithoutUndoUpTo(changeCount);

            // Now that the file at the new path contains the freshly-written footer with the updated company name, listeners can refresh recent-company UI from disk and pick up the new name.
            if (renamedFrom != null)
            {
                CompanyRenamed?.Invoke(this, new CompanyRenamedEventArgs(renamedFrom, CurrentFilePath));
            }

            CompanySaved?.Invoke(this, CreateSavedEventArgs(kind, stopwatch, CurrentFilePath, IsEncrypted));
        }
        finally
        {
            _saveLock.Release();
        }
    }

    /// <summary>
    /// Saves the current company to a new file location.
    /// </summary>
    /// <param name="newFilePath">New file path.</param>
    /// <param name="newPassword">New password (null to keep existing, empty string to remove).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task SaveCompanyAsAsync(
        string newFilePath,
        string? newPassword = null,
        CancellationToken cancellationToken = default)
    {
        await _saveLock.WaitAsync(cancellationToken);
        var stopwatch = Stopwatch.StartNew();
        try
        {
            if (!IsCompanyOpen || _currentTempDirectory == null)
            {
                throw new InvalidOperationException("No company is currently open.");
            }

            ArgumentException.ThrowIfNullOrEmpty(newFilePath);

            // Refuse to Save As over a file another running instance holds open (the native save dialog lets the user pick any existing .argo).
            if (_instanceLock.IsHeldByAnotherInstance(newFilePath))
            {
                throw new CompanyAlreadyOpenException(newFilePath);
            }

            // Merge deferred receipts before writing receipts.json (see SaveCompanyAsync).
            await EnsureReceiptsLoadedAsync();

            // Notify listeners to sync in-memory state before saving
            CompanySaving?.Invoke(this, new CompanySavingEventArgs(isBackup: false));
            var changeCount = CompanyData!.ChangeCount;

            // Determine password to use
            var passwordToUse = newPassword ?? _currentPassword;
            if (newPassword == string.Empty)
            {
                passwordToUse = null; // Remove encryption
            }

            // Sync company name with the new file name so they stay consistent
            var originalName = CompanyData!.Settings.Company.Name;
            var newName = Path.GetFileNameWithoutExtension(newFilePath);
            if (!string.IsNullOrEmpty(newName) && !IsFileNameFor(CompanyData!.Settings.Company.Name, newName))
            {
                CompanyData.Settings.Company.Name = newName;
            }

            // The new file is a company of its own, so its backups must not pass for the original's.
            var originalCreatedAt = CompanyData.Settings.CreatedAt;
            var mobileSync = CompanyData.Settings.MobileSync;
            var originalLineageId = mobileSync.LineageId;
            var originalReceive = mobileSync.ReceiveOnThisCopy;
            if (CurrentFilePath == null || !ArgoBooks.Core.Platform.PlatformServiceFactory.GetPlatformService().PathComparer
                    .Equals(Path.GetFullPath(CurrentFilePath), Path.GetFullPath(newFilePath)))
            {
                CompanyData.Settings.CreatedAt = DateTime.UtcNow;
                // The old file keeps the old line of saves, so the phone never takes one file's revisions for the other's.
                if (originalLineageId != null)
                    mobileSync.LineageId = Guid.NewGuid().ToString("N");
                // The original file goes on booking what the phone sends, so the copy never takes an item meant for it.
                if (!string.IsNullOrEmpty(mobileSync.CompanyUid))
                    mobileSync.ReceiveOnThisCopy = false;
            }

            var moved = false;
            try
            {
                // Save data to temp directory
                var companyDir = GetCompanyDirectory(_currentTempDirectory);
                _workingFolderAheadOfFile = true;
                CountSaveForPhone(CompanyData!);
                await _fileService.SaveCompanyDataAsync(companyDir, CompanyData!, cancellationToken);

                // The file lock is let go while the new file is written, and taken again in the finally below.
                ReleaseFileLock();
                try
                {
                    await PackTempDirectoryAsync(newFilePath, passwordToUse, cancellationToken);

                    // Update current file path and password
                    CurrentFilePath = newFilePath;
                    _currentPassword = passwordToUse;
                    moved = true;
                    _workingFolderAheadOfFile = false;
                    // Move the cross-instance lock onto the Save-As target so it guards the new file.
                    _instanceLock.TryAcquire(newFilePath);
                    // A deferred rename targeted the OLD path; once the working file has moved to a new
                    // path via Save As it no longer applies, so a later normal Save must not act on it.
                    PendingRenamePath = null;
                }
                finally
                {
                    // The company's file is the new one only once it has been written, so a failed Save As locks the old one again.
                    if (CurrentFilePath != null)
                        AcquireFileLock(CurrentFilePath);
                }
            }
            catch when (!moved)
            {
                // The company stays in its old file, so it keeps the name that file has.
                CompanyData!.Settings.Company.Name = originalName;
                CompanyData.Settings.CreatedAt = originalCreatedAt;
                mobileSync.LineageId = originalLineageId;
                mobileSync.ReceiveOnThisCopy = originalReceive;
                throw;
            }

            CompanyData!.MarkAsSaved(changeCount);
            ForgetChangesWithoutUndoUpTo(changeCount);

            // Add to recent companies
            _settingsService.AddRecentCompany(newFilePath);
            await _settingsService.SaveGlobalSettingsAsync(cancellationToken);

            CompanySaved?.Invoke(this, CreateSavedEventArgs("save-as", stopwatch, newFilePath, !string.IsNullOrEmpty(passwordToUse)));
        }
        finally
        {
            _saveLock.Release();
        }
    }

    /// <summary>
    /// Closes the current company.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task CloseCompanyAsync(CancellationToken cancellationToken = default)
    {
        if (BeforeClose is { } beforeClose && IsCompanyOpen)
            await beforeClose();

        // A save still writing the file must finish before its temp directory is deleted.
        await _saveLock.WaitAsync(cancellationToken);
        try
        {
            ReleaseFileLock();
            _instanceLock.Release();

            if (_currentTempDirectory != null)
            {
                _workingDirectoryLock?.Dispose();
                _workingDirectoryLock = null;
                await _fileService.CloseCompanyAsync(_currentTempDirectory);
                _currentTempDirectory = null;
            }

            CompanyData = null;
            CurrentFilePath = null;
            _currentPassword = null;
            PendingRenamePath = null;
            _workingFolderAheadOfFile = false;
            _changedWithoutUndoIn = null;

            // Drop any in-flight receipts load so it can't merge into the next company.
            lock (_receiptsLock)
            {
                _receiptsLoadTask = null;
                _receiptsLoadTarget = null;
                _receiptsLoadDirectory = null;
                _receiptsMerged = false;
            }
        }
        finally
        {
            _saveLock.Release();
        }

        // Raise event
        CompanyClosed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Deletes the working directories left behind by copies of the app that are no longer
    /// running. Safe to call at startup; never throws.
    /// </summary>
    public static int DeleteAbandonedWorkingDirectories() => SecureTempDirectory.DeleteAbandoned();

    /// <summary>
    /// Deletes the open company's working directory as the app exits. Exiting does not close the
    /// company, so without this every run left the company unencrypted in the temp folder. A save
    /// still writing keeps its directory, and the next launch removes it.
    /// </summary>
    public void DeleteWorkingDirectoryOnExit()
    {
        if (_isDisposed || !_saveLock.Wait(0)) return;

        try
        {
            _workingDirectoryLock?.Dispose();
            _workingDirectoryLock = null;

            if (_currentTempDirectory != null && Directory.Exists(_currentTempDirectory))
                Directory.Delete(_currentTempDirectory, recursive: true);
        }
        catch
        {
            // Best effort. Whatever is left is removed at the next launch.
        }
        finally
        {
            _saveLock.Release();
        }
    }

    /// <summary>
    /// Waits until no save is running, for callers about to end the process, which would cut a
    /// save off part-way. Writes queued behind a save (see <see cref="WriteTempFilesWhenFree"/>)
    /// finish first too.
    /// </summary>
    public async Task WaitForSaveToFinishAsync()
    {
        await _saveLock.WaitAsync();
        _saveLock.Release();
    }

    /// <summary>
    /// Sets the company logo from a file path.
    /// </summary>
    /// <param name="logoPath">Path to the logo image file.</param>
    public async Task SetCompanyLogoAsync(string logoPath)
    {
        if (CompanyData == null || _currentTempDirectory == null)
            throw new InvalidOperationException("No company is currently open.");

        if (!File.Exists(logoPath))
            throw new FileNotFoundException("Logo file not found.", logoPath);

        await WriteTempFilesAsync(async () =>
        {
            // Generate a unique filename for the logo
            var extension = Path.GetExtension(logoPath);
            var logoFileName = $"logo{extension}";
            var destPath = Path.Combine(_currentTempDirectory!, logoFileName);

            // Copy the logo file to the temp directory
            await Task.Run(() => File.Copy(logoPath, destPath, overwrite: true));

            // A logo of another file type is not written over, so it is removed to keep it out of the saved file.
            foreach (var earlier in Directory.GetFiles(_currentTempDirectory!, "logo.*"))
            {
                if (string.Equals(Path.GetFileName(earlier), logoFileName, StringComparison.OrdinalIgnoreCase))
                    continue;
                try { File.Delete(earlier); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* left behind, it is no longer the logo the company names */ }
            }

            // Update settings
            CompanyData!.Settings.Company.LogoFileName = logoFileName;
            CompanyData.ChangesMade = true;

            CompanyDataChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>
    /// Removes the current company logo.
    /// </summary>
    public async Task RemoveCompanyLogoAsync()
    {
        if (CompanyData == null || _currentTempDirectory == null)
            throw new InvalidOperationException("No company is currently open.");

        if (string.IsNullOrEmpty(CompanyData.Settings.Company.LogoFileName))
            return;

        await WriteTempFilesAsync(async () =>
        {
            var logoFileName = CompanyData!.Settings.Company.LogoFileName;
            if (string.IsNullOrEmpty(logoFileName))
                return;

            var logoPath = Path.Combine(_currentTempDirectory!, logoFileName);

            // Delete the logo file if it exists
            if (File.Exists(logoPath))
            {
                await Task.Run(() => File.Delete(logoPath));
            }

            // Update settings
            CompanyData.Settings.Company.LogoFileName = null;
            CompanyData.ChangesMade = true;

            CompanyDataChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>
    /// Puts the company logo back to a state captured earlier, for undo and redo: sets
    /// LogoFileName and, when <paramref name="logoBytes"/> are given, writes them to that file.
    /// While a save is running this waits for it (see <see cref="WriteTempFilesWhenFree"/>), so
    /// <paramref name="whenWritten"/> is where the caller refreshes anything showing the logo.
    /// </summary>
    public void RestoreCompanyLogo(string? logoFileName, byte[]? logoBytes, Action? whenWritten = null)
    {
        if (CompanyData == null || _currentTempDirectory == null) return;

        WriteTempFilesWhenFree(() =>
        {
            CompanyData!.Settings.Company.LogoFileName = logoFileName;
            if (logoFileName != null && logoBytes != null)
                File.WriteAllBytes(Path.Combine(_currentTempDirectory!, logoFileName), logoBytes);
            whenWritten?.Invoke();
        });
    }

    /// <summary>
    /// Sets a customer's avatar from a source image on disk. The image is resized down
    /// to a small PNG inside the company temp directory, so it gets bundled into the
    /// encrypted .argo file on next save.
    /// </summary>
    public Task SetCustomerAvatarAsync(Customer customer, string sourceImagePath)
        => SetEntityAvatarFromPathAsync(customer, sourceImagePath, CustomerAvatarSubdirectory);

    /// <summary>
    /// Removes a customer's avatar image. Safe to call when no avatar is set.
    /// </summary>
    public Task RemoveCustomerAvatarAsync(Customer customer)
        => RemoveEntityAvatarAsync(customer);

    /// <summary>
    /// Sets a supplier's avatar from a source image on disk. Same semantics as the
    /// customer variant: image is resized to a PNG inside the company temp directory.
    /// </summary>
    public Task SetSupplierAvatarAsync(Supplier supplier, string sourceImagePath)
        => SetEntityAvatarFromPathAsync(supplier, sourceImagePath, SupplierAvatarSubdirectory);

    /// <summary>
    /// Sets a supplier's avatar from already-loaded bytes (e.g. a downloaded favicon).
    /// The bytes can be in any Skia-supported format (ICO, PNG, JPG, ...) and are
    /// re-encoded to PNG.
    /// </summary>
    public Task SetSupplierAvatarFromBytesAsync(Supplier supplier, byte[] imageBytes)
        => SetEntityAvatarFromBytesAsync(supplier, imageBytes, SupplierAvatarSubdirectory);

    /// <summary>
    /// Removes a supplier's avatar image. Safe to call when no avatar is set.
    /// </summary>
    public Task RemoveSupplierAvatarAsync(Supplier supplier)
        => RemoveEntityAvatarAsync(supplier);

    /// <summary>
    /// The file name, without ".argo", for a company called <paramref name="companyName"/>.
    /// Characters no file name can hold, such as "/", become "-". The company keeps the name as
    /// typed; only its file is named this.
    /// </summary>
    public static string ToCompanyFileName(string companyName) => SafeFileName.Create(companyName, "Company");

    /// <summary>
    /// The full file name, ".argo" included, to offer for a company called <paramref name="companyName"/>.
    /// A name ending in a dot, such as "Acme Inc.", would otherwise give "Acme Inc..argo".
    /// </summary>
    public static string ToCompanyFileNameWithExtension(string companyName) =>
        ToCompanyFileName(companyName).TrimEnd('.') + FileFormatConstants.CompanyFileExtension;

    /// <summary>
    /// Whether <paramref name="fileBaseName"/> is the file name this company is given, with or without the
    /// dot at the end of a name like "Acme Inc.", since files named both ways exist.
    /// </summary>
    private static bool IsFileNameFor(string companyName, string fileBaseName)
    {
        var expected = ToCompanyFileName(companyName);
        return fileBaseName == expected || fileBaseName == expected.TrimEnd('.');
    }

    /// <summary>
    /// Renames a customer's Id, cascading to every reference inside the open company
    /// (invoices, revenues, payments, rentals, recurring invoices, returns, bank import rules) and moving
    /// the avatar file. Throws if newId is empty, equals an existing customer's Id,
    /// or if no company is open. A no-op when newId equals the current Id.
    /// </summary>
    public void ChangeCustomerId(Customer customer, string newId)
    {
        ArgumentNullException.ThrowIfNull(customer);
        if (CompanyData == null || _currentTempDirectory == null)
            throw new InvalidOperationException("No company is currently open.");

        var trimmed = newId.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new ArgumentException("Customer ID cannot be empty.", nameof(newId));

        var oldId = customer.Id;
        if (string.Equals(oldId, trimmed, StringComparison.Ordinal))
            return;

        if (CompanyData.Customers.Any(c => !ReferenceEquals(c, customer) && c.Id == trimmed))
            throw new InvalidOperationException($"Another customer already uses ID '{trimmed}'.");

        // Cascade FK references
        foreach (var inv in CompanyData.Invoices)
            if (inv.CustomerId == oldId) inv.CustomerId = trimmed;
        foreach (var quote in CompanyData.Quotes)
            if (quote.CustomerId == oldId) quote.CustomerId = trimmed;
        foreach (var rev in CompanyData.Revenues)
            if (rev.CustomerId == oldId) rev.CustomerId = trimmed;
        foreach (var pay in CompanyData.Payments)
            if (pay.CustomerId == oldId) pay.CustomerId = trimmed;
        foreach (var rent in CompanyData.Rentals)
            if (rent.CustomerId == oldId) rent.CustomerId = trimmed;
        foreach (var ri in CompanyData.RecurringInvoices)
        {
            if (ri.CustomerId == oldId) ri.CustomerId = trimmed;
            // The embedded template is what each generated occurrence inherits its CustomerId from, so
            // it must follow the rename too, otherwise future invoices point at the old, gone Id.
            if (ri.Template != null && ri.Template.CustomerId == oldId) ri.Template.CustomerId = trimmed;
        }
        // Recurring transactions hold the same kind of template, for the same reason.
        foreach (var rt in CompanyData.RecurringTransactions)
            if (rt.RevenueTemplate != null && rt.RevenueTemplate.CustomerId == oldId)
                rt.RevenueTemplate.CustomerId = trimmed;
        foreach (var ret in CompanyData.Returns)
            if (ret.CustomerId == oldId) ret.CustomerId = trimmed;
        // A bank import rule names a customer when it makes revenue, and a supplier otherwise.
        foreach (var rule in CompanyData.Settings.BankCategoryRules)
            if (rule.CounterpartyId == oldId && rule.TransactionType is null or BookRecordType.Revenue)
                rule.CounterpartyId = trimmed;
        foreach (var note in CompanyData.CorrectionNotes ?? [])
            if (note.CustomerId == oldId) note.CustomerId = trimmed;
        foreach (var certificate in CompanyData.SupplierTds?.TcsCertificates ?? [])
            if (certificate.CustomerId == oldId) certificate.CustomerId = trimmed;

        TryMoveEntityAvatarOnRename(customer, trimmed, CustomerAvatarSubdirectory);

        customer.Id = trimmed;
        customer.UpdatedAt = DateTime.UtcNow;
        // Cached Id→Customer lookup is keyed on the old Id; invalidate so the next
        // GetCustomer(newId) rebuilds the dictionary.
        CompanyData.InvalidateLookupCaches();
        CompanyData.ChangesMade = true;
        CompanyDataChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Renames a supplier's Id, cascading to every reference inside the open company
    /// (products, purchase orders, returns, expenses, bank import rules).
    /// </summary>
    public void ChangeSupplierId(Supplier supplier, string newId)
    {
        ArgumentNullException.ThrowIfNull(supplier);
        if (CompanyData == null)
            throw new InvalidOperationException("No company is currently open.");

        var trimmed = newId.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new ArgumentException("Supplier ID cannot be empty.", nameof(newId));

        var oldId = supplier.Id;
        if (string.Equals(oldId, trimmed, StringComparison.Ordinal))
            return;

        if (CompanyData.Suppliers.Any(s => !ReferenceEquals(s, supplier) && s.Id == trimmed))
            throw new InvalidOperationException($"Another supplier already uses ID '{trimmed}'.");

        foreach (var prod in CompanyData.Products)
            if (prod.SupplierId == oldId) prod.SupplierId = trimmed;
        foreach (var po in CompanyData.PurchaseOrders)
            if (po.SupplierId == oldId) po.SupplierId = trimmed;
        foreach (var ret in CompanyData.Returns)
            if (ret.SupplierId == oldId) ret.SupplierId = trimmed;
        foreach (var exp in CompanyData.Expenses)
            if (exp.SupplierId == oldId) exp.SupplierId = trimmed;
        // The template each generated occurrence is cloned from, so it has to follow the
        // rename or every future expense points at a supplier that is gone.
        foreach (var rt in CompanyData.RecurringTransactions)
            if (rt.ExpenseTemplate != null && rt.ExpenseTemplate.SupplierId == oldId)
                rt.ExpenseTemplate.SupplierId = trimmed;
        foreach (var rule in CompanyData.Settings.BankCategoryRules)
            if (rule.CounterpartyId == oldId && rule.TransactionType != BookRecordType.Revenue)
                rule.CounterpartyId = trimmed;
        foreach (var amount in CompanyData.ContractorSlipAmounts)
            if (amount.SupplierId == oldId) amount.SupplierId = trimmed;
        foreach (var deposit in CompanyData.SupplierTds?.Deposits ?? [])
            if (deposit.Form141Supplier == oldId) deposit.Form141Supplier = trimmed;
        foreach (var certificate in CompanyData.SupplierTds?.Certificates ?? [])
            if (certificate.SupplierId == oldId) certificate.SupplierId = trimmed;

        TryMoveEntityAvatarOnRename(supplier, trimmed, SupplierAvatarSubdirectory);

        supplier.Id = trimmed;
        supplier.UpdatedAt = DateTime.UtcNow;
        CompanyData.InvalidateLookupCaches();
        CompanyData.ChangesMade = true;
        CompanyDataChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Renames a product's Id, cascading to every reference inside the open company
    /// (inventory items, line items on invoices/revenues/expenses, purchase orders,
    /// lost-damaged records, return items, bank import rules).
    /// </summary>
    public void ChangeProductId(Product product, string newId)
    {
        ArgumentNullException.ThrowIfNull(product);
        if (CompanyData == null)
            throw new InvalidOperationException("No company is currently open.");

        var trimmed = newId.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new ArgumentException("Product ID cannot be empty.", nameof(newId));

        var oldId = product.Id;
        if (string.Equals(oldId, trimmed, StringComparison.Ordinal))
            return;

        if (CompanyData.Products.Any(p => !ReferenceEquals(p, product) && p.Id == trimmed))
            throw new InvalidOperationException($"Another product already uses ID '{trimmed}'.");

        foreach (var item in CompanyData.Inventory)
            if (item.ProductId == oldId) item.ProductId = trimmed;
        foreach (var ld in CompanyData.LostDamaged)
            if (ld.ProductId == oldId) ld.ProductId = trimmed;

        // Line items live on the parent (Invoice / Revenue / Expense / PurchaseOrder).
        // Revenue and Expense derive from Transaction which exposes LineItems<LineItem>;
        // PurchaseOrder uses its own PurchaseOrderLineItem so the loop is inlined.
        foreach (var inv in CompanyData.Invoices)
            CascadeProductIdInLineItems(inv.LineItems, oldId, trimmed);
        foreach (var quote in CompanyData.Quotes)
            CascadeProductIdInLineItems(quote.LineItems, oldId, trimmed);
        foreach (var rev in CompanyData.Revenues)
            CascadeProductIdInLineItems(rev.LineItems, oldId, trimmed);
        foreach (var exp in CompanyData.Expenses)
            CascadeProductIdInLineItems(exp.LineItems, oldId, trimmed);
        foreach (var po in CompanyData.PurchaseOrders)
            foreach (var line in po.LineItems)
                if (line.ProductId == oldId) line.ProductId = trimmed;

        // Both kinds of recurring schedule keep a template whose line items are cloned into
        // every occurrence, so a product rename has to reach inside them as well.
        foreach (var ri in CompanyData.RecurringInvoices)
            if (ri.Template != null) CascadeProductIdInLineItems(ri.Template.LineItems, oldId, trimmed);
        foreach (var rt in CompanyData.RecurringTransactions)
        {
            if (rt.ExpenseTemplate != null) CascadeProductIdInLineItems(rt.ExpenseTemplate.LineItems, oldId, trimmed);
            if (rt.RevenueTemplate != null) CascadeProductIdInLineItems(rt.RevenueTemplate.LineItems, oldId, trimmed);
        }

        // Return items live nested inside Return.Items
        foreach (var ret in CompanyData.Returns)
        {
            foreach (var ri in ret.Items)
                if (ri.ProductId == oldId) ri.ProductId = trimmed;
        }

        foreach (var rule in CompanyData.Settings.BankCategoryRules)
            if (rule.ProductId == oldId) rule.ProductId = trimmed;

        foreach (var line in CompanyData.CorrectionNotes?.SelectMany(n => n.Lines) ?? [])
            if (line.ProductId == oldId) line.ProductId = trimmed;

        product.Id = trimmed;
        product.UpdatedAt = DateTime.UtcNow;
        CompanyData.InvalidateLookupCaches();
        CompanyData.ChangesMade = true;
        CompanyDataChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Renames a revenue's Id, cascading to every reference inside the open company: the payments
    /// and rentals that point at it, its receipt, a return of it, a pending conversion queued for
    /// it, a bank line matched to it, and any invoice or quote line it was generated from. Throws
    /// if newId is empty or another revenue already uses it. A no-op when newId equals the current Id.
    /// </summary>
    public void ChangeRevenueId(Revenue revenue, string newId)
    {
        ArgumentNullException.ThrowIfNull(revenue);
        if (CompanyData == null)
            throw new InvalidOperationException("No company is currently open.");

        var trimmed = newId.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new ArgumentException("Revenue ID cannot be empty.", nameof(newId));

        var oldId = revenue.Id;
        if (string.Equals(oldId, trimmed, StringComparison.Ordinal))
            return;

        if (CompanyData.Revenues.Any(r => !ReferenceEquals(r, revenue) && r.Id == trimmed))
            throw new InvalidOperationException($"Another sale already uses ID '{trimmed}'.");

        foreach (var pay in CompanyData.Payments)
            if (pay.RevenueId == oldId) pay.RevenueId = trimmed;
        foreach (var rent in CompanyData.Rentals)
            if (rent.RevenueId == oldId) rent.RevenueId = trimmed;

        // A line generated from this revenue carries its id, on an invoice, a quote, or either
        // kind of recurring template that clones its lines into every occurrence.
        foreach (var inv in CompanyData.Invoices)
            CascadeRevenueIdInLineItems(inv.LineItems, oldId, trimmed);
        foreach (var quote in CompanyData.Quotes)
            CascadeRevenueIdInLineItems(quote.LineItems, oldId, trimmed);
        foreach (var ri in CompanyData.RecurringInvoices)
            if (ri.Template != null) CascadeRevenueIdInLineItems(ri.Template.LineItems, oldId, trimmed);
        foreach (var rt in CompanyData.RecurringTransactions)
            if (rt.RevenueTemplate != null) CascadeRevenueIdInLineItems(rt.RevenueTemplate.LineItems, oldId, trimmed);

        // A debit note adds a sale and takes it back when it is cancelled.
        foreach (var note in CompanyData.CorrectionNotes ?? [])
            if (note.RevenueId == oldId) note.RevenueId = trimmed;

        // A filed GSTR-1 names a sale without an invoice by its id, and an invoice or note with the same id owns that line instead.
        if (!CompanyData.Invoices.Any(i => i.Id == oldId) && CompanyData.CorrectionNotes?.Any(n => n.Id == oldId) != true)
            foreach (var line in CompanyData.GstFiledReturns?.SelectMany(f => f.Lines) ?? [])
                if (line.Key == "doc:" + oldId) line.Key = "doc:" + trimmed;

        CascadeTransactionId(oldId, trimmed, "Revenue", BookRecordType.Revenue);

        revenue.Id = trimmed;
        revenue.UpdatedAt = DateTime.UtcNow;
        CompanyData.InvalidateLookupCaches();
        CompanyData.ChangesMade = true;
        CompanyDataChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Renames an expense's Id, cascading to every reference inside the open company: the pay run
    /// that booked it, its receipt, a return of it, a pending conversion queued for it, a bank
    /// line matched to it and the trips it paid back. Throws if newId is empty or another expense already uses it.
    /// </summary>
    public void ChangeExpenseId(Expense expense, string newId)
    {
        ArgumentNullException.ThrowIfNull(expense);
        if (CompanyData == null)
            throw new InvalidOperationException("No company is currently open.");

        var trimmed = newId.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new ArgumentException("Expense ID cannot be empty.", nameof(newId));

        var oldId = expense.Id;
        if (string.Equals(oldId, trimmed, StringComparison.Ordinal))
            return;

        if (CompanyData.Expenses.Any(e => !ReferenceEquals(e, expense) && e.Id == trimmed))
            throw new InvalidOperationException($"Another expense already uses ID '{trimmed}'.");

        // The wage expense is recorded per employee line, which is what a void reverses.
        foreach (var run in CompanyData.PayRuns)
        {
            foreach (var line in run.Lines)
                if (line.ExpenseId == oldId) line.ExpenseId = trimmed;
            if (run.CraRemittanceExpenseId == oldId) run.CraRemittanceExpenseId = trimmed;
            if (run.QuebecRemittanceExpenseId == oldId) run.QuebecRemittanceExpenseId = trimmed;
            foreach (var agency in run.IndiaRemittanceExpenseIds?.Where(p => p.Value == oldId).Select(p => p.Key).ToList() ?? [])
                run.IndiaRemittanceExpenseIds![agency] = trimmed;
            if (run.UsRemittanceExpenseIds is { } usRemittances)
                foreach (var agency in usRemittances.Where(p => p.Value == oldId).Select(p => p.Key).ToList())
                    usRemittances[agency] = trimmed;
            foreach (var agency in run.ZaRemittanceExpenseIds?.Where(p => p.Value == oldId).Select(p => p.Key).ToList() ?? [])
                run.ZaRemittanceExpenseIds![agency] = trimmed;
            foreach (var agency in run.SgRemittanceExpenseIds?.Where(p => p.Value == oldId).Select(p => p.Key).ToList() ?? [])
                run.SgRemittanceExpenseIds![agency] = trimmed;
            foreach (var agency in run.IeRemittanceExpenseIds?.Where(p => p.Value == oldId).Select(p => p.Key).ToList() ?? [])
                run.IeRemittanceExpenseIds![agency] = trimmed;
        }

        foreach (var payment in CompanyData.IndiaPayrollFilings?.Payments ?? [])
            if (payment.ExpenseId == oldId) payment.ExpenseId = trimmed;
        foreach (var challan in CompanyData.IndiaPayrollFilings?.SalaryTdsChallans ?? [])
            if (challan.ExpenseId == oldId) challan.ExpenseId = trimmed;

        // Taking a late CMP-08 back removes the interest expense it names.
        foreach (var filed in CompanyData.GstFiledReturns ?? [])
            if (filed.InterestExpenseId == oldId) filed.InterestExpenseId = trimmed;

        // A GSTR-2B choice names the purchase it links, and a purchase left to wait is keyed by its id.
        foreach (var statement in CompanyData.Gstr2bStatements ?? [])
            statement.Choices = statement.Choices.Select(c => c with
            {
                ExpenseId = c.ExpenseId == oldId ? trimmed : c.ExpenseId,
                Key = c.Key == "exp:" + oldId ? "exp:" + trimmed : c.Key
            }).ToList();

        foreach (var payment in (CompanyData.ZaPayrollFilings?.Payments ?? []).Concat(CompanyData.SgPayrollFilings?.Payments ?? [])
                     .Concat(CompanyData.IePayrollFilings?.Payments ?? []))
        {
            if (payment.ExpenseId == oldId) payment.ExpenseId = trimmed;
            if (payment.InterestExpenseId == oldId) payment.InterestExpenseId = trimmed;
        }

        foreach (var asset in CompanyData.Assets)
            if (asset.ExpenseId == oldId) asset.ExpenseId = trimmed;

        // A purchase return names its supplier credit, while a sale's return names a refund payment.
        foreach (var ret in CompanyData.Returns)
            if (ret.ReturnType == "Expense" && ret.RefundRecordId == oldId) ret.RefundRecordId = trimmed;

        // A trip is paid back while the expense it names exists, so a missed rename would pay it twice.
        foreach (var trip in CompanyData.Trips)
            if (trip.PaidByExpenseId == oldId) trip.PaidByExpenseId = trimmed;

        // A later bill that caught up this bill's TDS names it, so the bill isn't caught up twice.
        foreach (var row in CompanyData.Expenses.SelectMany(e => e.Tds?.Rows ?? []))
            if (row.EarlierBillId == oldId) row.EarlierBillId = trimmed;

        CascadeTransactionId(oldId, trimmed, "Expense", BookRecordType.Expense);

        expense.Id = trimmed;
        expense.UpdatedAt = DateTime.UtcNow;
        CompanyData.InvalidateLookupCaches();
        CompanyData.ChangesMade = true;
        CompanyDataChanged?.Invoke(this, EventArgs.Empty);
    }

    private static void CascadeRevenueIdInLineItems(List<LineItem> lineItems, string oldId, string newId)
    {
        foreach (var li in lineItems)
            if (li.RevenueRecordId == oldId) li.RevenueRecordId = newId;
    }

    /// <summary>What an expense and a sale are both pointed at by, keyed on the id either one holds.</summary>
    private void CascadeTransactionId(string oldId, string newId, string conversionType, BookRecordType matchType)
    {
        foreach (var receipt in CompanyData!.Receipts)
            if (receipt.TransactionId == oldId) receipt.TransactionId = newId;
        foreach (var ret in CompanyData.Returns)
            if (ret.OriginalTransactionId == oldId) ret.OriginalTransactionId = newId;
        foreach (var lost in CompanyData.LostDamagedFor(oldId, isExpense: conversionType == "Expense"))
            lost.InventoryItemId = newId;
        foreach (var pending in CompanyData.PendingConversions)
            if (pending.TransactionId == oldId && pending.TransactionType == conversionType)
                pending.TransactionId = newId;

        // The stock a transaction moved is recorded as adjustments that name it in their reference
        // number, and InventoryStockService reads them back to work out what editing it should undo.
        foreach (var adjustment in CompanyData.StockAdjustments)
            if (adjustment.IsAutoGenerated && adjustment.ReferenceNumber == oldId)
                adjustment.ReferenceNumber = newId;
        foreach (var session in CompanyData.BankImportSessions)
            foreach (var line in session.Lines)
                if (line.MatchedRecordId == oldId && line.MatchedRecordType == matchType)
                    line.MatchedRecordId = newId;
    }

    private static void CascadeProductIdInLineItems(List<LineItem> lineItems, string oldId, string newId)
    {
        foreach (var li in lineItems)
            if (li.ProductId == oldId) li.ProductId = newId;
    }

    /// <summary>
    /// Gets file information from a company file without fully opening it.
    /// </summary>
    /// <param name="filePath">Path to the .argo file.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>File footer containing metadata.</returns>
    public async Task<FileFooter?> GetFileInfoAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(filePath))
            return null;

        return await _footerService.ReadFooterAsync(filePath, cancellationToken);
    }
    /// <summary>
    /// Gets the list of recent companies with their metadata.
    /// </summary>
    /// <returns>List of recent company info.</returns>
    public async Task<List<RecentCompanyInfo>> GetRecentCompaniesAsync(CancellationToken cancellationToken = default)
    {
        // Copied on the caller's thread, the one that edits the list.
        var snapshot = _settingsService.GlobalSettings.RecentCompanies.ToList();

        return await Task.Run(async () =>
        {
            var recentPaths = _settingsService.GetValidRecentCompanies(snapshot);

            // Footer reads are pure I/O on independent files opened with FileShare.Read, so we can
            // run them concurrently. Per-task try/catch preserves the previous skip-on-error behavior;
            // Task.WhenAll returns results in input order, preserving most-recent-first ordering.
            var tasks = recentPaths.Select(async path =>
            {
                try
                {
                    var footer = await GetFileInfoAsync(path, cancellationToken);
                    if (footer == null)
                        return null;

                    return new RecentCompanyInfo
                    {
                        FilePath = path,
                        CompanyName = footer.CompanyName,
                        IsEncrypted = footer.IsEncrypted,
                        ModifiedAt = footer.ModifiedAt,
                        LogoThumbnail = footer.LogoThumbnail
                    };
                }
                catch
                {
                    // File may be corrupted or inaccessible, skip it
                    return null;
                }
            });

            var results = await Task.WhenAll(tasks);
            return results.Where(r => r != null).Cast<RecentCompanyInfo>().ToList();
        }, cancellationToken);
    }

    /// <summary>
    /// Changes the password for the current company.
    /// This re-encrypts the file with the new password WITHOUT saving any pending data changes.
    /// </summary>
    /// <param name="newPassword">New password (null or empty to remove encryption).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task ChangePasswordAsync(string? newPassword, CancellationToken cancellationToken = default)
    {
        await _saveLock.WaitAsync(cancellationToken);
        try
        {
            if (!IsCompanyOpen || CurrentFilePath == null || _currentTempDirectory == null)
            {
                throw new InvalidOperationException("No company is currently open.");
            }

            // Determine password to use
            var passwordToUse = string.IsNullOrEmpty(newPassword) ? null : newPassword;

            // Re-encrypt what is saved, not the working folder. That already holds changes the user hasn't saved, such as a deleted logo, which quitting without saving could then not undo.
            var filePath = CurrentFilePath;
            var currentPassword = _currentPassword;
            var savedCopy = await Task.Run(
                () => _fileService.OpenCompanyAsync(filePath, currentPassword, cancellationToken), cancellationToken);
            try
            {
                // Release file lock before saving (save uses exclusive access), then re-acquire
                ReleaseFileLock();
                try
                {
                    await Task.Run(
                        () => _fileService.SaveCompanyAsync(filePath, savedCopy, passwordToUse, cancellationToken), cancellationToken);
                }
                finally
                {
                    AcquireFileLock(filePath);
                }
            }
            finally
            {
                await Task.Run(() => _fileService.CloseCompanyAsync(savedCopy));
            }

            _currentPassword = passwordToUse;

            // Deliberately leaves unsaved changes in memory, the saved state alone, and raises no CompanySaved event, because no data was written.
        }
        finally
        {
            _saveLock.Release();
        }
    }

    /// <summary>
    /// Rewrites a backup copy under a new password, keeping its date, so a password change also
    /// covers the copies taken before it. Returns false when the copy does not open with the old password.
    /// </summary>
    public async Task<bool> ReencryptBackupAsync(
        string backupPath,
        string? oldPassword,
        string? newPassword,
        CancellationToken cancellationToken = default)
    {
        var footer = await _footerService.ReadFooterAsync(backupPath, cancellationToken);
        if (footer == null || (footer.IsEncrypted && string.IsNullOrEmpty(oldPassword)))
            return false;

        var takenAt = File.GetLastWriteTimeUtc(backupPath);
        string copy;
        try
        {
            copy = await Task.Run(
                () => _fileService.OpenCompanyAsync(backupPath, footer.IsEncrypted ? oldPassword : null, cancellationToken),
                cancellationToken);
        }
        catch (CompanyPasswordException)
        {
            return false;
        }

        try
        {
            var passwordToUse = string.IsNullOrEmpty(newPassword) ? null : newPassword;
            await Task.Run(
                () => _fileService.SaveCompanyAsync(backupPath, copy, passwordToUse, cancellationToken), cancellationToken);
        }
        finally
        {
            await Task.Run(() => _fileService.CloseCompanyAsync(copy));
        }

        // Backups are listed and pruned by this date.
        File.SetLastWriteTimeUtc(backupPath, takenAt);
        return true;
    }

    /// <summary>
    /// Exports a backup of the current company to a .argobk file.
    /// This saves the current in-memory state to a separate file without affecting
    /// the working file, file lock, or unsaved changes state.
    /// </summary>
    /// <param name="backupPath">The path for the .argobk backup file.</param>
    /// <param name="withoutSecrets">Leaves out the e-invoicing secrets, for a copy that goes to someone else.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task ExportBackupAsync(
        string backupPath,
        CancellationToken cancellationToken = default,
        bool withoutSecrets = false)
    {
        await _saveLock.WaitAsync(cancellationToken);
        try
        {
            if (!IsCompanyOpen || _currentTempDirectory == null || CompanyData == null)
            {
                throw new InvalidOperationException("No company is currently open.");
            }

            ArgumentException.ThrowIfNullOrEmpty(backupPath);

            // Merge deferred receipts before writing receipts.json (see SaveCompanyAsync).
            await EnsureReceiptsLoadedAsync();

            // Sync in-memory state before exporting (e.g., event log)
            CompanySaving?.Invoke(this, new CompanySavingEventArgs(isBackup: true));

            // Save current data to temp directory
            var companyDir = GetCompanyDirectory(_currentTempDirectory);
            var wasAhead = _workingFolderAheadOfFile;
            _workingFolderAheadOfFile = true;
            await _fileService.SaveCompanyDataAsync(companyDir, CompanyData, cancellationToken);
            _workingFolderAheadOfFile = wasAhead || HasUnsavedChanges;

            if (withoutSecrets && EInvoiceCredentialStore.HasAny(CompanyData))
            {
                await PackWithoutSecretsAsync(backupPath, companyDir, cancellationToken);
            }
            else
            {
                // Export the entire temp directory as-is (includes receipts/).
                await PackTempDirectoryAsync(backupPath, _currentPassword, cancellationToken);
            }

            // Deliberately leaves the current file path, the file lock, the saved state and the recent list alone, because a backup is a separate file.
        }
        finally
        {
            _saveLock.Release();
        }
    }

    /// <summary>
    /// Writes the whole company to its file after a background sync added records, without the full save
    /// workflow (no CompanySaving/CompanySaved events, no MarkAsSaved). It writes nothing while the user has
    /// unsaved edits, since those would be committed along with the sync.
    /// </summary>
    /// <returns>
    /// Whether <paramref name="companyData"/> was written to its file. False when it is no longer the
    /// open company, no company file is open, or the user has unsaved edits, in which case nothing was saved.
    /// </returns>
    public async Task<bool> SavePaymentSyncAsync(CompanyData companyData, CancellationToken cancellationToken = default) =>
        await SavePhoneBookingAsync(companyData, null, () => true, cancellationToken) == true;

    /// <summary>
    /// Runs <paramref name="book"/> and writes what it added in one step under the save lock, so neither a Save As nor
    /// the user's own save can come between booking phone items and writing them to the file that receives them.
    /// </summary>
    /// <param name="receivingPath">The file that receives phone items; nothing is booked once the company is in another file or stops receiving. Null skips that check.</param>
    /// <param name="book">Books the items and returns whether it changed the company.</param>
    /// <returns>Null when <paramref name="book"/> never ran, otherwise whether the company was written to its file.</returns>
    public async Task<bool?> SavePhoneBookingAsync(CompanyData companyData, string? receivingPath, Func<bool> book,
        CancellationToken cancellationToken = default)
    {
        await _saveLock.WaitAsync(cancellationToken);
        try
        {
            // Opening or closing a company doesn't take the save lock, so the company the payments
            // were synced into may have gone while this waited for it.
            if (!IsCompanyOpen || CurrentFilePath == null || _currentTempDirectory == null || CompanyData == null
                || !ReferenceEquals(CompanyData, companyData))
                return null;

            // Merge deferred receipts before writing receipts.json (see SaveCompanyAsync).
            await EnsureReceiptsLoadedAsync();
            if (!ReferenceEquals(CompanyData, companyData) || CurrentFilePath == null || _currentTempDirectory == null)
                return null;

            // Checked again here as well as by the caller, because the user can make an edit while this waits for the lock and the receipts.
            if (HasUnsavedChanges)
                return null;

            if (receivingPath != null && (!companyData.Settings.MobileSync.ReceiveOnThisCopy
                    || !ArgoBooks.Core.Platform.PlatformServiceFactory.GetPlatformService().PathComparer
                        .Equals(Path.GetFullPath(CurrentFilePath), Path.GetFullPath(receivingPath))))
                return null;

            if (!book())
                return false;

            var companyDir = GetCompanyDirectory(_currentTempDirectory);
            _workingFolderAheadOfFile = true;
            CountSaveForPhone(CompanyData);
            await _fileService.SaveCompanyDataAsync(companyDir, CompanyData, cancellationToken);

            // Repackage the .argo file so changes persist across restarts
            ReleaseFileLock();
            try
            {
                await PackTempDirectoryAsync(CurrentFilePath, _currentPassword, cancellationToken);
            }
            finally
            {
                AcquireFileLock(CurrentFilePath);
            }
            _workingFolderAheadOfFile = false;

            return true;
        }
        finally
        {
            _saveLock.Release();
        }
    }

    /// <summary>Counts a save of a company set up for the phone, so the phone and the desktop can tell an older copy of the file from the newest one.</summary>
    private static void CountSaveForPhone(CompanyData data)
    {
        // A company with sync turned off still counts its saves, so turning sync back on can't make an older copy look current.
        var mobileSync = data.Settings.MobileSync;
        if (!string.IsNullOrEmpty(mobileSync.CompanyUid))
            mobileSync.SyncRevision++;
    }

    /// <summary>Keeps how far the Stripe, API, Shopify, Steam, Square and Qonto imports have got as the file has it, because that progress belongs with the imported records, which a settings-only save leaves out.</summary>
    private static void KeepImportProgressAsSaved(Models.Integrations.IntegrationsSettings toWrite, Models.Integrations.IntegrationsSettings saved)
    {
        // Disconnecting starts the import over, and that is saved at once.
        if (toWrite.Stripe.Connected)
            KeepStripeProgressAsSaved(toWrite.Stripe, saved.Stripe);
        toWrite.Stripe.ImportedPayouts = saved.Stripe.ImportedPayouts;
        toWrite.ArgoApi.LastSyncTime = saved.ArgoApi.LastSyncTime;
        toWrite.ArgoApi.ImportedBatches = saved.ArgoApi.ImportedBatches;
        toWrite.ArgoApi.UnreleasedBatches = saved.ArgoApi.UnreleasedBatches;
        // Disconnecting saves the claimed batches cleared, while a batch an undo still owes waits for a reconnect to the same store.
        if (toWrite.Shopify.Connected)
        {
            toWrite.Shopify.LastSyncTime = saved.Shopify.LastSyncTime;
            toWrite.Shopify.ImportedBatches = saved.Shopify.ImportedBatches;
        }
        toWrite.Shopify.UnreleasedBatches = saved.Shopify.UnreleasedBatches;
        toWrite.Shopify.ImportedPayouts = saved.Shopify.ImportedPayouts;
        if (toWrite.Steam.Connected)
        {
            toWrite.Steam.Highwatermark = saved.Steam.Highwatermark;
            toWrite.Steam.LastSyncTime = saved.Steam.LastSyncTime;
        }
        if (toWrite.SquareIfUsed is { } square)
        {
            var savedSquare = saved.SquareIfUsed ?? new();
            if (square.Connected)
                square.LastSyncTime = savedSquare.LastSyncTime;
            square.ImportedDays = savedSquare.ImportedDays;
            square.ImportedPayouts = savedSquare.ImportedPayouts;
        }
        if (toWrite.QontoIfUsed is { } qonto)
            KeepBankFeedProgressAsSaved(qonto, saved.QontoIfUsed ?? new());
    }

    /// <summary>Keeps the time each connected bank account was last read as the file has it, because the lines that read brought in wait for the full save.</summary>
    private static void KeepBankFeedProgressAsSaved(Models.Integrations.BankFeedSettings toWrite, Models.Integrations.BankFeedSettings saved)
    {
        toWrite.LastSyncTime = saved.LastSyncTime;
        foreach (var account in toWrite.Accounts)
            account.LastSyncTime = saved.Accounts.FirstOrDefault(a => a.Id == account.Id)?.LastSyncTime;
    }

    /// <summary>Keeps the details Edit Company changes as the file has them, because that edit can be undone and waits for the full save like a record.</summary>
    private static void KeepCompanyDetailsAsSaved(CompanySettings toWrite, CompanySettings saved)
    {
        // The owner email is left as it is now, because confirming a new one saves it on its own.
        var company = toWrite.Company;
        company.Name = saved.Company.Name;
        company.BusinessType = saved.Company.BusinessType;
        company.FinancialYearStartMonth = saved.Company.FinancialYearStartMonth;
        company.FinancialYearStartDay = saved.Company.FinancialYearStartDay;
        company.Industry = saved.Company.Industry;
        company.Phone = saved.Company.Phone;
        company.Country = saved.Company.Country;
        company.City = saved.Company.City;
        company.Address = saved.Company.Address;
        company.ProvinceState = saved.Company.ProvinceState;
        company.LogoFileName = saved.Company.LogoFileName;
        company.SalesTaxRegistrations = saved.Company.SalesTaxRegistrations;
        company.UsPayroll = saved.Company.UsPayroll;
        company.Ein = saved.Company.Ein;
        company.Abn = saved.Company.Abn;
        company.PayrollAccountNumber = saved.Company.PayrollAccountNumber;
        company.PayrollContactName = saved.Company.PayrollContactName;
        company.PayrollContactPhone = saved.Company.PayrollContactPhone;
        company.PayrollContactEmail = saved.Company.PayrollContactEmail;
        company.QuebecIdentificationNumber = saved.Company.QuebecIdentificationNumber;
        company.RemitterType = saved.Company.RemitterType;
        toWrite.OpeningBalance = saved.OpeningBalance;
    }

    private static void KeepStripeProgressAsSaved(Models.Integrations.StripeIntegrationSettings toWrite, Models.Integrations.StripeIntegrationSettings saved)
    {
        toWrite.LastSyncCursor = saved.LastSyncCursor;
        toWrite.LastRefundCursor = saved.LastRefundCursor;
        toWrite.PendingChargeIds = saved.PendingChargeIds;
        toWrite.LastSyncTime = saved.LastSyncTime;
    }

    /// <summary>
    /// Persists ONLY appSettings.json, used when a single setting (e.g. owner
    /// email) changes and we don't want to flush other in-memory edits to disk.
    /// Writes the latest <see cref="CompanyData.Settings"/> to the temp dir
    /// and re-zips the .argo. The other 29 domain JSON files in the temp dir
    /// are left untouched (they still hold whatever was last saved). Does NOT
    /// call <c>MarkAsSaved</c> so an outstanding ChangesMade flag for OTHER
    /// edits is preserved.
    /// </summary>
    /// <returns>True when the settings reached the file; false when no company is open or the working folder holds unsaved records that packing it would put in the file.</returns>
    public async Task<bool> SaveSettingsOnlyAsync(CancellationToken cancellationToken = default)
    {
        await _saveLock.WaitAsync(cancellationToken);
        try
        {
            if (!IsCompanyOpen || CurrentFilePath == null || _currentTempDirectory == null || CompanyData == null
                || _workingFolderAheadOfFile)
                return false;

            var companyDir = GetCompanyDirectory(_currentTempDirectory);

            // These markers record work done on the other files: the open-time repairs and the forecast backtest.
            var onDisk = await _fileService.ReadJsonAsync<CompanySettings>(companyDir, "appSettings.json", cancellationToken);
            var settings = JsonSerializer.Deserialize<CompanySettings>(
                JsonSerializer.Serialize(CompanyData.Settings, FileService.JsonOptions),
                FileService.JsonOptions)!;
            settings.InvoiceTotalsHealedVersion = onDisk?.InvoiceTotalsHealedVersion;
            settings.RevenuePaymentsMigratedVersion = onDisk?.RevenuePaymentsMigratedVersion;
            settings.CostOfGoodsStartedVersion = onDisk?.CostOfGoodsStartedVersion;
            settings.ImportedRefundsRecordedVersion = onDisk?.ImportedRefundsRecordedVersion;
            settings.RecurringSourcesLinkedVersion = onDisk?.RecurringSourcesLinkedVersion;
            settings.TaxCodesHealedVersion = onDisk?.TaxCodesHealedVersion;
            settings.BacktestVersion = onDisk?.BacktestVersion;
            settings.LastBacktestedMonth = onDisk?.LastBacktestedMonth;

            if (onDisk != null)
            {
                KeepImportProgressAsSaved(settings.Integrations, onDisk.Integrations);
                KeepCompanyDetailsAsSaved(settings, onDisk);
                // Tag colours are chosen in a customer edit, which can be undone, so they wait for the full save with that customer.
                settings.CustomerTagColors = onDisk.CustomerTagColors;
            }

            if (onDisk == null)
            {
                // The working copy has lost its files, so packing it would replace the company with one holding only settings.
                await EnsureReceiptsLoadedAsync();
                if (CompanyData == null || CurrentFilePath == null || _currentTempDirectory == null)
                    return false;
                _workingFolderAheadOfFile = true;
                await _fileService.SaveCompanyDataAsync(companyDir, CompanyData, cancellationToken);
            }
            else
            {
                await _fileService.WriteJsonAsync(companyDir, "appSettings.json", settings, cancellationToken);
            }

            ReleaseFileLock();
            try
            {
                await PackTempDirectoryAsync(CurrentFilePath, _currentPassword, cancellationToken);
            }
            finally
            {
                AcquireFileLock(CurrentFilePath);
            }
            _workingFolderAheadOfFile = false;

            return true;
        }
        finally
        {
            _saveLock.Release();
        }
    }

    /// <summary>
    /// Writes the settings to the file now, or, when they can't be written on their own yet,
    /// marks the company changed so the next save writes them.
    /// </summary>
    /// <returns>True when the settings reached the file.</returns>
    public async Task<bool> SaveSettingsNowOrLaterAsync(CancellationToken cancellationToken = default)
    {
        var saved = await SaveSettingsOnlyAsync(cancellationToken);
        if (!saved)
            MarkChangedWithoutUndo();
        return saved;
    }

    /// <summary>
    /// Marks the company changed by an edit that has no undo entry, so closing still asks to save
    /// it after the user undoes everything else.
    /// </summary>
    public void MarkChangedWithoutUndo()
    {
        if (CompanyData == null)
            return;

        MarkAsChanged();
        _changedWithoutUndoIn = CompanyData;
        _changedWithoutUndoAt = CompanyData.ChangeCount;
    }

    // A save writes every edit made up to the count it read, so a change made while it was writing is still unsaved.
    private void ForgetChangesWithoutUndoUpTo(long changeCount)
    {
        if (_changedWithoutUndoAt <= changeCount)
            _changedWithoutUndoIn = null;
    }

    /// <summary>
    /// Marks the company data as changed.
    /// </summary>
    public void MarkAsChanged()
    {
        if (CompanyData != null)
        {
            CompanyData.ChangesMade = true;
            CompanyDataChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Notifies listeners that company data has been updated without marking as modified.
    /// Used for in-memory transformations like sample data time-shifting.
    /// </summary>
    public void NotifyDataChanged()
    {
        CompanyDataChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Opens the containing folder for the current company file.
    /// </summary>
    public void ShowInFolder()
    {
        if (string.IsNullOrEmpty(CurrentFilePath))
            return;

        try
        {
            Platform.FileManager.ShowFile(CurrentFilePath);
        }
        catch
        {
            // Ignore errors opening folder
        }
    }

    /// <summary>
    /// Packs the open company's temp directory into <paramref name="filePath"/>: archive, compress,
    /// encrypt and write. That takes seconds for a large or encrypted company, so it runs on the
    /// thread pool. It reads only the temp directory, which the caller keeps still by holding
    /// <see cref="_saveLock"/>.
    /// </summary>
    private Task PackTempDirectoryAsync(string filePath, string? password, CancellationToken cancellationToken)
    {
        var tempDirectory = _currentTempDirectory!;
        return Task.Run(
            () => _fileService.SaveCompanyAsync(filePath, tempDirectory, password, cancellationToken), cancellationToken);
    }

    /// <summary>Packs the working directory with the e-invoicing secrets cleared from its settings, then puts them back.</summary>
    private async Task PackWithoutSecretsAsync(string filePath, string companyDir, CancellationToken cancellationToken)
    {
        var settingsPath = Path.Combine(companyDir, "appSettings.json");
        var original = await File.ReadAllTextAsync(settingsPath, cancellationToken);
        await File.WriteAllTextAsync(settingsPath, EInvoiceCredentialStore.StripAll(original), cancellationToken);
        try
        {
            await PackTempDirectoryAsync(filePath, _currentPassword, cancellationToken);
        }
        finally
        {
            await File.WriteAllTextAsync(settingsPath, original, CancellationToken.None);
        }
    }

    private string GetCompanyDirectory(string tempDirectory)
    {
        // A disk cleaner or antivirus can delete the working directory while the company is open.
        if (!Directory.Exists(tempDirectory))
        {
            var rebuilt = Path.Combine(
                tempDirectory,
                ToCompanyFileName(CompanyData?.Settings.Company.Name ?? string.Empty));
            Directory.CreateDirectory(rebuilt);
            // Receipts and avatars that were in it are gone, and the next save writes the company without them, so this is worth seeing on the dashboard.
            _errorLogger?.LogWarning(
                "The open company's working directory was gone and has been rebuilt",
                "CompanyManager", ErrorCategory.FileSystem, "WorkingDirectoryRebuilt");
            return rebuilt;
        }

        var subdirs = Directory.GetDirectories(tempDirectory);
        if (subdirs.Length == 0) return tempDirectory;
        if (subdirs.Length == 1) return subdirs[0];

        // Multiple subdirectories: pick the one that contains company data files
        // (exclude known non-company directories like "receipts")
        var companyDir = subdirs.FirstOrDefault(d =>
            File.Exists(Path.Combine(d, "appSettings.json")) ||
            File.Exists(Path.Combine(d, "revenues.json")) ||
            File.Exists(Path.Combine(d, "expenses.json")));

        return companyDir ?? subdirs[0];
    }

    public void Dispose()
    {
        if (_isDisposed) return;

        ReleaseFileLock();
        _instanceLock.Dispose();
        _saveLock.Dispose();
        _currentPassword = null;

        _workingDirectoryLock?.Dispose();
        _workingDirectoryLock = null;

        // Clean up temp directory
        if (_currentTempDirectory != null && Directory.Exists(_currentTempDirectory))
        {
            try
            {
                Directory.Delete(_currentTempDirectory, recursive: true);
            }
            catch
            {
                // Best effort cleanup
            }
        }

        _isDisposed = true;
    }

    /// <summary>
    /// Acquires a read lock on the company file to prevent deletion while open.
    /// </summary>
    private void AcquireFileLock(string filePath)
    {
        ReleaseFileLock();
        try
        {
            _fileLock = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        }
        catch (Exception ex)
        {
            _errorLogger?.LogWarning($"Could not acquire file lock on {filePath}: {ex.Message}", "FileLock");
        }
    }

    /// <summary>
    /// Releases the file lock on the company file.
    /// </summary>
    private void ReleaseFileLock()
    {
        if (_fileLock != null)
        {
            _fileLock.Dispose();
            _fileLock = null;
        }
    }
}

/// <summary>Event args for a save that renamed the company's file.</summary>
public class CompanyRenamedEventArgs(string oldFilePath, string newFilePath) : EventArgs
{
    public string OldFilePath { get; } = oldFilePath;
    public string NewFilePath { get; } = newFilePath;
}

/// <summary>
/// Event args for the moment before a save. <see cref="IsBackup"/> is set when the company is
/// copied to a backup, which leaves its own file and its unsaved state alone.
/// </summary>
public class CompanySavingEventArgs(bool isBackup) : EventArgs
{
    public bool IsBackup { get; } = isBackup;
}

/// <summary>
/// Event args for company opened event.
/// </summary>
public class CompanyOpenedEventArgs(string companyName, string filePath, bool isEncrypted) : EventArgs
{
    public string CompanyName { get; } = companyName;
    public string FilePath { get; } = filePath;
    public bool IsEncrypted { get; } = isEncrypted;
}

/// <summary>
/// Event args for a completed save. <see cref="Kind"/> says what prompted it, such as "manual".
/// </summary>
public class CompanySavedEventArgs(string kind, long elapsedMs, long fileSizeBytes, bool isEncrypted) : EventArgs
{
    public string Kind { get; } = kind;
    public long ElapsedMs { get; } = elapsedMs;
    public long FileSizeBytes { get; } = fileSizeBytes;
    public bool IsEncrypted { get; } = isEncrypted;
}

/// <summary>
/// Event args for password required event.
/// </summary>
public class PasswordRequiredEventArgs : EventArgs
{
    public string? Password { get; set; }
    public bool IsCancelled { get; set; }
}

/// <summary>
/// Information about a recent company.
/// </summary>
public class RecentCompanyInfo
{
    public string FilePath { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
    public bool IsEncrypted { get; set; }
    public DateTime ModifiedAt { get; set; }
    public string? LogoThumbnail { get; set; }

    /// <summary>When the file was last saved, on this computer's clock. The file stores it in UTC.</summary>
    public DateTime LastSavedLocal => DateTime.SpecifyKind(ModifiedAt, DateTimeKind.Utc).ToLocalTime();
}
