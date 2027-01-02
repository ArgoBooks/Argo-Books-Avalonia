using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Shell;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.More;

/// <summary>One action in an ActionSheet.</summary>
public sealed record SheetAction(string Title, Geometry Icon, string? Subtitle = null);

/// <summary>A short list of actions for one thing, such as a company; it closes with the picked index.</summary>
public sealed class ActionSheet : StackPanel
{
    public ActionSheet(IReadOnlyList<SheetAction> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        Margin = new Thickness(-16, 0, -16, 0);
        for (var i = 0; i < actions.Count; i++)
        {
            var index = i;
            var row = new ListRow
            {
                Title = actions[i].Title,
                Subtitle = actions[i].Subtitle,
                Icon = actions[i].Icon,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Classes = { "compact" }
            };
            row.Click += (_, _) => MobileApp.Sheets.Close(index);
            Children.Add(row);
        }
    }

    /// <summary>Shows the actions and returns the picked index, or null when the sheet was closed without one.</summary>
    public static async Task<int?> ShowAsync(string title, IReadOnlyList<SheetAction> actions)
    {
        var result = await MobileApp.Sheets.ShowAsync(new ActionSheet(actions), new SheetOptions { Title = title });
        return result as int?;
    }
}
