using System.Collections;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;

namespace ArgoBooks.Controls;

/// <summary>One code in the picker's list: the code, and the code with its description as the list shows it.</summary>
public sealed record HsnPickerItem(string Code, string Label)
{
    public override string ToString() => Code;
}

/// <summary>
/// The product window's HSN or SAC code box: a searchable list over the official codes, where typing "chair" or "940"
/// both find 9401, with the chosen code's description underneath.
/// </summary>
public partial class HsnCodePicker : UserControl, INotifyPropertyChanged
{
    /// <summary>How much of a description the list shows beside each code before it is cut short.</summary>
    public const int ListDescriptionLength = 70;

    public new event PropertyChangedEventHandler? PropertyChanged;

    private void RaisePropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    public static readonly StyledProperty<string?> CodeProperty =
        AvaloniaProperty.Register<HsnCodePicker, string?>(nameof(Code), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> IsServiceProperty =
        AvaloniaProperty.Register<HsnCodePicker, bool>(nameof(IsService));

    public static readonly StyledProperty<int> MinimumDigitsProperty =
        AvaloniaProperty.Register<HsnCodePicker, int>(nameof(MinimumDigits), HsnCatalog.FewestDigits);

    public static readonly StyledProperty<IEnumerable<string>?> SuggestedCodesProperty =
        AvaloniaProperty.Register<HsnCodePicker, IEnumerable<string>?>(nameof(SuggestedCodes));

    private bool _syncing;

    public HsnCodePicker()
    {
        SearchProvider = text => ItemsFor(Catalog, text, Kind, MinimumDigits, Code, SuggestedCodes);
        InitializeComponent();
    }

    /// <summary>The chosen code, or null when none is chosen.</summary>
    public string? Code
    {
        get => GetValue(CodeProperty);
        set => SetValue(CodeProperty, value);
    }

    /// <summary>Whether the product is a service, so the list holds SAC codes rather than HSN codes.</summary>
    public bool IsService
    {
        get => GetValue(IsServiceProperty);
        set => SetValue(IsServiceProperty, value);
    }

    /// <summary>The fewest digits the business's codes need: 4, or 6 above ₹5 crore of turnover last year.</summary>
    public int MinimumDigits
    {
        get => GetValue(MinimumDigitsProperty);
        set => SetValue(MinimumDigitsProperty, value);
    }

    /// <summary>Codes the company already uses, listed first when the box is opened without typing.</summary>
    public IEnumerable<string>? SuggestedCodes
    {
        get => GetValue(SuggestedCodesProperty);
        set => SetValue(SuggestedCodesProperty, value);
    }

    private static HsnCatalog Catalog => HsnCatalog.BuiltIn;

    public Func<string, IEnumerable> SearchProvider { get; }

    public HsnPickerItem? SelectedItem
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            RaisePropertyChanged();
            if (_syncing) return;

            _syncing = true;
            try
            {
                Code = value?.Code;
                RaisePropertyChanged(nameof(Description));
            }
            finally
            {
                _syncing = false;
            }
        }
    }

    public string Placeholder => IsService
        ? "Type a code or a word, such as repair".Translate()
        : "Type a code or a word, such as chair".Translate();

    /// <summary>The chosen code's official description, or a note when the code is not on the list.</summary>
    public string? Description
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Code))
                return null;
            return Catalog.Find(Code) is { } found
                ? found.Description
                : "This code isn't on the HSN and SAC list.".Translate();
        }
    }

    private HsnKind Kind => IsService ? HsnKind.Services : HsnKind.Goods;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == CodeProperty && !_syncing)
        {
            _syncing = true;
            try
            {
                SelectedItem = ItemFor(Catalog, Code);
            }
            finally
            {
                _syncing = false;
            }
            RaisePropertyChanged(nameof(Description));
        }
        else if (change.Property == IsServiceProperty)
        {
            RaisePropertyChanged(nameof(Placeholder));
        }
    }

    /// <summary>
    /// What the list shows for the typed text: the matching codes, best first. With nothing typed it shows the chosen
    /// code and the company's other codes, so reopening the box doesn't show an empty list.
    /// </summary>
    public static IReadOnlyList<HsnPickerItem> ItemsFor(HsnCatalog catalog, string? text, HsnKind kind, int minimumDigits,
        string? chosenCode, IEnumerable<string>? suggestedCodes)
    {
        if (!string.IsNullOrWhiteSpace(text))
            return catalog.Search(text, kind, minimumDigits).Select(ListItem).ToList();

        return new[] { chosenCode }.Concat(suggestedCodes ?? [])
            .Select(catalog.Find)
            .OfType<HsnCode>()
            .Where(c => c.Kind == kind && c.Code.Length >= minimumDigits)
            .DistinctBy(c => c.Code)
            .Select(ListItem)
            .ToList();
    }

    /// <summary>The item for a saved code, which keeps a code that is not on the list rather than dropping it.</summary>
    public static HsnPickerItem? ItemFor(HsnCatalog catalog, string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return null;
        return catalog.Find(code) is { } found ? ListItem(found) : new HsnPickerItem(code.Trim(), code.Trim());
    }

    private static HsnPickerItem ListItem(HsnCode code) => new(code.Code, $"{code.Code} · {ShortenForList(code.Description)}");

    // A subheading or tariff item names itself after its heading's text, so the list cuts the heading and keeps the item's own words.
    private static string ShortenForList(string description)
    {
        if (description.Length <= ListDescriptionLength)
            return description;

        var parts = Regex.Split(description, ": (?!\\d)");
        if (parts.Length == 1)
            return CutAtWord(description, ListDescriptionLength);

        var ownParts = 1;
        while (ownParts < parts.Length - 1 && string.Join(": ", parts[^(ownParts + 1)..]).Length <= ListDescriptionLength - LeastContextLength)
            ownParts++;
        var own = string.Join(": ", parts[^ownParts..]);
        if (own.Length > ListDescriptionLength - LeastContextLength)
            own = CutAtWord(own, ListDescriptionLength - LeastContextLength);

        var context = string.Join(": ", parts[..^ownParts]);
        var room = ListDescriptionLength - own.Length - 2;
        return (context.Length <= room ? context : CutAtWord(context, room)) + ": " + own;
    }

    private const int LeastContextLength = 25;

    private static string CutAtWord(string text, int length)
    {
        if (text.Length <= length)
            return text;
        var lastSpace = text.LastIndexOf(' ', length - 1);
        var cut = lastSpace > 0 ? text[..lastSpace] : text[..(length - 1)];
        return cut.TrimEnd(' ', ',', ';', ':', '-', '(') + "…";
    }
}
