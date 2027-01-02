using ArgoBooks.Mobile.UI.Localization;
using ArgoBooks.Shared.Mobile.V2;

namespace ArgoBooks.Mobile.UI.ViewModels;

/// <summary>What came of saving to the books: the saved item, or plain words to show when it did not happen.</summary>
public sealed record SaveOutcome(PendingItem? Item, string? Message)
{
    // The engine words these for people, so they are shown in the phone's language rather than replaced.
    private static string? EngineMessage(string text) => text switch
    {
        "A draft needs at least one photo." => "A draft needs at least one photo.".Translate(),
        "A receipt needs a photo or a PDF." => "A receipt needs a photo or a PDF.".Translate(),
        "Attach one PDF on its own, or photos only." => "Attach one PDF on its own, or photos only.".Translate(),
        "This item is already on its way to your computer and can't be changed." => "This item is already on its way to your computer and can't be changed.".Translate(),
        "This company is no longer paired with this phone." => "This company is no longer paired with this phone.".Translate(),
        _ => null
    };

    public bool Saved => Item is not null;

    /// <summary>True when the user cancelled, so there is nothing to show.</summary>
    public bool Cancelled => Item is null && Message is null;

    /// <summary>Runs IBooks.SaveAsync or SaveDraftAsync and turns what they throw into plain words.</summary>
    public static async Task<SaveOutcome> RunAsync(Func<Task<PendingItem>> save)
    {
        ArgumentNullException.ThrowIfNull(save);
        try
        {
            return new SaveOutcome(await save(), null);
        }
        catch (OperationCanceledException)
        {
            return new SaveOutcome(null, null);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return new SaveOutcome(null, PlainMessage(ex));
        }
    }

    /// <summary>The words for why a save did not happen, never "error", "failed", "lost" or "invalid".</summary>
    public static string PlainMessage(Exception ex)
    {
        var text = WithoutParameterName(ex);
        if (EngineMessage(text) is { } message)
            return message;
        return ex switch
        {
            IOException or UnauthorizedAccessException => "This phone couldn't save it. Check there's free space, then try again.".Translate(),
            InvalidOperationException => "This is already on its way to your computer, so it can't be changed here.".Translate(),
            _ => "This couldn't be saved as it is. Check the details, then try again.".Translate()
        };
    }

    private static string WithoutParameterName(Exception ex)
    {
        if (ex is not ArgumentException { ParamName: { } name } argument)
            return ex.Message;
        var suffix = $" (Parameter '{name}')";
        return argument.Message.EndsWith(suffix, StringComparison.Ordinal) ? argument.Message[..^suffix.Length] : argument.Message;
    }
}
