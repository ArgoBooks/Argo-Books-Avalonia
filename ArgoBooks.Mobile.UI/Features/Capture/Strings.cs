namespace ArgoBooks.Mobile.UI.Features.Capture;

/// <summary>The words of the capture screens, in one place so the flow reads the same everywhere.</summary>
public static class Strings
{
    public const string AddExpense = "Add expense";
    public const string AddRevenue = "Add revenue";
    public const string EditExpense = "Edit expense";
    public const string EditRevenue = "Edit revenue";
    public const string ReviewReceipt = "Check receipt";
    public const string AttachReceipt = "Attach receipt";
    public const string Drafts = "Receipts to finish";
    public const string AddToBooks = "Add to books";
    public const string SaveChanges = "Save changes";
    public const string FinishLater = "Finish later";
    public const string TypeItIn = "Type it in";
    public const string ScanAgain = "Scan again";
    public const string ScanAnother = "Scan another";
    public const string TryAgain = "Try again";
    public const string ReadNow = "Read now";

    public const string Expense = "Expense";
    public const string Revenue = "Revenue";
    public const string Supplier = "Supplier";
    public const string Customer = "Customer";
    public const string Date = "Date";
    public const string Total = "Total";
    public const string TotalCaption = "Total including tax";
    public const string Tax = "Tax";
    public const string PaymentMethod = "Paid with";
    public const string ReceivedBy = "Received by";
    public const string Category = "Category";
    public const string Items = "Items";
    public const string Notes = "Notes";
    public const string NotesPlaceholder = "Anything your accountant should know";
    public const string AddSupplier = "Add supplier";
    public const string AddCustomer = "Add customer";
    public const string ChooseCategory = "Choose a category";
    public const string CategoryHelper = "Without one, it's added with no category, unless an item's name matches one of your products.";
    public const string NewCategoryHelper = "New category. Your computer adds it.";
    public const string NewCategory = "New category";
    public const string NewCategoryDetail = "New category, added on your computer";
    public const string AddCategory = "Add category";
    public const string CategoryName = "Name";
    public const string CategoryNamePlaceholder = "For example, Office supplies";
    public const string TypeCategoryName = "Type a name to add this category.";
    public const string SearchCategories = "Search categories";
    public const string NoCategoriesMatch = "No categories match.";
    public const string NoCategoriesFromComputer = "No categories match. Categories come from your computer.";
    public const string Currency = "Currency";
    public const string SearchCurrencies = "Search currencies";
    public const string NoCurrenciesMatch = "No currencies match.";
    public const string CompanyCurrencyNote = "Your company's currency";
    public const string AllCurrencies = "All currencies";

    /// <summary>Marks a field the form can't be added without.</summary>
    public const string RequiredMark = " *";
    public const string PairToAdd = "Pair this phone with your computer to add this.";
    public const string TaxOverTotal = "The tax must be less than the total.";
    public const string DateInFiledReturn = "This date is in a sales tax return that's already filed. Choose another date.";

    public static string AddNamed(string name) => $"Add \u201c{name}\u201d";

    public static string EnterToAdd(string field, bool expense) => $"Enter the {field.ToLowerInvariant()} to add this {(expense ? "expense" : "revenue")}.";
    public const string NoTax = "No tax";
    public const string OtherTaxAmount = "Other amount";
    public const string AsOnReceipt = "As on the receipt";

    public const string Ready = "Ready to add";
    public const string Check = "Check";
    public const string Needed = "Needed";

    public const string Reading = "Reading your receipt";
    public const string ReadingHint = "Usually done in a few seconds. It's saved, so you can leave.";
    public const string Saving = "Saving your receipt";
    public const string OfflineTitle = "Saved on your phone";
    public const string OfflineText = "There's no signal right now. It reads once you're back online, or you can type it in now.";
    public const string LimitTitle = "This month's free reads are used up";
    public const string LimitText = "Your photo is saved. Type in the details and it goes to your computer with the photo.";
    public const string NotAReceiptTitle = "This one is hard to read";
    public const string NotAReceiptText = "It may not be a receipt, or the picture is unclear. Scan it again, or type in the details.";
    public const string SlowTitle = "Reading is taking longer than usual";
    public const string SlowText = "Your photo is saved. Try again in a moment, or type in the details.";
    public const string UnavailableTitle = "The scanner isn't available";
    public const string UnavailableText = "This phone can't run Google's scanner. You can still import a photo or a PDF.";
    public const string ScannerProblemTitle = "The scanner didn't open";
    public const string ImportPhoto = "Import a photo or PDF";
    public const string LockedPdf = "This PDF has a password. Open it, save a copy without one, and share that.";
    public const string NothingShared = "There's nothing waiting to add.";

    public const string SmallScan = "This scan came out small. Long receipts read better in two parts.";
    public const string AddAnotherPart = "Add another part";
    public const string GstNumberNote = "To claim the GST/HST on this, the receipt needs the supplier's GST/HST number. You can ask the store for a full receipt.";
    public const string NotADuplicate = "Not a duplicate";
    public const string DiscardThisOne = "Discard this one";
    public const string Attach = "Attach";
    public const string AddAsNew = "Add as new";
    public const string Open = "Open";
    public const string AddAnyway = "Add anyway";

    public const string DiscardTitle = "Discard this receipt?";
    public const string DiscardText = "The photo is removed from this phone. This can't be undone.";
    public const string Discard = "Discard";
    public const string KeepIt = "Keep it";
    public const string LeaveTitle = "Leave without adding it?";
    public const string LeaveText = "What you typed won't be kept.";
    public const string KeepEditing = "Keep editing";

    public const string DraftsEmptyTitle = "No receipts to finish";
    public const string DraftsEmptyText = "Receipts you save for later wait here until you add them.";
    public const string ScanReceipt = "Scan a receipt";
    public const string NotReadYet = "Not read yet";
    public const string AttachTo = "Attach to";
    public const string AttachMissing = "That item isn't on this phone yet. The receipt stays here until it is.";
    public const string SeenText = "Open what you added then, or add this copy as a new item.";
    public const string PhotoIsSafe = "The photo is saved on this phone.";
    public const string TheseAre = "These files are";
    public const string SeparateHint = "Each file is read and added as its own receipt.";
    public const string PagesHint = "The files are read together as one long receipt.";
    public const string ChooseAnotherFile = "Choose another file";
    public const string Close = "Close";
    public const string ReceiptPhoto = "Receipt photo";
    public const string NotRead = "Couldn't read it";
    public const string OldestFirst = "Oldest first";

    public static string SavedOn(string day) => "Saved " + (day is "Today" or "Yesterday" ? day.ToLowerInvariant() : day);

    public const string KeptForLater = "Kept in Receipts to finish.";
    public const string DiscardedReceipt = "Receipt discarded.";

    public static string Saved(bool expense) => (expense ? "Expense" : "Revenue") + " saved. It goes to your computer next.";

    public const string Attached = "Receipt attached. It goes to your computer next.";

    public static string ThingsToCheck(int count) => count == 1 ? "1 thing to check" : $"{count} things to check";

    public static string FreeReadsLeft(int left) => left == 1 ? "1 free read left this month" : $"{left} free reads left this month";

    public static string QueuePosition(int index, int count) => $"Receipt {index} of {count}";

    public static string AddedBefore(string day) => $"You added this file on {day}.";

    public static string PossibleDuplicate(string label, string amount, string day) => $"Possible duplicate of {label}, {amount}, {day}.";

    public static string LooksLike(string amount, string? counterparty, string day) => counterparty is { Length: > 0 }
        ? $"This looks like the {amount} {counterparty} expense from {day}. Attach the receipt to it?"
        : $"This looks like the {amount} expense from {day}. Attach the receipt to it?";

    public static string ForeignCurrency(string code, string companyCode, string day) =>
        $"This is in {code}. Your computer converts it to {companyCode} at the rate for {day}.";

    public static string FromLast(IReadOnlyList<string> fields, string name, bool expense)
    {
        var list = fields.Count == 1 ? fields[0] : string.Join(", ", fields.Take(fields.Count - 1)) + " and " + fields[^1];
        return char.ToUpperInvariant(list[0]) + list[1..] + (expense ? $" as on your last {name} receipt." : $" as on your last sale to {name}.");
    }

    public static string SeveralQuestion(int pages) => $"You scanned {pages} pages";
    public static string OneReceipt(int pages) => $"One receipt, {pages} pages";
    public static string SeveralReceipts(int pages) => $"{pages} separate receipts";
}
