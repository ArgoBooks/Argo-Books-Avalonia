using System.Text.Json;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Services;

namespace ArgoBooks.ViewModels;

/// <summary>The parts of a nonprofit's records a change can touch, each put back as a whole by undo.</summary>
public enum NonprofitPart
{
    Funds,
    Grants,
    Transfers,
    Declarations,
    Claims,
    Setup
}

/// <summary>Records each change to a nonprofit's funds, grants, transfers, Gift Aid records or setup as one undo step, and tells the pages to reload.</summary>
public sealed class NonprofitChanges(Action changed)
{
    private static readonly JsonSerializerOptions Json = new();

    // The days oral declarations' confirmations went out, which undo and redo keep since the letters can't be taken back.
    private readonly Dictionary<(string DonorId, DateTime MadeOn), DateTime> _confirmations = [];

    /// <summary>Drops what was remembered about the company that is closing.</summary>
    public void Forget() => _confirmations.Clear();

    /// <summary>Remembers the day a declaration's confirmation was sent, so putting back an earlier copy of the declarations keeps it.</summary>
    public void KeepConfirmation(GiftAidDeclaration declaration)
    {
        if (declaration.ConfirmationSentOn is { } sent)
            _confirmations[(declaration.DonorId, declaration.MadeOn)] = sent;
    }

    /// <summary>Makes a change and records it, with the signature picture before and after when the change replaces it.</summary>
    public void Record(string description, NonprofitPart part, Action change, (byte[]? Before, byte[]? After)? signature = null)
    {
        if (App.CompanyManager?.CompanyData is not { } data)
            return;
        var before = Copy(part);
        change();
        var after = Copy(part);
        if (before == after && signature == null)
        {
            changed();
            return;
        }

        App.UndoRedoManager.RecordAction(new DelegateAction(description,
            () => Restore(part, before, signature?.Before, signature != null),
            () => Restore(part, after, signature?.After, signature != null)));
        App.CompanyManager?.MarkAsChanged();
        changed();
    }

    private static string Copy(NonprofitPart part)
    {
        var data = App.CompanyManager?.CompanyData;
        var books = data?.Nonprofit ?? new NonprofitBooks();
        return part switch
        {
            NonprofitPart.Funds => JsonSerializer.Serialize(books.Funds, Json),
            NonprofitPart.Grants => JsonSerializer.Serialize(books.Grants, Json),
            NonprofitPart.Transfers => JsonSerializer.Serialize(books.Transfers, Json),
            NonprofitPart.Declarations => JsonSerializer.Serialize(books.GiftAidDeclarations, Json),
            NonprofitPart.Claims => JsonSerializer.Serialize(books.GiftAidClaims, Json),
            _ => JsonSerializer.Serialize(data?.Settings.Company.Nonprofit, Json)
        };
    }

    private void Restore(NonprofitPart part, string json, byte[]? signature, bool hasSignature)
    {
        if (App.CompanyManager?.CompanyData is not { } data)
            return;
        var books = NonprofitHubViewModel.BooksOf(data);
        switch (part)
        {
            case NonprofitPart.Funds:
                books.Funds = JsonSerializer.Deserialize<List<Fund>>(json, Json) ?? [];
                break;
            case NonprofitPart.Grants:
                books.Grants = JsonSerializer.Deserialize<List<Grant>>(json, Json) ?? [];
                break;
            case NonprofitPart.Transfers:
                books.Transfers = JsonSerializer.Deserialize<List<FundTransfer>>(json, Json) ?? [];
                break;
            case NonprofitPart.Declarations:
                foreach (var current in books.GiftAidDeclarations)
                    KeepConfirmation(current);
                books.GiftAidDeclarations = JsonSerializer.Deserialize<List<GiftAidDeclaration>>(json, Json) ?? [];
                foreach (var restored in books.GiftAidDeclarations.Where(d => d.ConfirmationSentOn == null))
                    if (_confirmations.TryGetValue((restored.DonorId, restored.MadeOn), out var sent))
                        restored.ConfirmationSentOn = sent;
                break;
            case NonprofitPart.Claims:
                books.GiftAidClaims = JsonSerializer.Deserialize<List<GiftAidClaim>>(json, Json) ?? [];
                break;
            default:
                var setup = JsonSerializer.Deserialize<NonprofitSetup>(json, Json);
                // Receipts issued since can't be taken back, so the running number never goes back over them.
                if (setup != null)
                    setup.NextReceiptNumber = NonprofitIssuing.NextFree(setup, books);
                data.Settings.Company.Nonprofit = setup;
                if (hasSignature)
                    App.CompanyManager.RestoreCompanyFile(NonprofitSignature.FileName, signature);
                break;
        }
        App.CompanyManager.MarkAsChanged();
        changed();
    }
}
