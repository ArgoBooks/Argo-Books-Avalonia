using System.Text.RegularExpressions;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Telemetry;

namespace ArgoBooks.Core.Services;

/// <summary>One kept copy of a company, as it exists on disk.</summary>
public sealed record BackupFile(string Path, DateTime TakenAtUtc, long SizeBytes);

/// <summary>
/// Keeps dated copies of a company so an earlier version can be restored. Writing the copy is
/// <see cref="CompanyManager.ExportBackupAsync"/>, which already packs the working directory and
/// encrypts with the company's own password; this decides when a copy is due, what it is called,
/// and which older ones to drop.
/// </summary>
public sealed class BackupService(IErrorLogger? errorLogger = null)
{
    /// <summary>
    /// Between the company name and the extension, so copies of one company can be picked out of a
    /// folder shared with others: <c>Acme--backup-20260930-1432.argobk</c>.
    /// </summary>
    private const string Marker = "--backup-";

    /// <summary>The date and time that follow <see cref="Marker"/> in a copy's file name.</summary>
    private static readonly Regex Stamp = new(@"^\d{8}-\d{6}$", RegexOptions.Compiled);

    /// <summary>Held while copies are written, pruned or rewritten, so a copy is never deleted while a password change is rewriting it.</summary>
    private static readonly SemaphoreSlim CopiesLock = new(1, 1);

    /// <summary>
    /// Whether enough time has passed for the chosen frequency. Measured from this company's newest
    /// copy on disk rather than from the app starting, so saving twice in a minute does not produce
    /// two, and a copy of one company does not use up another's turn.
    /// </summary>
    public bool IsDue(BackupSettings settings, string? companyFilePath, string? companyName, DateTime utcNow)
    {
        if (!settings.Enabled) return false;
        if (List(FolderFor(settings, companyFilePath), companyName).FirstOrDefault() is not { TakenAtUtc: var last })
            return true;

        return settings.Frequency switch
        {
            BackupFrequency.OnSave => true,
            BackupFrequency.Daily => utcNow - last >= TimeSpan.FromDays(1),
            BackupFrequency.Weekly => utcNow - last >= TimeSpan.FromDays(7),
            _ => true
        };
    }

    /// <summary>
    /// Where copies go when the user has not chosen a folder: beside the company file. Documents is
    /// deliberately avoided, because Windows redirects it into OneDrive on most installs, which would
    /// sync every copy and can leave them online-only. A backup that is not on the disk is not one.
    /// </summary>
    public static string DefaultFolder(string? companyFilePath)
    {
        try
        {
            var beside = string.IsNullOrEmpty(companyFilePath)
                ? null
                : Path.GetDirectoryName(companyFilePath);
            var root = string.IsNullOrEmpty(beside)
                ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                : beside;
            return Path.Combine(root, "Argo Books Backups");
        }
        catch
        {
            return string.Empty;
        }
    }

    public static string FolderFor(BackupSettings settings, string? companyFilePath) =>
        string.IsNullOrWhiteSpace(settings.Folder) ? DefaultFolder(companyFilePath) : settings.Folder;

    /// <summary>
    /// Writes a copy and drops the oldest beyond <see cref="BackupSettings.CopiesToKeep"/>. Returns
    /// the path written, or null if it could not be. Never throws: a backup that fails must not take
    /// down the close, import or save it was attached to.
    /// </summary>
    public async Task<string?> CreateAsync(
        CompanyManager companyManager,
        BackupSettings settings,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var companyName = companyManager.CurrentCompanyName;
            // An accountant's copy is not the company's own books, so it never goes in the client's backups.
            if (string.IsNullOrWhiteSpace(companyName) || !companyManager.IsCompanyOpen || Accountant.AccountantLock.IsCopy(companyManager.CompanyData))
                return null;

            var folder = FolderFor(settings, companyManager.CurrentFilePath);
            if (string.IsNullOrWhiteSpace(folder))
                return null;

            Directory.CreateDirectory(folder);

            var path = Path.Combine(
                folder,
                $"{CompanyManager.ToCompanyFileName(companyName)}{Marker}{DateTime.Now:yyyyMMdd-HHmmss}{FileFormatConstants.BackupFileExtension}");

            await CopiesLock.WaitAsync(cancellationToken);
            try
            {
                await companyManager.ExportBackupAsync(path, cancellationToken);

                // Only after the new copy exists, so a failed write never costs an older good one.
                Prune(folder, companyName, settings.CopiesToKeep);
            }
            finally
            {
                CopiesLock.Release();
            }
            return path;
        }
        catch (Exception ex)
        {
            errorLogger?.LogError(ex, ErrorCategory.FileSystem, "Could not write a backup copy");
            return null;
        }
    }

    /// <summary>
    /// Locks this company's existing copies with its new password, so they cannot be opened with
    /// the old one or none. Returns how many could not be rewritten. Never throws.
    /// </summary>
    public async Task<int> ReencryptAsync(
        CompanyManager companyManager,
        BackupSettings settings,
        string? oldPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        var skipped = 0;
        var companyCreatedAt = companyManager.CompanyData?.Settings.CreatedAt;

        await CopiesLock.WaitAsync(cancellationToken);
        try
        {
            foreach (var backup in List(FolderFor(settings, companyManager.CurrentFilePath), companyManager.CurrentCompanyName))
            {
                try
                {
                    // A copy of another company with the same name, kept in the same folder, is left under its own password.
                    if ((await companyManager.GetFileInfoAsync(backup.Path, cancellationToken))?.CompanyCreatedAt is { } copyOf
                        && copyOf != companyCreatedAt)
                        continue;

                    if (!await companyManager.ReencryptBackupAsync(backup.Path, oldPassword, newPassword, cancellationToken))
                        skipped++;
                }
                catch (Exception ex)
                {
                    skipped++;
                    errorLogger?.LogError(ex, ErrorCategory.FileSystem, "Could not lock a backup copy with the new password");
                }
            }
        }
        finally
        {
            CopiesLock.Release();
        }

        if (skipped > 0)
            errorLogger?.LogWarning($"{skipped} backup copies were left under an earlier password", "Backup");
        return skipped;
    }

    /// <summary>
    /// Renames a company's copies to follow its new name, since copies are found by the name they
    /// start with. A copy whose new name is already taken keeps its old one. Never throws.
    /// </summary>
    public void RenameCopies(BackupSettings settings, string? companyFilePath, string oldCompanyName, string newCompanyName)
    {
        var oldPrefix = CompanyManager.ToCompanyFileName(oldCompanyName) + Marker;
        var newPrefix = CompanyManager.ToCompanyFileName(newCompanyName) + Marker;
        if (string.Equals(oldPrefix, newPrefix, StringComparison.OrdinalIgnoreCase))
            return;

        foreach (var copy in List(FolderFor(settings, companyFilePath), oldCompanyName))
        {
            try
            {
                var target = Path.Combine(
                    Path.GetDirectoryName(copy.Path)!,
                    newPrefix + Path.GetFileName(copy.Path)[oldPrefix.Length..]);
                if (!File.Exists(target))
                    File.Move(copy.Path, target);
            }
            catch (Exception ex)
            {
                errorLogger?.LogWarning($"Could not rename a backup copy: {ex.Message}", "Backup");
            }
        }
    }

    /// <summary>Copies of this company in <paramref name="folder"/>, newest first.</summary>
    public IReadOnlyList<BackupFile> List(string? folder, string? companyName)
    {
        if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(companyName) || !Directory.Exists(folder))
            return [];

        try
        {
            // The whole name has to match this company's, since a company named "Acme--backup-20260930-143200" would otherwise have its copies offered as Acme's.
            var prefix = CompanyManager.ToCompanyFileName(companyName) + Marker;
            return [.. new DirectoryInfo(folder)
                .EnumerateFiles("*" + FileFormatConstants.BackupFileExtension)
                .Where(f => f.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                            && Stamp.IsMatch(Path.GetFileNameWithoutExtension(f.Name)[prefix.Length..]))
                .Select(f => new BackupFile(f.FullName, f.LastWriteTimeUtc, f.Length))
                .OrderByDescending(b => b.TakenAtUtc)];
        }
        catch (Exception ex)
        {
            errorLogger?.LogWarning($"Could not list backups in {folder}: {ex.Message}", "Backup");
            return [];
        }
    }

    /// <summary>
    /// The company a copy was taken of, from its file name. A file that was not named by
    /// <see cref="CreateAsync"/> is returned as it is.
    /// </summary>
    public static string CompanyNameOf(string backupPath)
    {
        var name = Path.GetFileNameWithoutExtension(backupPath);
        var at = name.LastIndexOf(Marker, StringComparison.OrdinalIgnoreCase);
        return at > 0 && Stamp.IsMatch(name[(at + Marker.Length)..]) ? name[..at] : name;
    }

    private void Prune(string folder, string companyName, int keep)
    {
        if (keep <= 0) return;

        foreach (var old in List(folder, companyName).Skip(keep))
        {
            try
            {
                File.Delete(old.Path);
            }
            catch (Exception ex)
            {
                errorLogger?.LogWarning($"Could not remove an old backup: {ex.Message}", "Backup");
            }
        }
    }
}
