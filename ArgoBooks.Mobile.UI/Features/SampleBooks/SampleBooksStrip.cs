using ArgoBooks.Mobile.UI.Shell;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.SampleBooks;

/// <summary>The bar across the top of every screen while the sample books are open, saying so, with the way out.</summary>
public sealed class SampleBooksStrip : Border
{
    public SampleBooksStrip()
    {
        var icon = new PathIcon { Data = Icons.InfoOutline, Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center };
        icon.Bind(TemplatedControl.ForegroundProperty, this.GetResourceObservable("OnInverseBrush"));

        var title = new TextBlock { Text = SampleBooksText.StripTitle, Classes = { "callout", "semibold" } };
        var body = new TextBlock { Text = SampleBooksText.StripBody, Classes = { "caption" }, TextWrapping = TextWrapping.Wrap };
        title.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("OnInverseBrush"));
        body.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("OnInverseBrush"));
        var words = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { title, body } };

        Leave = new Button { Content = SampleBooksText.Leave, VerticalAlignment = VerticalAlignment.Center };
        Leave.Bind(Button.ThemeProperty, this.GetResourceObservable("SnackbarActionButton"));
        Leave.Click += (_, _) => _ = SampleBooksActions.LeaveAsync();

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12, Margin = new Thickness(16, 8, 4, 8) };
        Grid.SetColumn(words, 1);
        Grid.SetColumn(Leave, 2);
        row.Children.Add(icon);
        row.Children.Add(words);
        row.Children.Add(Leave);

        Child = new SafeAreaDecorator { Edges = SafeEdges.Top | SafeEdges.Left | SafeEdges.Right, Child = row };
        this.Bind(BackgroundProperty, this.GetResourceObservable("InverseSurfaceBrush"));
        IsVisible = false;
    }

    public Button Leave { get; }
}
