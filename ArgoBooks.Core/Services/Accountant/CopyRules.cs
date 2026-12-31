using System.Text.Json.Nodes;

namespace ArgoBooks.Core.Services.Accountant;

/// <summary>Why a change is outside what an accountant's copy allows.</summary>
public enum CopyViolation
{
    None,

    /// <summary>The record is dated after the dividing date, or the change would move it there.</summary>
    AfterDividingDate,

    /// <summary>The record is one a copy leaves as the client has it, such as a pay run, stock, or the lines of a sent invoice.</summary>
    LeftAsClientHasIt,

    /// <summary>Customers, suppliers, products, categories and the like can be added and changed in a copy but not removed.</summary>
    CannotRemove,

    /// <summary>The changes have gone back to the client, so the copy no longer changes.</summary>
    SentBack
}

/// <summary>What the accountant may change in a copy (design section 5), checked in the copy as each change is made and again on the client's side before changes are applied.</summary>
public static class CopyRules
{
    // On an invoice the customer already has, only what it is filed under can change.
    private static readonly string[] SentInvoiceFields = ["productId", "taxCodeId"];

    /// <summary>Whether a step is allowed: <paramref name="before"/> is the record before it (null for an add) and <paramref name="after"/> the record after it (null for a removal).</summary>
    public static CopyViolation Check(BookCollection collection, StepKind kind, JsonObject? before, JsonObject? after, DateTime dividingDate)
    {
        var day = dividingDate.Date;
        switch (collection.Policy)
        {
            case CopyPolicy.Company:
                return kind == StepKind.Changed ? CopyViolation.None : CopyViolation.LeftAsClientHasIt;
            case CopyPolicy.Shared:
                return kind == StepKind.Removed ? CopyViolation.CannotRemove : CopyViolation.None;
            case CopyPolicy.Free:
                return CopyViolation.None;
            case CopyPolicy.ByYear:
                return new[] { before, after }.OfType<JsonObject>().All(r => collection.YearOf(r) is not { } year || year <= day.Year)
                    ? CopyViolation.None
                    : CopyViolation.AfterDividingDate;
            case CopyPolicy.Dated:
                return Within(collection, before, after, day) ? CopyViolation.None : CopyViolation.AfterDividingDate;
            case CopyPolicy.Invoice:
                if (!Within(collection, before, after, day))
                    return CopyViolation.AfterDividingDate;
                if (IsDraftOrNone(before) && IsDraftOrNone(after))
                    return CopyViolation.None;
                return kind == StepKind.Changed && SameApartFrom(before!, after!, [.. SentInvoiceFields, .. collection.Derived])
                    ? CopyViolation.None
                    : CopyViolation.LeftAsClientHasIt;
            case CopyPolicy.Quote:
                if (!Within(collection, before, after, day))
                    return CopyViolation.AfterDividingDate;
                return IsDraftOrNone(before) && IsDraftOrNone(after) ? CopyViolation.None : CopyViolation.LeftAsClientHasIt;
            default:
                return CopyViolation.LeftAsClientHasIt;
        }
    }

    /// <summary>Whether the accountant may change or remove a record as it stands, which is what a copy's lock holds on the client's side.</summary>
    public static bool MayChange(BookCollection collection, JsonObject record, DateTime dividingDate) =>
        collection.Policy is not (CopyPolicy.ReadOnly or CopyPolicy.Company)
        && Check(collection, StepKind.Changed, record, record, dividingDate) == CopyViolation.None;

    private static bool Within(BookCollection collection, JsonObject? before, JsonObject? after, DateTime day) =>
        new[] { before, after }.OfType<JsonObject>().All(r => collection.DateOf(r) is not { } date || date <= day);

    private static bool IsDraftOrNone(JsonObject? record) =>
        record == null || BookCollection.Text(record["status"]) == "Draft";

    private static bool SameApartFrom(JsonObject before, JsonObject after, string[] fields) =>
        BooksSnapshot.Without(before, fields)!.ToJsonString() == BooksSnapshot.Without(after, fields)!.ToJsonString();
}
