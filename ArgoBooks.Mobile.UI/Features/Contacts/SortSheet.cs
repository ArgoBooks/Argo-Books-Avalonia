using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Styling;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>The sort choices as radio rows in a sheet; closing it returns the index picked.</summary>
public sealed class SortSheet : StackPanel
{
    public SortSheet(IReadOnlyList<string> options, int selected)
    {
        Margin = new Thickness(-16, 0, -16, 0);
        var plain = Application.Current?.TryGetResource("PlainButton", null, out var found) == true ? found as ControlTheme : null;
        for (var i = 0; i < options.Count; i++)
        {
            var index = i;
            var label = new TextBlock { Text = options[i], VerticalAlignment = VerticalAlignment.Center };
            label.Classes.Add(i == selected ? "body-strong" : "body");
            var check = new PathIcon { Data = Icons.Check, Width = 20, Height = 20, IsVisible = i == selected, VerticalAlignment = VerticalAlignment.Center };
            check.Bind(PathIcon.ForegroundProperty, check.GetResourceObservable("PrimaryTextBrush"));
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(16, 0) };
            grid.Children.Add(label);
            Grid.SetColumn(check, 1);
            grid.Children.Add(check);
            var row = new Button
            {
                Content = grid,
                MinHeight = 52,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch
            };
            if (plain is not null)
                row.Theme = plain;
            AutomationProperties.SetName(row, options[i]);
            row.Click += (_, _) => MobileApp.Sheets.Close(index);
            Children.Add(row);
        }
    }
}
