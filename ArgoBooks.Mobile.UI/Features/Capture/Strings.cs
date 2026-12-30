using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Capture;

/// <summary>The words of the capture screens, in one place so the flow reads the same everywhere.</summary>
public static class Strings
{
    public static string AddExpense => "Add expense".Translate();
    public static string AddRevenue => "Add revenue".Translate();
    public static string EditExpense => "Edit expense".Translate();
    public static string EditRevenue => "Edit revenue".Translate();
    public static string ReviewReceipt => "Check receipt".Translate();
    public static string AttachReceipt => "Attach receipt".Translate();
    public static string Drafts => "Receipts to finish".Translate();
    public static string AddToBooks => "Add to books".Translate();
    public static string SaveChanges => "Save changes".Translate();
    public static string FinishLater => "Finish later".Translate();
    public static string TypeItIn => "Type it in".Translate();
    public static string ScanAgain => "Scan again".Translate();
    public static string ScanAnother => "Scan another".Translate();
    public static string TryAgain => "Try again".Translate();
    public static string ReadNow => "Read now".Translate();

    public static string Expense => "Expense".Translate();
    public static string Revenue => "Revenue".Translate();
    public static string Supplier => "Supplier".Translate();
    public static string Customer => "Customer".Translate();
    public static string Date => "Date".Translate();
    public static string Total => "Total".Translate();
    public static string TotalCaption => "Total including tax".Translate();
    public static string Tax => "Tax".Translate();
    public static string PaymentMethod => "Paid with".Translate();
    public static string ReceivedBy => "Received by".Translate();
    public static string Category => "Category".Translate();
    public static string Items => "Items".Translate();
    public static string Notes => "Notes".Translate();
    public static string NotesPlaceholder => "Anything your accountant should know".Translate();
    public static string AddSupplier => "Add supplier".Translate();
    public static string AddCustomer => "Add customer".Translate();
    public static string ChooseCategory => "Choose a category".Translate();
    public static string CategoryHelper => "Without one, it's added with no category, unless an item's name matches one of your products.".Translate();
    public static string NewCategoryHelper => "New category. Your computer adds it.".Translate();
    public static string NewCategory => "New category".Translate();
    public static string NewCategoryDetail => "New category, added on your computer".Translate();
    public static string AddCategory => "Add category".Translate();
    public static string CategoryName => "Name".Translate();
    public static string CategoryNamePlaceholder => "For example, Office supplies".Translate();
    public static string TypeCategoryName => "Type a name to add this category.".Translate();
    public static string SearchCategories => "Search categories".Translate();
    public static string NoCategoriesMatch => "No categories match.".Translate();
    public static string NoCategoriesFromComputer => "No categories match. Categories come from your computer.".Translate();
    public static string Currency => "Currency".Translate();
    public static string SearchCurrencies => "Search currencies".Translate();
    public static string NoCurrenciesMatch => "No currencies match.".Translate();
    public static string CompanyCurrencyNote => "Your company's currency".Translate();
    public static string AllCurrencies => "All currencies".Translate();

    /// <summary>Marks a field the form can't be added without.</summary>
    public const string RequiredMark = " *";
    public static string PairToAdd => "Pair this phone with your computer to add this.".Translate();
    public static string TaxOverTotal => "The tax must be less than the total.".Translate();
    public static string DateInFiledReturn => "This date is in a sales tax return that's already filed. Choose another date.".Translate();

    public static string AddNamed(string name) => "Add “{0}”".TranslateFormat(name);

    public static string EnterToAdd(string field, bool expense) => expense
        ? "Enter the {0} to add this expense.".TranslateFormat(field.ToLower(PhoneLanguage.Culture))
        : "Enter the {0} to add this revenue.".TranslateFormat(field.ToLower(PhoneLanguage.Culture));
    public static string NoTax => "No tax".Translate();
    public static string OtherTaxAmount => "Other amount".Translate();
    public static string AsOnReceipt => "As on the receipt".Translate();

    public static string Ready => "Ready to add".Translate();
    public static string Check => "Check".Translate();
    public static string Needed => "Needed".Translate();

    public static string Reading => "Reading your receipt".Translate();
    public static string ReadingHint => "Usually done in a few seconds. It's saved, so you can leave.".Translate();
    public static string Saving => "Saving your receipt".Translate();
    public static string OfflineTitle => "Saved on your phone".Translate();
    public static string OfflineText => "There's no signal right now. It reads once you're back online, or you can type it in now.".Translate();
    public static string LimitTitle => "This month's free reads are used up".Translate();
    public static string LimitText => "Your photo is saved. Type in the details and it goes to your computer with the photo.".Translate();
    public static string NotAReceiptTitle => "This one is hard to read".Translate();
    public static string NotAReceiptText => "It may not be a receipt, or the picture is unclear. Scan it again, or type in the details.".Translate();
    public static string SlowTitle => "Reading is taking longer than usual".Translate();
    public static string SlowText => "Your photo is saved. Try again in a moment, or type in the details.".Translate();
    public static string UnavailableTitle => "The scanner isn't available".Translate();
    public static string UnavailableText => "This phone can't run Google's scanner. You can still import a photo or a PDF.".Translate();
    public static string ScannerProblemTitle => "The scanner didn't open".Translate();
    public static string ImportPhoto => "Import a photo or PDF".Translate();
    public static string LockedPdf => "This PDF has a password. Open it, save a copy without one, and share that.".Translate();
    public static string NothingShared => "There's nothing waiting to add.".Translate();

    public static string SmallScan => "This scan came out small. Long receipts read better in two parts.".Translate();
    public static string AddAnotherPart => "Add another part".Translate();
    public static string GstNumberNote => "To claim the GST/HST on this, the receipt needs the supplier's GST/HST number. You can ask the store for a full receipt.".Translate();
    public static string NotADuplicate => "Not a duplicate".Translate();
    public static string DiscardThisOne => "Discard this one".Translate();
    public static string Attach => "Attach".Translate();
    public static string AddAsNew => "Add as new".Translate();
    public static string Open => "Open".Translate();
    public static string AddAnyway => "Add anyway".Translate();

    public static string DiscardTitle => "Discard this receipt?".Translate();
    public static string DiscardText => "The photo is removed from this phone. This can't be undone.".Translate();
    public static string Discard => "Discard".Translate();
    public static string KeepIt => "Keep it".Translate();
    public static string LeaveTitle => "Leave without adding it?".Translate();
    public static string LeaveText => "What you typed won't be kept.".Translate();
    public static string KeepEditing => "Keep editing".Translate();
    public static string UnsavedChanges => "Unsaved changes".Translate();

    public static string DraftsEmptyTitle => "No receipts to finish".Translate();
    public static string DraftsEmptyText => "Receipts you save for later wait here until you add them.".Translate();
    public static string ScanReceipt => "Scan a receipt".Translate();
    public static string NotReadYet => "Not read yet".Translate();
    public static string AttachTo => "Attach to".Translate();
    public static string AttachMissing => "That item isn't on this phone yet. The receipt stays here until it is.".Translate();
    public static string SeenText => "Open what you added then, or add this copy as a new item.".Translate();
    public static string PhotoIsSafe => "The photo is saved on this phone.".Translate();
    public static string TheseAre => "These files are".Translate();
    public static string SeparateHint => "Each file is read and added as its own receipt.".Translate();
    public static string PagesHint => "The files are read together as one long receipt.".Translate();
    public static string ChooseAnotherFile => "Choose another file".Translate();
    public static string Close => "Close".Translate();
    public static string ReceiptPhoto => "Receipt photo".Translate();
    public static string NotRead => "Couldn't read it".Translate();
    public static string OldestFirst => "Oldest first".Translate();

    public static string SavedOn(string day) =>
        "Saved {0}".TranslateFormat(day == "Today".Translate() || day == "Yesterday".Translate() ? day.ToLower(PhoneLanguage.Culture) : day);

    public static string KeptForLater => "Kept in Receipts to finish.".Translate();
    public static string DiscardedReceipt => "Receipt discarded.".Translate();

    public static string Saved(bool expense) => expense
        ? "Expense saved. It goes to your computer next.".Translate()
        : "Revenue saved. It goes to your computer next.".Translate();

    public static string Attached => "Receipt attached. It goes to your computer next.".Translate();

    public static string ThingsToCheck(int count) => count == 1 ? "1 thing to check".Translate() : "{0} things to check".TranslateFormat(count);

    public static string FreeReadsLeft(int left) => left == 1 ? "1 free read left this month".Translate() : "{0} free reads left this month".TranslateFormat(left);

    public static string QueuePosition(int index, int count) => "Receipt {0} of {1}".TranslateFormat(index, count);

    public static string AddedBefore(string day) => "You added this file on {0}.".TranslateFormat(day);

    public static string PossibleDuplicate(string label, string amount, string day) => "Possible duplicate of {0}, {1}, {2}.".TranslateFormat(label, amount, day);

    public static string LooksLike(string amount, string? counterparty, string day) => counterparty is { Length: > 0 }
        ? "This looks like the {0} {1} expense from {2}. Attach the receipt to it?".TranslateFormat(amount, counterparty, day)
        : "This looks like the {0} expense from {1}. Attach the receipt to it?".TranslateFormat(amount, day);

    public static string ForeignCurrency(string code, string companyCode, string day) =>
        "This is in {0}. Your computer converts it to {1} at the rate for {2}.".TranslateFormat(code, companyCode, day);

    public static string FromLast(IReadOnlyList<string> fields, string name, bool expense)
    {
        var list = fields.Count == 1 ? fields[0] : "{0} and {1}".TranslateFormat(string.Join(", ", fields.Take(fields.Count - 1)), fields[^1]);
        list = char.ToUpper(list[0], PhoneLanguage.Culture) + list[1..];
        return expense ? "{0} as on your last {1} receipt.".TranslateFormat(list, name) : "{0} as on your last sale to {1}.".TranslateFormat(list, name);
    }

    public static string SeveralQuestion(int pages) => "You scanned {0} pages".TranslateFormat(pages);
    public static string OneReceipt(int pages) => "One receipt, {0} pages".TranslateFormat(pages);
    public static string SeveralReceipts(int pages) => "{0} separate receipts".TranslateFormat(pages);
}
