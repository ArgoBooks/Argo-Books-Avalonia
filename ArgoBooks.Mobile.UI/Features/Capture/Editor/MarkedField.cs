using ArgoBooks.Mobile.UI.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.Capture.Editor;

/// <summary>A labelled field with the review marks: an amber Check or red Needed pill by the label, and the line under it that says what to look at.</summary>
public sealed class MarkedField : ContentControl
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<MarkedField, string?>(nameof(Label));

    public static readonly StyledProperty<FieldState?> StateProperty =
        AvaloniaProperty.Register<MarkedField, FieldState?>(nameof(State));

    public static readonly StyledProperty<string?> HelperProperty =
        AvaloniaProperty.Register<MarkedField, string?>(nameof(Helper));

    public static readonly StyledProperty<bool> IsRequiredProperty =
        AvaloniaProperty.Register<MarkedField, bool>(nameof(IsRequired));

    private readonly TextBlock _label = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly StatusPill _pill = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly TextBlock _helper = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), IsVisible = false };
    private readonly PathIcon _messageIcon = new() { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 6, 0) };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap };
    private readonly DockPanel _messageRow = new() { Margin = new Thickness(0, 6, 0, 0), IsVisible = false };

    public MarkedField()
    {
        _label.Classes.AddRange(["caption", "semibold", "secondary"]);
        _helper.Classes.AddRange(["caption", "secondary"]);
        _message.Classes.Add("caption");
        DockPanel.SetDock(_messageIcon, Dock.Left);
        _messageRow.Children.Add(_messageIcon);
        _messageRow.Children.Add(_message);
        HorizontalContentAlignment = HorizontalAlignment.Stretch;

        Template = new FuncControlTemplate<MarkedField>((field, scope) =>
        {
            foreach (var part in new Control[] { _label, _pill, _helper, _messageRow })
                (part.Parent as Panel)?.Children.Remove(part);
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 6), MinHeight = 22 };
            header.Children.Add(_label);
            Grid.SetColumn(_pill, 1);
            header.Children.Add(_pill);
            var presenter = new ContentPresenter { Name = "PART_ContentPresenter", HorizontalContentAlignment = HorizontalAlignment.Stretch };
            presenter[!ContentPresenter.ContentProperty] = field[!ContentProperty];
            presenter[!ContentPresenter.ContentTemplateProperty] = field[!ContentTemplateProperty];
            return new StackPanel { Children = { header, presenter, _helper, _messageRow } };
        });
    }

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public FieldState? State
    {
        get => GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public string? Helper
    {
        get => GetValue(HelperProperty);
        set => SetValue(HelperProperty, value);
    }

    /// <summary>Puts a * after the label, for a field the form can't be added without.</summary>
    public bool IsRequired
    {
        get => GetValue(IsRequiredProperty);
        set => SetValue(IsRequiredProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LabelProperty || change.Property == IsRequiredProperty)
            _label.Text = IsRequired ? Label + Strings.RequiredMark : Label;
        else if (change.Property == StateProperty)
        {
            if (change.OldValue is FieldState old)
                old.PropertyChanged -= OnStateChanged;
            if (change.NewValue is FieldState state)
                state.PropertyChanged += OnStateChanged;
            Update();
        }
        else if (change.Property == HelperProperty)
            Update();
    }

    private void OnStateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Update();

    private void Update()
    {
        var state = State;
        var marked = state is { HasMark: true };
        _pill.IsVisible = marked;
        if (marked)
        {
            _pill.Text = state!.MarkText;
            _pill.Kind = state.MarkKind;
        }
        var hasMessage = state is { HasMessage: true };
        _messageRow.IsVisible = hasMessage;
        if (hasMessage)
        {
            _message.Text = state!.Message;
            var needed = state.IsNeeded;
            _message.Classes.Set("critical", needed);
            _message.Classes.Set("warning", !needed);
            _messageIcon.Data = needed ? Icons.ErrorOutline : Icons.WarningOutline;
            _messageIcon.Bind(PathIcon.ForegroundProperty, _messageIcon.GetResourceObservable(needed ? "CriticalTextBrush" : "WarningTextBrush"));
        }
        _helper.Text = Helper;
        _helper.IsVisible = !hasMessage && !string.IsNullOrEmpty(Helper);
        PseudoClasses.Set(":check", state is { IsCheck: true });
        PseudoClasses.Set(":needed", state is { IsNeeded: true });
    }
}
