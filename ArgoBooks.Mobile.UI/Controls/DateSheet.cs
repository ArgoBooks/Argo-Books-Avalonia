using System.Globalization;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Shell;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Controls;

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

    public DateSheet(DateOnly selected, DateOnly today, DateOnly? latest = null)
    {
        _selected = selected;
        _latest = latest ?? DateOnly.MaxValue;
        _today = today;
        _month = new DateOnly(selected.Year, selected.Month, 1);
        Spacing = 8;

        var quick = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        quick.Children.Add(QuickChip("Today".Translate(), today));
        if (today.AddDays(-1) <= _latest)
            quick.Children.Add(QuickChip("Yesterday".Translate(), today.AddDays(-1)));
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
                Text = PhoneLanguage.Culture.DateTimeFormat.GetShortestDayName(day),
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
    public static async Task<DateOnly?> PickAsync(string title, DateOnly selected, DateOnly today, DateOnly? latest = null)
    {
        if (!MobileApp.HasRoot)
            return null;
        var picked = await MobileApp.Sheets.ShowAsync(new DateSheet(selected, today, latest), new SheetOptions { Title = title });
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
        _next.IsEnabled = _month < new DateOnly(_latest.Year, _latest.Month, 1);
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
