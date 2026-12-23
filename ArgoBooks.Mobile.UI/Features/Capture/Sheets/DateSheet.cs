using System.Globalization;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.Capture.Sheets;

/// <summary>A month of days to tap, with Today and Yesterday one tap away; no flyouts, no typing.</summary>
internal sealed class DateSheet : StackPanel
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    private readonly DateOnly _selected;
    private readonly DateOnly _today;
    private readonly TextBlock _month;
    private readonly UniformGrid _days;
    private DateOnly _shown;

    public DateSheet(DateOnly selected, DateOnly today)
    {
        _selected = selected;
        _today = today;
        _shown = new DateOnly(selected.Year, selected.Month, 1);
        Spacing = 12;

        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        chips.Children.Add(Chip("Today", today));
        chips.Children.Add(Chip("Yesterday", today.AddDays(-1)));
        Children.Add(chips);

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(0, 4, -8, 0) };
        _month = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        _month.Classes.Add("title3");
        header.Children.Add(_month);
        header.Children.Add(Arrow(Icons.ChevronLeft, -1, 1));
        header.Children.Add(Arrow(Icons.ChevronRight, 1, 2));
        Children.Add(header);

        var names = new UniformGrid { Columns = 7 };
        var first = DisplaySettings.Current.DayFirst ? DayOfWeek.Monday : DayOfWeek.Sunday;
        for (var i = 0; i < 7; i++)
        {
            var day = (DayOfWeek)(((int)first + i) % 7);
            var label = new TextBlock { Text = En.DateTimeFormat.GetShortestDayName(day)[..1], HorizontalAlignment = HorizontalAlignment.Center };
            label.Classes.Add("caption");
            label.Classes.Add("semibold");
            label.Classes.Add("tertiary");
            names.Children.Add(label);
        }
        Children.Add(names);

        _days = new UniformGrid { Columns = 7 };
        Children.Add(_days);
        Fill();
    }

    private Button Chip(string text, DateOnly date)
    {
        var chip = new Button { Content = text };
        chip.Bind(ThemeProperty, chip.GetResourceObservable("ValueChip"));
        if (date == _selected)
            chip.Classes.Add("selected");
        chip.Click += (_, _) => MobileApp.Sheets.Close(date);
        return chip;
    }

    private Button Arrow(Geometry icon, int months, int column)
    {
        var button = new Button();
        button.Bind(ThemeProperty, button.GetResourceObservable("IconButton"));
        ButtonAssist.SetIcon(button, icon);
        button.Click += (_, _) =>
        {
            _shown = _shown.AddMonths(months);
            Fill();
        };
        Grid.SetColumn(button, column);
        return button;
    }

    private void Fill()
    {
        _month.Text = DateText.Month(_shown);
        _days.Children.Clear();
        var first = DisplaySettings.Current.DayFirst ? DayOfWeek.Monday : DayOfWeek.Sunday;
        var lead = ((int)_shown.DayOfWeek - (int)first + 7) % 7;
        for (var i = 0; i < lead; i++)
            _days.Children.Add(new Panel { Height = 44 });
        var count = DateTime.DaysInMonth(_shown.Year, _shown.Month);
        for (var d = 1; d <= count; d++)
            _days.Children.Add(Day(new DateOnly(_shown.Year, _shown.Month, d)));
    }

    private Control Day(DateOnly date)
    {
        var selected = date == _selected;
        var text = new TextBlock
        {
            Text = date.Day.ToString(CultureInfo.InvariantCulture),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        text.Classes.Add("body");
        text.Classes.Add("tnum");
        var circle = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Child = text };
        if (selected)
        {
            circle.Bind(Border.BackgroundProperty, circle.GetResourceObservable("PrimaryBrush"));
            text.Classes.Add("on-primary");
            text.Classes.Add("semibold");
        }
        else if (date == _today)
        {
            circle.BorderThickness = new Thickness(1.5);
            circle.Bind(Border.BorderBrushProperty, circle.GetResourceObservable("PrimaryTextBrush"));
            text.Classes.Add("brand");
            text.Classes.Add("semibold");
        }
        else if (date > _today)
            text.Classes.Add("tertiary");

        var button = new Button { Content = circle, Height = 44, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Bind(ThemeProperty, button.GetResourceObservable("PlainButton"));
        button.Click += (_, _) => MobileApp.Sheets.Close(date);
        return button;
    }
}
