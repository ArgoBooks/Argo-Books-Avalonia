using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Features.Capture.Editor;
using ArgoBooks.Mobile.UI.Features.Capture.Logic;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Shell;
using ArgoBooks.Shared.Sync.V2;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Capture.Sheets;

/// <summary>The capture flow's sheets, shown through the app's sheet host.</summary>
public sealed class CaptureSheets : ICaptureSheets
{
    public static CaptureSheets Instance { get; } = new();

    public async Task<Counterparty?> PickCounterpartyAsync(PhoneSnapshot? books, bool expense, Counterparty? current, string? readName)
    {
        var result = await MobileApp.Sheets.ShowAsync(CounterpartyList(books, expense, current, readName),
            new SheetOptions { Title = expense ? Strings.Supplier : Strings.Customer, FullHeight = true, ScrollContent = false });
        return result as Counterparty;
    }

    /// <summary>The supplier or customer picker on its own, for the renderer as well as the sheet.</summary>
    internal static PickerList CounterpartyList(PhoneSnapshot? books, bool expense, Counterparty? current, string? readName)
    {
        var all = CounterpartyMatcher.All(books, expense).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        string? Detail(Counterparty c)
        {
            if (!expense && books?.Lists.Customers.FirstOrDefault(x => x.Id == c.Id) is { CompanyName: { Length: > 0 } company } && company != c.Name)
                return company;
            return c.Defaults?.CategoryName is { Length: > 0 } category ? "Usually {0}".TranslateFormat(category) : null;
        }

        var list = new PickerList(expense ? "Search suppliers".Translate() : "Search customers".Translate(), text =>
        {
            var items = new List<PickItem>();
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var hits = all.Where(c => words.All(w => c.Name.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
            if (text.Length > 0 && hits.All(c => !string.Equals(c.Name, text, StringComparison.OrdinalIgnoreCase)))
                items.Add(new PickItem(Strings.AddNamed(text), expense ? "New supplier, added on your computer".Translate() : "New customer, added on your computer".Translate(), Icon: Icons.Add, Value: new Counterparty(null, text, null)));
            if (text.Length == 0 && current is { IsNew: true })
                items.Add(new PickItem(current.Name, readName == current.Name
                    ? expense ? "New supplier, as read on the receipt".Translate() : "New customer, as read on the receipt".Translate()
                    : expense ? "New supplier".Translate() : "New customer".Translate(), current.Name, Selected: true, Value: current));
            else if (text.Length == 0 && current is { } chosen && all.FirstOrDefault(c => c.Id == chosen.Id) is { } known)
            {
                items.Add(new PickItem(readName is not null ? "Matched on the receipt".Translate() : "Chosen".Translate(), IsHeader: true));
                items.Add(new PickItem(known.Name, Detail(known), known.Name, Selected: true, Value: known));
            }
            if (hits.Count > (text.Length == 0 && current is { IsNew: false } ? 1 : 0))
                items.Add(new PickItem(text.Length > 0 ? "Matches".Translate() : expense ? "All suppliers".Translate() : "All customers".Translate(), IsHeader: true));
            var pinned = text.Length == 0 && current is { IsNew: false } ? current.Id : null;
            items.AddRange(hits.Where(c => pinned is null || c.Id != pinned).Select(c => new PickItem(c.Name, Detail(c), c.Name, Selected: c.Id == current?.Id, Value: c)));
            return items;
        }, expense ? "No suppliers yet. Type a name to add one.".Translate() : "No customers yet. Type a name to add one.".Translate());
        list.Picked += (_, value) => MobileApp.Sheets.Close(value);
        return list;
    }

    public async Task<DateOnly?> PickDateAsync(DateOnly current, DateOnly today)
    {
        var result = await MobileApp.Sheets.ShowAsync(new DateSheet(current, today), new SheetOptions { Title = Strings.Date });
        return result is DateOnly date ? date : null;
    }

    public async Task<CategoryChoice?> PickCategoryAsync(PhoneSnapshot? books, bool expense, CategoryChoice? current, CategoryChoice? suggested, string? suggestedNote)
    {
        var result = await MobileApp.Sheets.ShowAsync(CategoryList(books, expense, current, suggested, suggestedNote),
            new SheetOptions { Title = Strings.Category, FullHeight = true, ScrollContent = false });
        if (result is NewCategoryRequest)
            return await NameCategoryAsync(books, expense);
        return result as CategoryChoice;
    }

    /// <summary>Stands for the "New category" row, which asks for a name before anything is chosen.</summary>
    internal sealed class NewCategoryRequest
    {
        public static NewCategoryRequest Instance { get; } = new();
    }

    internal static PickerList CategoryList(PhoneSnapshot? books, bool expense, CategoryChoice? current, CategoryChoice? suggested, string? suggestedNote)
    {
        var list = new PickerList(Strings.SearchCategories, text => CategoryItems(books, expense, current, suggested, suggestedNote, text),
            CategoryChoices.CanAdd(books) ? Strings.NoCategoriesMatch : Strings.NoCategoriesFromComputer);
        list.Picked += (_, value) => MobileApp.Sheets.Close(value);
        return list;
    }

    /// <summary>The category picker's rows for the search text, with a way to add a category when the computer takes new ones.</summary>
    internal static IReadOnlyList<PickItem> CategoryItems(PhoneSnapshot? books, bool expense, CategoryChoice? current, CategoryChoice? suggested, string? suggestedNote, string text)
    {
        var items = new List<PickItem>();
        var canAdd = CategoryChoices.CanAdd(books);
        if (text.Length == 0)
        {
            if (canAdd)
                items.Add(new PickItem(Strings.NewCategory, Strings.NewCategoryDetail, Icon: Icons.Add, Value: NewCategoryRequest.Instance));
            if (current is { IsNew: true })
                items.Add(new PickItem(current.CategoryName, current.InBooks ? null : Strings.NewCategoryDetail, Selected: true, Value: current));
            var recent = CategoryChoices.Recent(books, expense);
            var top = new List<(CategoryChoice Choice, string? Note)>();
            if (suggested is not null)
                top.Add((suggested, suggestedNote));
            if (current is { IsNew: false } && current.ProductId != suggested?.ProductId)
                top.Add((current, null));
            top.AddRange(recent.Where(r => top.All(t => t.Choice.ProductId != r.ProductId)).Select(r => (r, (string?)"Used recently".Translate())).Take(Math.Max(0, 4 - top.Count)));
            if (top.Count > 0)
            {
                items.Add(new PickItem("Suggested".Translate(), IsHeader: true));
                items.AddRange(top.Select(t => new PickItem(t.Choice.ProductName, t.Note is null ? t.Choice.CategoryName : $"{t.Choice.CategoryName} \u00b7 {t.Note}",
                    Selected: t.Choice.ProductId == current?.ProductId, Value: t.Choice)));
            }
        }
        else if (canAdd && CategoryChoices.Match(books, expense, text) is null)
            items.Add(new PickItem(Strings.AddNamed(text), Strings.NewCategoryDetail, Icon: Icons.Add, Value: CategoryChoice.New(text)));
        foreach (var group in CategoryChoices.Groups(books, expense, text))
        {
            items.Add(new PickItem(group.Name, IsHeader: true));
            items.AddRange(group.Choices.Select(c => new PickItem(c.ProductName, Selected: c.ProductId == current?.ProductId && text.Length > 0, Value: c)));
        }
        return items;
    }

    /// <summary>Asks for a new category's name, and gives back the existing choice when the name is one already.</summary>
    private static async Task<CategoryChoice?> NameCategoryAsync(PhoneSnapshot? books, bool expense)
    {
        var box = new TextBox { PlaceholderText = Strings.CategoryNamePlaceholder, MaxLength = 100 };
        var done = SheetKit.Primary(Strings.AddCategory, () =>
        {
            if (!string.IsNullOrWhiteSpace(box.Text))
                MobileApp.Sheets.Close(box.Text.Trim());
        });
        var why = SheetKit.Label(Strings.TypeCategoryName, "caption secondary");
        why.HorizontalAlignment = HorizontalAlignment.Center;
        void Update()
        {
            done.IsEnabled = !string.IsNullOrWhiteSpace(box.Text);
            why.IsVisible = !done.IsEnabled;
        }
        box.TextChanged += (_, _) => Update();
        Update();
        var panel = new StackPanel { Spacing = 16 };
        panel.Children.Add(new FormField { Label = Strings.CategoryName + Strings.RequiredMark, Content = box });
        panel.Children.Add(why);
        panel.Children.Add(done);
        return await MobileApp.Sheets.ShowAsync(panel, new SheetOptions { Title = Strings.NewCategory, IsTask = true }) is string name
            ? CategoryChoices.FromName(books, expense, name)
            : null;
    }

    public async Task<string?> PickPaymentMethodAsync(IReadOnlyList<SnapChoice> choices, string? current, string title)
    {
        var panel = new StackPanel();
        foreach (var choice in choices)
        {
            var row = SheetKit.Row(choice.Label, selected: string.Equals(choice.Value, current, StringComparison.OrdinalIgnoreCase), icon: IconFor(choice.Value));
            row.Click += (_, _) => MobileApp.Sheets.Close(choice.Value);
            panel.Children.Add(row);
        }
        return await MobileApp.Sheets.ShowAsync(panel, new SheetOptions { Title = title }) as string;
    }

    public async Task<string?> PickCurrencyAsync(PhoneSnapshot? books, string current, string? readCode)
    {
        var list = new PickerList(Strings.SearchCurrencies, text => CurrencyItems(books, current, readCode, text), Strings.NoCurrenciesMatch);
        list.Picked += (_, value) => MobileApp.Sheets.Close(value);
        return await MobileApp.Sheets.ShowAsync(list, new SheetOptions { Title = Strings.Currency, FullHeight = true, ScrollContent = false }) as string;
    }

    /// <summary>The currency picker's rows: the company's and the receipt's first, then every currency the computer takes.</summary>
    internal static IReadOnlyList<PickItem> CurrencyItems(PhoneSnapshot? books, string current, string? readCode, string text)
    {
        var all = CurrencyChoices.All(books, readCode);
        var company = books?.Company.Currency.Code;
        PickItem Row(SnapCurrency c, string? note = null) =>
            new(c.Code, note is null ? c.Name : c.Name is { Length: > 0 } name ? $"{name} · {note}" : note, Selected: CurrencyChoices.Same(c.Code, current), Value: c.Code);
        var items = new List<PickItem>();
        if (text.Length == 0)
        {
            var top = new List<PickItem>();
            if (all.FirstOrDefault(c => CurrencyChoices.Same(c.Code, company)) is { } own)
                top.Add(Row(own, Strings.CompanyCurrencyNote));
            if (!CurrencyChoices.Same(readCode, company) && all.FirstOrDefault(c => CurrencyChoices.Same(c.Code, readCode)) is { } read)
                top.Add(Row(read, Strings.AsOnReceipt));
            if (top.Count > 0)
            {
                items.Add(new PickItem("Suggested".Translate(), IsHeader: true));
                items.AddRange(top);
                items.Add(new PickItem(Strings.AllCurrencies, IsHeader: true));
            }
            items.AddRange(all.Select(c => Row(c)));
            return items;
        }
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        items.AddRange(all.Where(c => words.All(w => c.Code.Contains(w, StringComparison.OrdinalIgnoreCase) || (c.Name?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false)))
            .Select(c => Row(c)));
        return items;
    }

    public async Task<TaxPick?> PickTaxAsync(IReadOnlyList<TaxOption> options, TaxOption? current, decimal total, ReceiptRead? read, CurrencyInfo currency)
    {
        var result = await MobileApp.Sheets.ShowAsync(TaxList(options, current, total, read, currency), new SheetOptions { Title = Strings.Tax });
        if (result is not TaxOption option)
            return null;
        if (option.Kind != TaxOptionKind.Other)
            return new TaxPick(option);
        var amount = await EnterAmountAsync(Strings.Tax, "Tax as printed on the receipt".Translate(), 0, currency);
        return amount is null ? null : new TaxPick(option, amount);
    }

    internal static StackPanel TaxList(IReadOnlyList<TaxOption> options, TaxOption? current, decimal total, ReceiptRead? read, CurrencyInfo currency)
    {
        var panel = new StackPanel();
        foreach (var option in options)
        {
            string? subtitle = null;
            string? value = null;
            switch (option.Kind)
            {
                case TaxOptionKind.Read when read is not null:
                    subtitle = string.Join(" \u00b7 ", read.TaxLines.Select(l => $"{l.Name}{(l.Percent is { } p ? " " + TaxMath.Percent(p) : string.Empty)} {Money.Format(l.Amount, currency: currency)}"));
                    value = Money.Format(read.Tax ?? read.TaxLines.Sum(l => l.Amount), currency: currency);
                    break;
                case TaxOptionKind.Rates when total > 0:
                    value = Money.Format(TaxMath.FromTotal(total, option.Rates, currency.DecimalPlaces).Tax, currency: currency);
                    subtitle = "Worked out from the total".Translate();
                    break;
                case TaxOptionKind.Other:
                    subtitle = "Type the tax as printed".Translate();
                    break;
            }
            var row = SheetKit.Row(option.Label, subtitle, selected: option.Key == current?.Key, value: value);
            row.Click += (_, _) => MobileApp.Sheets.Close(option);
            panel.Children.Add(row);
        }
        return panel;
    }

    public async Task<decimal?> EnterAmountAsync(string title, string caption, decimal current, CurrencyInfo currency)
    {
        var result = await MobileApp.Sheets.ShowAsync(AmountEntry(caption, current, currency), new SheetOptions { Title = title, ScrollContent = false });
        return result is decimal amount ? amount : null;
    }

    internal static Control AmountEntry(string caption, decimal current, CurrencyInfo currency)
    {
        var pad = new AmountPad
        {
            Value = current,
            DecimalPlaces = currency.DecimalPlaces,
            CurrencySymbol = currency.Symbol.Trim(),
            Caption = caption,
            Margin = new Thickness(-8, 0)
        };
        var done = SheetKit.Primary("Done".Translate(), () => MobileApp.Sheets.Close(pad.Value));
        done.Margin = new Thickness(0, 12, 0, 0);
        var panel = new DockPanel();
        DockPanel.SetDock(done, Dock.Bottom);
        panel.Children.Add(done);
        panel.Children.Add(pad);
        return panel;
    }

    public async Task<LineEdit?> EditLineAsync(EditorLine? line, CurrencyInfo currency)
    {
        var description = new TextBox { Text = line?.Description, PlaceholderText = "What it was".Translate() };
        var quantity = line?.Quantity ?? 1;
        var price = line?.UnitPrice ?? 0;
        var quantityText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MinWidth = 48, TextAlignment = TextAlignment.Center };
        quantityText.Classes.Add("body-strong");
        quantityText.Classes.Add("tnum");
        var pricePicker = new PickerField { Icon = null };
        void Show()
        {
            quantityText.Text = quantity.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            pricePicker.Text = price > 0 ? Money.Format(price, currency: currency) : null;
        }
        pricePicker.Placeholder = "Add a price".Translate();
        pricePicker.Click += async (_, _) =>
        {
            if (await EnterAmountAsync("Price".Translate(), "Price of one".Translate(), price, currency) is { } typed)
            {
                price = typed;
                Show();
            }
        };
        var minus = Stepper(Icons.Remove, () => { quantity = Math.Max(1, quantity - 1); Show(); });
        var plus = Stepper(Icons.Add, () => { quantity += 1; Show(); });
        var stepper = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { minus, quantityText, plus } };
        Show();

        var panel = new StackPanel { Spacing = 16 };
        panel.Children.Add(new FormField { Label = "Item".Translate(), Content = description });
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,16,*") };
        row.Children.Add(new FormField { Label = "Quantity".Translate(), Content = stepper });
        var priceField = new FormField { Label = "Price of one".Translate(), Content = pricePicker };
        Grid.SetColumn(priceField, 2);
        row.Children.Add(priceField);
        panel.Children.Add(row);
        panel.Children.Add(SheetKit.Primary("Done".Translate(), () => MobileApp.Sheets.Close(new LineEdit(description.Text?.Trim() ?? string.Empty, quantity, price))));
        if (line is not null)
            panel.Children.Add(SheetKit.Text("Remove item".Translate(), () => MobileApp.Sheets.Close(new LineEdit(line.Description, line.Quantity, line.UnitPrice, Remove: true))));
        return await MobileApp.Sheets.ShowAsync(panel, new SheetOptions { Title = line is null ? "Add item".Translate() : "Item".Translate(), IsTask = true }) as LineEdit;
    }

    public async Task<string?> EditNotesAsync(string? current)
    {
        var box = new TextBox { Text = current, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 120, PlaceholderText = Strings.NotesPlaceholder };
        var panel = new StackPanel { Spacing = 16 };
        panel.Children.Add(box);
        panel.Children.Add(SheetKit.Primary("Done".Translate(), () => MobileApp.Sheets.Close(box.Text ?? string.Empty)));
        return await MobileApp.Sheets.ShowAsync(panel, new SheetOptions { Title = Strings.Notes, IsTask = true }) as string;
    }

    public async Task<bool> ConfirmDiscardAsync()
    {
        var result = await MobileApp.Sheets.ShowAsync(DiscardConfirm(), new SheetOptions { Title = Strings.DiscardTitle, IsTask = true });
        return result is true;
    }

    internal static StackPanel DiscardConfirm()
    {
        var panel = new StackPanel { Spacing = 8 };
        var text = SheetKit.Label(Strings.DiscardText, "body secondary");
        text.Margin = new Thickness(0, 0, 0, 16);
        panel.Children.Add(text);
        panel.Children.Add(SheetKit.Destructive(Strings.Discard, () => MobileApp.Sheets.Close(true)));
        panel.Children.Add(SheetKit.Text(Strings.KeepIt, () => MobileApp.Sheets.Close(false)));
        return panel;
    }

    public async Task<LeaveChoice> AskLeaveAsync(bool canKeep)
    {
        var panel = new StackPanel { Spacing = 8 };
        var text = SheetKit.Label(canKeep ? "Your photo stays in Receipts to finish.".Translate() : Strings.LeaveText, "body secondary");
        text.Margin = new Thickness(0, 0, 0, 16);
        panel.Children.Add(text);
        if (canKeep)
            panel.Children.Add(SheetKit.Primary(Strings.FinishLater, () => MobileApp.Sheets.Close(LeaveChoice.Keep)));
        panel.Children.Add(canKeep
            ? SheetKit.Text(Strings.Discard, () => MobileApp.Sheets.Close(LeaveChoice.Discard))
            : SheetKit.Destructive(Strings.Discard, () => MobileApp.Sheets.Close(LeaveChoice.Discard)));
        panel.Children.Add(SheetKit.Text(Strings.KeepEditing, () => MobileApp.Sheets.Close(LeaveChoice.Stay)));
        var result = await MobileApp.Sheets.ShowAsync(panel, new SheetOptions { Title = canKeep ? "Leave this receipt?".Translate() : Strings.LeaveTitle, IsTask = true });
        return result is LeaveChoice choice ? choice : LeaveChoice.Stay;
    }

    public async Task<LeaveChoice> AskSaveChangesAsync()
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(SheetKit.Primary(Strings.SaveChanges, () => MobileApp.Sheets.Close(LeaveChoice.Save)));
        panel.Children.Add(SheetKit.Destructive(Strings.Discard, () => MobileApp.Sheets.Close(LeaveChoice.Discard)));
        panel.Children.Add(SheetKit.Text(Strings.KeepEditing, () => MobileApp.Sheets.Close(LeaveChoice.Stay)));
        var result = await MobileApp.Sheets.ShowAsync(panel, new SheetOptions { Title = Strings.UnsavedChanges, IsTask = true });
        return result is LeaveChoice choice ? choice : LeaveChoice.Stay;
    }

    public async Task<SeveralChoice> AskSeveralAsync(int pages, int? readsLeft)
    {
        var result = await MobileApp.Sheets.ShowAsync(SeveralQuestion(pages, readsLeft),
            new SheetOptions { Title = Strings.SeveralQuestion(pages), IsTask = true, Dismissible = false });
        return result is SeveralChoice choice ? choice : SeveralChoice.One;
    }

    internal static StackPanel SeveralQuestion(int pages, int? readsLeft)
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(Choice(Icons.ReceiptLong, Strings.OneReceipt(pages), "A long receipt scanned in parts".Translate(), SeveralChoice.One));
        panel.Children.Add(Choice(Icons.Receipt, Strings.SeveralReceipts(pages), "Each page is its own receipt".Translate(), SeveralChoice.Several));
        if (readsLeft is { } left)
        {
            var note = SheetKit.Label(Strings.FreeReadsLeft(left), "caption secondary");
            note.Margin = new Thickness(4, 4, 0, 0);
            panel.Children.Add(note);
        }
        return panel;
    }

    public async Task ShowTipsAsync() =>
        await MobileApp.Sheets.ShowAsync(Tips(), new SheetOptions { Title = "Scanning tips".Translate(), IsTask = true });

    internal static StackPanel Tips()
    {
        var panel = new StackPanel { Spacing = 0 };
        panel.Children.Add(SheetKit.Row("Use a dark background".Translate(), "The paper's edges are easier to find".Translate(), Icons.Palette));
        panel.Children.Add(SheetKit.Row("Keep all four corners in view".Translate(), "Nothing gets cut off".Translate(), Icons.DocumentScanner));
        panel.Children.Add(SheetKit.Row("Long receipt? Scan it in parts".Translate(), "The parts are read as one receipt".Translate(), Icons.ReceiptLong));
        var start = SheetKit.Primary("Start scanning".Translate(), () => MobileApp.Sheets.Close(true));
        start.Margin = new Thickness(0, 16, 0, 0);
        panel.Children.Add(start);
        return panel;
    }

    private static Button Choice(Geometry icon, string title, string text, SeveralChoice value)
    {
        var tile = new IconTile { Icon = icon, Size = 40, Tint = -1, VerticalAlignment = VerticalAlignment.Center };
        var words = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        words.Children.Add(SheetKit.Label(title, "body-strong"));
        words.Children.Add(SheetKit.Label(text, "callout secondary"));
        var content = new DockPanel();
        DockPanel.SetDock(tile, Dock.Left);
        content.Children.Add(tile);
        content.Children.Add(words);
        var button = new Button { Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        button.Bind(Button.ThemeProperty, button.GetResourceObservable("CardButton"));
        button.Click += (_, _) => MobileApp.Sheets.Close(value);
        return button;
    }

    private static Button Stepper(Geometry icon, Action click)
    {
        var button = new Button();
        button.Bind(Button.ThemeProperty, button.GetResourceObservable("IconButton"));
        ButtonAssist.SetIcon(button, icon);
        button.Click += (_, _) => click();
        return button;
    }

    private static Geometry IconFor(string method) => method switch
    {
        "CreditCard" or "DebitCard" => Icons.CreditCard,
        "BankTransfer" => Icons.AccountBalance,
        "Check" => Icons.Description,
        "Cash" => Icons.Payments,
        _ => Icons.Wallet
    };
}
