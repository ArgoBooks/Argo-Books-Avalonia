using System.Globalization;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Shell;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.Insights;

/// <summary>One choice in a sheet of radio rows.</summary>
public sealed record Choice(string Key, string Title, string? Subtitle = null);

/// <summary>A sheet of radio rows, such as the report period or the car; it closes with the picked key.</summary>
public sealed class ChoiceSheet : StackPanel
{
    public ChoiceSheet(IReadOnlyList<Choice> choices, string? selectedKey)
    {
        Spacing = 0;
        Margin = new Thickness(-16, 0, -16, 0);
        foreach (var choice in choices)
            Children.Add(Row(choice, string.Equals(choice.Key, selectedKey, StringComparison.Ordinal)));
    }

    /// <summary>Shows the choices and returns the picked key, or null when the sheet was dismissed.</summary>
    public static async Task<string?> PickAsync(string title, IReadOnlyList<Choice> choices, string? selectedKey)
    {
        if (!MobileApp.HasRoot)
            return null;
        var picked = await MobileApp.Sheets.ShowAsync(new ChoiceSheet(choices, selectedKey), new SheetOptions { Title = title });
        return picked as string;
    }

    private Button Row(Choice choice, bool selected)
    {
        var texts = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = choice.Title, Classes = { "body-strong" }, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 });
        if (!string.IsNullOrEmpty(choice.Subtitle))
            texts.Children.Add(new TextBlock { Text = choice.Subtitle, Classes = { "callout", "secondary" }, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 });
        var mark = new RadioMark { IsChecked = selected, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        Grid.SetColumn(mark, 1);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(16, 8), MinHeight = 40 };
        grid.Children.Add(texts);
        grid.Children.Add(mark);
        var button = new Button { Content = grid, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 56 };
        button.Bind(ThemeProperty, this.GetResourceObservable("PlainButton"));
        button.Click += (_, _) => MobileApp.Sheets.Close(choice.Key);
        return button;
    }
}

/// <summary>A drawn radio circle: an outline when off, a ring and a dot in the brand colour when on.</summary>
public sealed class RadioMark : Control
{
    public static readonly StyledProperty<bool> IsCheckedProperty =
        AvaloniaProperty.Register<RadioMark, bool>(nameof(IsChecked));

    static RadioMark()
    {
        AffectsRender<RadioMark>(IsCheckedProperty);
    }

    public RadioMark()
    {
        Width = 22;
        Height = 22;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public bool IsChecked
    {
        get => GetValue(IsCheckedProperty);
        set => SetValue(IsCheckedProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var radius = Math.Min(Bounds.Width, Bounds.Height) / 2 - 1;
        var ring = ThemeBrushes.Get(this, IsChecked ? "PrimaryTextBrush" : "BorderStrongBrush");
        context.DrawEllipse(null, new Pen(ring, 2), center, radius, radius);
        if (IsChecked)
            context.DrawEllipse(ring, null, center, radius - 5, radius - 5);
    }
}

/// <summary>A month calendar for picking a day, with Today and Yesterday as quick choices; days after the latest allowed are greyed out.</summary>
public sealed class DateSheet : StackPanel
{
    private readonly DateOnly _selected;
    private readonly DateOnly _latest;
    private readonly DateOnly _today;
    private readonly TextBlock _monthTitle;
    private readonly Grid _days;
    private readonly Button _next;
    private DateOnly _month;

    public DateSheet(DateOnly selected, DateOnly latest, DateOnly today)
    {
        _selected = selected;
        _latest = latest;
        _today = today;
        _month = new DateOnly(selected.Year, selected.Month, 1);
        Spacing = 8;

        var quick = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        quick.Children.Add(QuickChip("Today", today));
        if (today.AddDays(-1) <= latest)
            quick.Children.Add(QuickChip("Yesterday", today.AddDays(-1)));
        Children.Add(quick);

        _monthTitle = new TextBlock { Classes = { "title3" }, VerticalAlignment = VerticalAlignment.Center };
        var previous = NavButton(Icons.ChevronLeft, -1);
        _next = NavButton(Icons.ChevronRight, 1);
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(4, 0, -8, 0) };
        Grid.SetColumn(previous, 1);
        Grid.SetColumn(_next, 2);
        header.Children.Add(_monthTitle);
        header.Children.Add(previous);
        header.Children.Add(_next);
        Children.Add(header);

        var weekdays = new UniformGrid { Columns = 7, Rows = 1, Margin = new Thickness(0, 4, 0, 0) };
        var first = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        for (var i = 0; i < 7; i++)
        {
            var day = (DayOfWeek)(((int)first + i) % 7);
            weekdays.Children.Add(new TextBlock
            {
                Text = CultureInfo.GetCultureInfo("en-US").DateTimeFormat.GetAbbreviatedDayName(day)[..1],
                Classes = { "caption", "semibold", "tertiary" },
                HorizontalAlignment = HorizontalAlignment.Center
            });
        }
        Children.Add(weekdays);

        _days = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*,*") };
        Children.Add(_days);
        ShowMonth();
    }

    /// <summary>Shows the calendar and returns the picked day, or null when dismissed.</summary>
    public static async Task<DateOnly?> PickAsync(string title, DateOnly selected, DateOnly latest, DateOnly today)
    {
        if (!MobileApp.HasRoot)
            return null;
        var picked = await MobileApp.Sheets.ShowAsync(new DateSheet(selected, latest, today), new SheetOptions { Title = title });
        return picked is DateOnly day ? day : null;
    }

    private ToggleButton QuickChip(string text, DateOnly day)
    {
        var chip = new ToggleButton { Content = text, IsChecked = day == _selected };
        chip.Bind(ThemeProperty, this.GetResourceObservable("FilterChip"));
        chip.Click += (_, _) => MobileApp.Sheets.Close(day);
        return chip;
    }

    private Button NavButton(Geometry icon, int months)
    {
        var button = new Button();
        button.Bind(ThemeProperty, this.GetResourceObservable("IconButton"));
        ButtonAssist.SetIcon(button, icon);
        button.Click += (_, _) =>
        {
            _month = _month.AddMonths(months);
            ShowMonth();
        };
        return button;
    }

    private void ShowMonth()
    {
        _monthTitle.Text = DateText.Month(_month);
        _next.IsEnabled = _month.AddMonths(1) <= _latest;
        _days.Children.Clear();
        _days.RowDefinitions.Clear();
        var first = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        var offset = ((int)_month.DayOfWeek - (int)first + 7) % 7;
        var count = DateTime.DaysInMonth(_month.Year, _month.Month);
        var rows = (offset + count + 6) / 7;
        for (var r = 0; r < rows; r++)
            _days.RowDefinitions.Add(new RowDefinition(44, GridUnitType.Pixel));
        for (var d = 1; d <= count; d++)
        {
            var day = new DateOnly(_month.Year, _month.Month, d);
            var cell = DayButton(day);
            Grid.SetRow(cell, (offset + d - 1) / 7);
            Grid.SetColumn(cell, (offset + d - 1) % 7);
            _days.Children.Add(cell);
        }
    }

    private Button DayButton(DateOnly day)
    {
        var selected = day == _selected;
        var allowed = day <= _latest;
        var label = new TextBlock
        {
            Text = day.Day.ToString(CultureInfo.InvariantCulture),
            Classes = { "callout", "tnum" },
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (selected)
        {
            label.Classes.Add("semibold");
            label.Classes.Add("on-primary");
        }
        else if (!allowed)
            label.Classes.Add("disabled");
        else if (day == _today)
        {
            label.Classes.Add("semibold");
            label.Classes.Add("brand");
        }
        var button = new Button
        {
            Content = label,
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(20),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsEnabled = allowed
        };
        button.Bind(ThemeProperty, this.GetResourceObservable("PlainButton"));
        if (selected)
            button.Bind(BackgroundProperty, this.GetResourceObservable("PrimaryBrush"));
        button.Click += (_, _) => MobileApp.Sheets.Close(day);
        return button;
    }
}

/// <summary>The number pad for a distance, with one decimal place as the computer keeps it; closes with the distance.</summary>
public sealed class DistanceSheet : StackPanel
{
    public DistanceSheet(decimal value, string? unit)
    {
        Spacing = 8;
        var pad = new AmountPad
        {
            DecimalPlaces = 1,
            CurrencySymbol = string.Empty,
            Suffix = InsightsFormat.UnitShort(unit),
            Caption = "Distance in " + InsightsFormat.UnitLong(unit),
            Value = value,
            Margin = new Thickness(-8, 0)
        };
        var done = new Button { Content = "Done", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 0) };
        done.Bind(ThemeProperty, this.GetResourceObservable("PrimaryButton"));
        done.Click += (_, _) => MobileApp.Sheets.Close(pad.Value);
        Children.Add(pad);
        Children.Add(done);
    }

    public static async Task<decimal?> PickAsync(decimal value, string? unit)
    {
        if (!MobileApp.HasRoot)
            return null;
        var picked = await MobileApp.Sheets.ShowAsync(new DistanceSheet(value, unit), new SheetOptions { Title = "Distance" });
        return picked is decimal distance ? distance : null;
    }
}

/// <summary>A confirmation that states the outcome, one sentence of consequence, then the action and a way back.</summary>
public sealed class ConfirmSheet : StackPanel
{
    public ConfirmSheet(string message, string confirmText, string cancelText, bool destructive)
    {
        Spacing = 12;
        Children.Add(new TextBlock { Text = message, Classes = { "callout", "secondary" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        var confirm = new Button { Content = confirmText, HorizontalAlignment = HorizontalAlignment.Stretch };
        confirm.Bind(ThemeProperty, this.GetResourceObservable(destructive ? "DestructiveButton" : "PrimaryButton"));
        confirm.Click += (_, _) => MobileApp.Sheets.Close(true);
        var cancel = new Button { Content = cancelText, HorizontalAlignment = HorizontalAlignment.Stretch };
        cancel.Bind(ThemeProperty, this.GetResourceObservable("OutlineButton"));
        cancel.Click += (_, _) => MobileApp.Sheets.Close(false);
        Children.Add(confirm);
        Children.Add(cancel);
    }

    public static async Task<bool> AskAsync(string title, string message, string confirmText, string cancelText, bool destructive = true)
    {
        if (!MobileApp.HasRoot)
            return true;
        var answer = await MobileApp.Sheets.ShowAsync(new ConfirmSheet(message, confirmText, cancelText, destructive),
            new SheetOptions { Title = title, IsTask = true });
        return answer is true;
    }
}

/// <summary>The period every insights screen remembers, so moving between reports keeps the same one.</summary>
internal static class PeriodMemory
{
    private const string Key = "insights.period";

    public static string Load(string fallback = SnapPeriodKeys.ThisYear) =>
        MobileApp.HasPlatform && MobileApp.Preferences.GetString(Key) is { Length: > 0 } saved ? saved : fallback;

    public static void Save(string period)
    {
        if (MobileApp.HasPlatform)
            MobileApp.Preferences.SetString(Key, period);
    }
}
