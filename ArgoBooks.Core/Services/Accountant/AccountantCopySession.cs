using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Tracking;

namespace ArgoBooks.Core.Services.Accountant;

/// <summary>The accountant's changes so far: each step, counted by kind, and any left out because a copy does not allow them.</summary>
public sealed record CopyChanges(IReadOnlyList<ChangeStep> Steps, IReadOnlyList<ChangeCount> Counts, IReadOnlyList<NotAllowedStep> LeftOut)
{
    public int Total => Steps.Count;
}

/// <summary>The accountant's side of an open accountant's copy: what may change, the changes so far, notes on them, and sending them back.</summary>
public sealed class AccountantCopySession
{
    private readonly CompanyManager _manager;
    private readonly CompanyData _data;

    private AccountantCopySession(CompanyManager manager, CompanyData data)
    {
        _manager = manager;
        _data = data;
    }

    /// <summary>A session for the company open in <paramref name="manager"/>, or null when it is not an accountant's copy.</summary>
    public static AccountantCopySession? Start(CompanyManager manager) =>
        // A copy is only ever saved with its password, so one opened without it cannot keep the accountant's work.
        manager.CompanyData is { } data && AccountantLock.IsCopy(data) && manager.GetCurrentPassword() is { Length: > 0 }
            ? new AccountantCopySession(manager, data)
            : null;

    /// <summary>Where the copy came from.</summary>
    public CopyManifest Copy => _data.Settings.AccountantBooks!.Copy!;

    public DateTime DividingDate => Copy.DividingDate.Date;

    private CopyWork Work => _data.Settings.AccountantBooks!.Work ??= new CopyWork();

    /// <summary>Whether the changes went back, which leaves the copy read only.</summary>
    public bool IsSentBack => Work.SentBackAt != null;

    public DateTime? SentBackAt => Work.SentBackAt;

    /// <summary>Whether the copy is still the one this session started on, since a session ends when another company opens.</summary>
    public bool IsCurrent => ReferenceEquals(_manager.CompanyData, _data);

    /// <summary>Why a step would be refused in this copy, or <see cref="CopyViolation.None"/>; the copy's guard asks this of every edit.</summary>
    public CopyViolation Check(string collection, StepKind kind, JsonObject? before, JsonObject? after)
    {
        if (IsSentBack)
            return CopyViolation.SentBack;
        return BookCollections.Find(collection) is { } book
            ? CopyRules.Check(book, kind, before, after, DividingDate)
            : CopyViolation.LeftAsClientHasIt;
    }

    /// <summary>Whether a record opens for editing in this copy, so a window can show it read only with a lock beside its date.</summary>
    public bool MayChange(string collection, object record) =>
        !IsSentBack && BookCollections.Find(collection) is { } book
        && (book.Policy is CopyPolicy.Shared or CopyPolicy.Company
            || (JsonSerializer.SerializeToNode(record, book.ElementType, BooksSnapshot.Options) is JsonObject json && CopyRules.MayChange(book, json, DividingDate)));

    /// <summary>The accountant's note on a record, keyed collection/key as <see cref="ChangeStep.RecordKey"/> gives it.</summary>
    public string? NoteFor(string recordKey) => Work.Notes.GetValueOrDefault(recordKey);

    /// <summary>Keeps a note on a record for the client; an empty note removes it.</summary>
    public void SetNote(string recordKey, string? note)
    {
        if (string.IsNullOrWhiteSpace(note))
            Work.Notes.Remove(recordKey);
        else
            Work.Notes[recordKey] = note.Trim();
        _manager.MarkChangedWithoutUndo();
    }

    /// <summary>Every change since the client made the copy, with the accountant's notes on them.</summary>
    public async Task<CopyChanges> ChangesAsync()
    {
        await _manager.EnsureReceiptsLoadedAsync();
        var kept = new List<ChangeStep>();
        var leftOut = new List<NotAllowedStep>();
        foreach (var step in ChangeTracker.Diff(_data.AccountantBaseline ?? new CopyBaseline(), _data))
        {
            var book = BookCollections.Find(step.Collection)!;
            var before = step.Kind switch
            {
                StepKind.Added => null,
                StepKind.Removed => step.Record,
                _ => ChangesApplier.BeforeOf(step)
            };
            var violation = CopyRules.Check(book, step.Kind, before, step.Kind == StepKind.Removed ? null : step.Record, DividingDate);
            if (violation != CopyViolation.None)
            {
                leftOut.Add(new NotAllowedStep(step, violation));
                continue;
            }
            step.Note = NoteFor(step.RecordKey);
            kept.Add(step);
        }
        return new CopyChanges(kept, ChangeTracker.Count(kept), leftOut);
    }

    /// <summary>Writes the changes file to <paramref name="outputPath"/>, locked with the copy's password, then turns the copy read only and saves it.</summary>
    /// <exception cref="AccountantFileException">With <see cref="AccountantFileError.SentBack"/> when the changes went back already.</exception>
    public async Task<ChangesHeader> SendChangesBackAsync(string outputPath, AccountantIdentity accountant, string? note, CancellationToken cancellationToken = default)
    {
        if (IsSentBack)
            throw new AccountantFileException(AccountantFileError.SentBack, "The changes in this copy were sent back already.");

        var changes = await ChangesAsync();
        var steps = changes.Steps.Select(s => s.Clone()).ToList();
        PutReceiptPicturesBack(steps);
        var payload = new ChangesPayload
        {
            CopyId = Copy.CopyId,
            CompanyId = Copy.CompanyId,
            CompanyName = Copy.CompanyName,
            DividingDate = DividingDate,
            Accountant = accountant,
            AppVersion = AppInfo.VersionNumber,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            SentAt = DateTime.UtcNow,
            Steps = steps
        };
        await ChangesFile.WriteAsync(outputPath, payload, Copy.ChangesKey, cancellationToken);

        Work.SentBackAt = payload.SentAt;
        _manager.MarkChangedWithoutUndo();
        await _manager.SaveCompanyAsync(cancellationToken, "changes sent back");
        return await ChangesFile.ReadHeaderAsync(outputPath, cancellationToken);
    }

    // Steps compare a receipt's picture by its hash, so the picture itself is put back for the client's books.
    private void PutReceiptPicturesBack(List<ChangeStep> steps)
    {
        var receipts = _data.Receipts.Where(r => !string.IsNullOrEmpty(r.Id)).GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        foreach (var step in steps.Where(s => s.Collection == "receipts" && s.Kind != StepKind.Removed))
        {
            if (!receipts.TryGetValue(step.Key, out Receipt? receipt))
                continue;
            if (step.Record != null)
                step.Record["fileData"] = receipt.FileData;
            foreach (var field in step.Fields.Where(f => f.Name == "fileData"))
                field.After = receipt.FileData;
        }
    }
}
