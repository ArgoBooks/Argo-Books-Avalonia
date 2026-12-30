using ArgoBooks.Mobile.UI.Features.Capture.Editor;
using ArgoBooks.Mobile.UI.Features.Capture.Logic;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.Capture;

/// <summary>The tax picked in the tax sheet: an option, plus the amount when the option is a typed one.</summary>
public sealed record TaxPick(TaxOption Option, decimal? Amount = null);

/// <summary>A changed line, or Remove to take it off.</summary>
public sealed record LineEdit(string Description, decimal Quantity, decimal UnitPrice, bool Remove = false);

public enum LeaveChoice { Stay, Keep, Discard, Save }

public enum SeveralChoice { Cancelled, One, Several }

/// <summary>The sheets the capture screens ask through, so view models stay testable without a screen.</summary>
public interface ICaptureSheets
{
    Task<Counterparty?> PickCounterpartyAsync(PhoneSnapshot? books, bool expense, Counterparty? current, string? readName);

    Task<DateOnly?> PickDateAsync(DateOnly current, DateOnly today);

    Task<CategoryChoice?> PickCategoryAsync(PhoneSnapshot? books, bool expense, CategoryChoice? current, CategoryChoice? suggested, string? suggestedNote);

    Task<string?> PickPaymentMethodAsync(IReadOnlyList<SnapChoice> choices, string? current, string title);

    /// <summary>Gives back the code of the currency chosen, or null when the sheet was closed.</summary>
    Task<string?> PickCurrencyAsync(PhoneSnapshot? books, string current, string? readCode);

    Task<TaxPick?> PickTaxAsync(IReadOnlyList<TaxOption> options, TaxOption? current, decimal total, ReceiptRead? read, CurrencyInfo currency);

    Task<decimal?> EnterAmountAsync(string title, string caption, decimal current, CurrencyInfo currency);

    Task<LineEdit?> EditLineAsync(EditorLine? line, CurrencyInfo currency);

    Task<string?> EditNotesAsync(string? current);

    Task<bool> ConfirmDiscardAsync();

    Task<LeaveChoice> AskLeaveAsync(bool canKeep);

    /// <summary>Asks whether changes to an item waiting to send are saved before leaving: Save, Discard or Stay.</summary>
    Task<LeaveChoice> AskSaveChangesAsync();

    Task<SeveralChoice> AskSeveralAsync(int pages, int? readsLeft);

    Task ShowTipsAsync();
}

/// <summary>Where the capture screens go next and what they tell the user, so tests can see the decisions.</summary>
public interface ICaptureNav
{
    void Close();

    void Open(string route);

    void Toast(string message, string? actionText = null, Action? action = null);

    void Haptic(HapticKind kind);
}

public sealed class AppCaptureNav : ICaptureNav
{
    public static AppCaptureNav Instance { get; } = new();

    public void Close()
    {
        if (MobileApp.HasRoot)
            MobileApp.Navigator.CloseModal();
    }

    public void Open(string route)
    {
        if (MobileApp.HasRoot)
            MobileApp.Navigator.Open(route);
    }

    public void Toast(string message, string? actionText = null, Action? action = null)
    {
        if (MobileApp.HasRoot)
            MobileApp.Snackbars.Show(message, actionText, action);
    }

    public void Haptic(HapticKind kind) => MobileApp.Haptic(kind);
}
