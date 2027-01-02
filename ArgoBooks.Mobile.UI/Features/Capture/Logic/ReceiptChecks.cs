using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Capture.Logic;

public enum CaptureField { Counterparty, Date, Total, Tax, PaymentMethod, Category, Items }

/// <summary>No mark when a value reads clearly, amber Check when it may be off, red Needed when saving can't go ahead without it.</summary>
public enum FieldMark { None, Check, Needed }

public sealed record FieldNote(CaptureField Field, FieldMark Mark, string Message);

public sealed class CheckInput
{
    public decimal Total { get; init; }

    public decimal Tax { get; init; }

    public DateOnly Date { get; init; }

    public DateOnly Today { get; init; }

    /// <summary>True when the date is inside a sales tax return the computer has filed, which it won't add to.</summary>
    public bool DateInFiledReturn { get; init; }

    public ReceiptRead? Read { get; init; }

    /// <summary>Fields the user set themselves; a read mark no longer applies to them.</summary>
    public IReadOnlyCollection<CaptureField> Touched { get; init; } = [];

    public int ItemCount { get; init; }

    public decimal ItemsSum { get; init; }
}

/// <summary>The checks run on every read: how sure the AI was of each field, whether the amounts add up, and whether the date makes sense.</summary>
public static class ReceiptChecks
{
    /// <summary>Below this the supplier gets a Check mark.</summary>
    public const double NameThreshold = 0.7;

    /// <summary>Money and dates need more certainty than names before they go unmarked.</summary>
    public const double MoneyThreshold = 0.85;

    public static IReadOnlyList<FieldNote> Run(CheckInput input, Func<decimal, string> money)
    {
        var notes = new List<FieldNote>();
        var read = input.Read;
        bool Untouched(CaptureField field) => !input.Touched.Contains(field);

        if (read is not null && read.Supplier is not null && Untouched(CaptureField.Counterparty)
            && (read.SupplierConfidence ?? read.Confidence) < NameThreshold)
            notes.Add(new(CaptureField.Counterparty, FieldMark.Check, "Check the name against the receipt.".Translate()));

        if (input.DateInFiledReturn)
            notes.Add(new(CaptureField.Date, FieldMark.Needed, Strings.DateInFiledReturn));
        else if (input.Date > input.Today)
            notes.Add(new(CaptureField.Date, FieldMark.Check, "This date is in the future.".Translate()));
        else if (input.Date < input.Today.AddYears(-1))
            notes.Add(new(CaptureField.Date, FieldMark.Check, "This is more than a year ago. Check the date.".Translate()));
        else if (read is not null && Untouched(CaptureField.Date))
        {
            if (read.Date is null)
                notes.Add(new(CaptureField.Date, FieldMark.Check, "The date wasn't clear. Check it against the receipt.".Translate()));
            else if ((read.DateConfidence ?? read.Confidence) < MoneyThreshold)
                notes.Add(new(CaptureField.Date, FieldMark.Check, "Check the date against the receipt.".Translate()));
        }

        if (input.Total <= 0)
            notes.Add(new(CaptureField.Total, FieldMark.Needed, "Add the total to save.".Translate()));
        else if (read is not null && Untouched(CaptureField.Total) && Untouched(CaptureField.Tax) && !AddsUp(read, input.Total, input.Tax))
            notes.Add(new(CaptureField.Total, FieldMark.Check, "The subtotal, tax and total don't add up. Check them against the receipt.".Translate()));
        else if (read is not null && Untouched(CaptureField.Total) && (read.TotalConfidence ?? read.Confidence) < MoneyThreshold)
            notes.Add(new(CaptureField.Total, FieldMark.Check, "Check the total against the receipt.".Translate()));

        if (input.Tax >= input.Total && input.Total > 0)
            notes.Add(new(CaptureField.Tax, FieldMark.Needed, "Make the tax less than the total.".Translate()));
        else if (read is not null && input.Tax > 0 && Untouched(CaptureField.Tax) && (read.TaxConfidence ?? read.Confidence) < MoneyThreshold)
            notes.Add(new(CaptureField.Tax, FieldMark.Check, "Check the tax against the receipt.".Translate()));

        if (read is not null && input.ItemCount > 0 && Untouched(CaptureField.Items) && ItemsTarget(read, input.Total, input.Tax) is { } target
            && !Near(input.ItemsSum, target) && !Near(input.ItemsSum - (read.Discount ?? 0), target))
            notes.Add(new(CaptureField.Items, FieldMark.Check, "The items add up to {0}, not {1}.".TranslateFormat(money(input.ItemsSum), money(target))));

        return notes;
    }

    /// <summary>Subtotal plus tax and shipping comes to the total, with or without the discounts taken off, to the cent.</summary>
    public static bool AddsUp(ReceiptRead read, decimal total, decimal tax)
    {
        if (read.Subtotal is not { } subtotal || subtotal <= 0)
            return true;
        var shipping = read.Shipping ?? 0;
        var discount = read.Discount ?? 0;
        return Near(subtotal + tax + shipping, total) || Near(subtotal + tax - discount + shipping, total);
    }

    private static decimal? ItemsTarget(ReceiptRead read, decimal total, decimal tax)
    {
        if (read.Subtotal is { } subtotal && subtotal > 0)
            return subtotal;
        return total > 0 ? total - tax - (read.Shipping ?? 0) : null;
    }

    private static bool Near(decimal a, decimal b) => Math.Abs(a - b) < 0.01m;
}
