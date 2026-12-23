using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Shell;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace ArgoBooks.Mobile.UI.Features.More;

/// <summary>A short list to pick one from, with a check on the current choice; it closes with the picked index.</summary>
public sealed class ChoiceSheet : StackPanel
{
    public ChoiceSheet(IReadOnlyList<string> choices, int selected)
    {
        ArgumentNullException.ThrowIfNull(choices);
        Margin = new Thickness(-16, 0, -16, 0);
        for (var i = 0; i < choices.Count; i++)
        {
            var index = i;
            var row = new ListRow
            {
                Title = choices[i],
                ShowLeading = false,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Classes = { "compact" }
            };
            if (i == selected)
            {
                var check = new PathIcon { Data = Icons.Check, Width = 24, Height = 24 };
                check.Bind(PathIcon.ForegroundProperty, check.GetResourceObservable("PrimaryTextBrush"));
                row.TrailingContent = check;
            }
            row.Click += (_, _) => MobileApp.Sheets.Close(index);
            Children.Add(row);
        }
    }

    /// <summary>Shows the choices and returns the picked index, or null when the sheet was closed without one.</summary>
    public static async Task<int?> ShowAsync(string title, IReadOnlyList<string> choices, int selected)
    {
        var result = await MobileApp.Sheets.ShowAsync(new ChoiceSheet(choices, selected), new SheetOptions { Title = title });
        return result as int?;
    }
}
