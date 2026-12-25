using System.ComponentModel;
using System.Windows.Input;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Features.Capture.Editor;
using ArgoBooks.Mobile.UI.Features.Capture.Photos;
using ArgoBooks.Mobile.UI.Features.Capture.Reading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Spinner = ArgoBooks.Mobile.UI.Controls.Spinner;

namespace ArgoBooks.Mobile.UI.Features.Capture.Flow;

/// <summary>The full-screen capture flow: the receipt stays on screen through reading, problems and review.</summary>
public sealed class CaptureFlowPage : DetailPage
{
    private readonly CaptureFlowViewModel _model;
    private readonly Button _discard;
    private TransactionEditorViewModel? _editor;
    private Button? _save;
    private TextBlock? _why;
    private ScrollViewer? _formScroll;

    public CaptureFlowPage(CaptureFlowViewModel model)
    {
        _model = model;
        DataContext = model;
        ShowClose = true;
        ScrollContent = false;
        BackCommand = model.CloseCommand;

        _discard = new Button { IsVisible = false };
        _discard.Bind(ThemeProperty, _discard.GetResourceObservable("IconButton"));
        ButtonAssist.SetIcon(_discard, Icons.DeleteOutline);
        ToolTip.SetTip(_discard, Strings.Discard);
        _discard.Click += (_, _) => Run(model.DiscardCommand);
        Actions = _discard;

        model.PropertyChanged += OnModelChanged;
        Rebuild();
    }

    public CaptureFlowViewModel Model => _model;

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(CaptureFlowViewModel.Stage):
            case nameof(CaptureFlowViewModel.Editor):
            case nameof(CaptureFlowViewModel.ImportFiles):
            case nameof(CaptureFlowViewModel.SeenText):
            case nameof(CaptureFlowViewModel.AttachTarget):
            case nameof(CaptureFlowViewModel.ReadsLeftText):
                Rebuild();
                break;
            case nameof(CaptureFlowViewModel.Title):
                Title = _model.Title;
                break;
            case nameof(CaptureFlowViewModel.CanDiscard):
                _discard.IsVisible = ShowDiscard;
                break;
        }
    }

    private bool ShowDiscard => _model.CanDiscard && _model.Stage is not (CaptureStage.ImportChoice or CaptureStage.Starting);

    private void Rebuild()
    {
        Title = _model.Title;
        _discard.IsVisible = ShowDiscard;
        WatchEditor(_model.Stage == CaptureStage.Review ? _model.Editor : null);

        switch (_model.Stage)
        {
            case CaptureStage.Review when _model.Editor is { } editor:
                Content = ReviewBody(editor);
                Footer = SaveBar(editor);
                break;
            case CaptureStage.ImportChoice:
                Content = ImportBody();
                Footer = Buttons((Strings.ReadNow, _model.ReadNowCommand));
                break;
            case CaptureStage.Unavailable:
                Content = Problem();
                Footer = Buttons((Strings.ImportPhoto, _model.ImportInsteadCommand));
                break;
            case CaptureStage.Locked:
                Content = Problem();
                Footer = Buttons((Strings.ChooseAnotherFile, _model.ImportInsteadCommand));
                break;
            case CaptureStage.Nothing:
                Content = Problem();
                Footer = Buttons((Strings.Close, _model.CloseCommand));
                break;
            case CaptureStage.Starting:
                Content = new Spinner { Width = 32, Height = 32, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                Footer = null;
                break;
            default:
                Content = PhotoStage();
                Footer = StageButtons();
                break;
        }
    }

    private Control ReviewBody(TransactionEditorViewModel editor)
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("44*,56*") };
        var photos = new ReceiptPhotos
        {
            Files = _model.Files,
            AddPartCommand = _model.AddPartCommand,
            Margin = new Thickness(16, 4, 16, 0),
            MinHeight = 200
        };
        grid.Children.Add(photos);

        var form = new TransactionEditorView { DataContext = editor };
        var scroll = _formScroll = new ScrollViewer
        {
            Content = form,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
        };
        var divider = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top };
        divider.Bind(Border.BackgroundProperty, divider.GetResourceObservable("DividerBrush"));
        var lower = new Panel();
        lower.Children.Add(scroll);
        lower.Children.Add(divider);
        Grid.SetRow(lower, 1);
        grid.Children.Add(lower);
        return grid;
    }

    private Control SaveBar(TransactionEditorViewModel editor)
    {
        _save = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        _save.Bind(ThemeProperty, _save.GetResourceObservable("PrimaryButton"));
        _save.Click += (_, _) => Run(editor.SaveCommand);
        _why = TransactionPage.SaveReason();
        UpdateSave(editor);
        return new StackPanel { Spacing = 8, Children = { _why, _save } };
    }

    private void UpdateSave(TransactionEditorViewModel editor)
    {
        if (_save is null)
            return;
        _save.Content = editor.SaveText;
        _save.IsEnabled = editor.CanSave;
        ButtonAssist.SetIsBusy(_save, editor.IsSaving);
        if (_why is not null)
        {
            _why.Text = editor.SaveBlockedText;
            _why.IsVisible = editor.SaveBlockedText is not null;
        }
    }

    private void WatchEditor(TransactionEditorViewModel? editor)
    {
        if (ReferenceEquals(editor, _editor))
            return;
        if (_editor is not null)
            _editor.PropertyChanged -= OnEditorChanged;
        _editor = editor;
        if (_editor is not null)
            _editor.PropertyChanged += OnEditorChanged;
    }

    private void OnEditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_editor is null)
            return;
        if (e.PropertyName is nameof(TransactionEditorViewModel.CanSave) or nameof(TransactionEditorViewModel.SaveText) or nameof(TransactionEditorViewModel.IsSaving)
            or nameof(TransactionEditorViewModel.SaveBlockedText))
            UpdateSave(_editor);
        else if (e.PropertyName == nameof(TransactionEditorViewModel.Title))
            Title = _model.Title;
    }

    /// <summary>The receipt fills the top of the screen and a card below says what is happening with it.</summary>
    private Control PhotoStage()
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        var photos = new ReceiptPhotos
        {
            Files = _model.Files,
            ShowBar = _model.Files.Count > 1,
            Margin = new Thickness(16, 4, 16, 8)
        };
        grid.Children.Add(photos);

        var card = new Border { Margin = new Thickness(16, 0, 16, 16), Padding = new Thickness(16), Child = StatusContent() };
        card.Classes.Add("card");
        Grid.SetRow(card, 1);
        grid.Children.Add(card);
        return grid;
    }

    private Control StatusContent()
    {
        var stack = new StackPanel { Spacing = 6 };
        switch (_model.Stage)
        {
            case CaptureStage.Reading:
            {
                var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
                var spinner = new Spinner { Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Center };
                spinner.Bind(Spinner.ForegroundProperty, spinner.GetResourceObservable("PrimaryBrush"));
                head.Children.Add(spinner);
                head.Children.Add(Text(Strings.Reading, "body-strong"));
                stack.Children.Add(head);
                stack.Children.Add(Text(Strings.ReadingHint, "callout secondary"));
                break;
            }
            case CaptureStage.Attach:
            {
                stack.Children.Add(Text(Strings.AttachTo, "caption semibold secondary"));
                if (_model.AttachTarget is not null)
                {
                    var row = new ListRow
                    {
                        Title = _model.AttachTitle,
                        Subtitle = _model.AttachDetail,
                        ValueText = _model.AttachAmount,
                        LeadingName = _model.AttachTitle,
                        Margin = new Thickness(-16, 0),
                        IsHitTestVisible = false
                    };
                    row.Classes.Add("compact");
                    stack.Children.Add(row);
                }
                else
                    stack.Children.Add(Text(Strings.AttachMissing, "callout secondary"));
                break;
            }
            case CaptureStage.SeenBefore:
                stack.Children.Add(Head(Icons.ContentCopy, _model.SeenText ?? string.Empty, "warning"));
                stack.Children.Add(Text(Strings.SeenText, "callout secondary"));
                break;
            default:
                stack.Children.Add(Head(_model.ProblemIcon, _model.ProblemTitle ?? string.Empty, null));
                stack.Children.Add(Text(_model.ProblemText ?? string.Empty, "callout secondary"));
                if (_model.Stage is not (CaptureStage.Offline or CaptureStage.LimitReached))
                    stack.Children.Add(Text(Strings.PhotoIsSafe, "caption tertiary"));
                break;
        }
        if (_model.ReadsLeftText is { } left && _model.Stage is CaptureStage.Reading)
            stack.Children.Add(Text(left, "caption tertiary"));
        return stack;
    }

    private Control? StageButtons() => _model.Stage switch
    {
        CaptureStage.Reading => Buttons((Strings.TypeItIn, _model.TypeItInCommand, "TextButton")),
        CaptureStage.Offline or CaptureStage.LimitReached => Buttons((Strings.TypeItIn, _model.TypeItInCommand), (Strings.FinishLater, _model.FinishLaterCommand, "OutlineButton")),
        CaptureStage.NotAReceipt => Buttons((Strings.ScanAgain, _model.ScanAgainCommand), (Strings.TypeItIn, _model.TypeItInCommand, "OutlineButton")),
        CaptureStage.TryAgain => Buttons((Strings.TryAgain, _model.TryAgainCommand), (Strings.TypeItIn, _model.TypeItInCommand, "OutlineButton"),
            (Strings.FinishLater, _model.FinishLaterCommand, "TextButton")),
        CaptureStage.SeenBefore => Buttons((Strings.Open, _model.OpenSeenCommand), (Strings.AddAnyway, _model.AddAnywayCommand, "OutlineButton")),
        CaptureStage.Attach => Buttons((Strings.Attach, _model.AttachCommand)),
        _ => null
    };

    private Control ImportBody()
    {
        var stack = new StackPanel { Spacing = 16, Margin = new Thickness(16, 8, 16, 24) };
        stack.Children.Add(Text(_model.ImportTitle, "title3"));

        var tiles = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var file in _model.ImportFiles)
            tiles.Children.Add(Thumbnail(file));
        stack.Children.Add(tiles);

        if (_model.CanCombine)
        {
            var group = new StackPanel { Spacing = 8 };
            group.Children.Add(Text(Strings.TheseAre, "caption semibold secondary"));
            var modes = new SegmentedControl { Items = _model.ImportModes, SelectedIndex = _model.ImportModeIndex };
            var hint = Text(ImportHint(), "caption secondary");
            modes.PropertyChanged += (_, e) =>
            {
                if (e.Property != SegmentedControl.SelectedIndexProperty)
                    return;
                _model.ImportModeIndex = modes.SelectedIndex;
                hint.Text = ImportHint();
            };
            group.Children.Add(modes);
            group.Children.Add(hint);
            stack.Children.Add(group);
        }

        var company = new StackPanel { Spacing = 4 };
        company.Children.Add(Text(_model.CompanyLine, "callout secondary"));
        if (_model.ReadsLeftText is { } left)
            company.Children.Add(Text(left, "caption tertiary"));
        stack.Children.Add(company);

        return new ScrollViewer { Content = stack, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
    }

    private string ImportHint() => _model.ImportModeIndex == 1 ? Strings.PagesHint : Strings.SeparateHint;

    private static Control Thumbnail(string file)
    {
        var tile = new Border
        {
            Width = 100,
            Height = 132,
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 10, 10)
        };
        tile.Bind(Border.BackgroundProperty, tile.GetResourceObservable("FillSubtleBrush"));
        tile.Bind(Border.BorderBrushProperty, tile.GetResourceObservable("DividerBrush"));
        if (ReadingCopy.IsPdf(file))
        {
            var pdf = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            pdf.Children.Add(new IconTile { Icon = Icons.Description, Size = 40, IconSize = 22, Tint = -1, HorizontalAlignment = HorizontalAlignment.Center });
            pdf.Children.Add(Text("PDF", "caption secondary", HorizontalAlignment.Center));
            tile.Child = pdf;
            return tile;
        }
        // The whole page shows, so the tile tells one receipt from another at a glance.
        var image = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(6), Source = PhotoLoader.Cached(file, 300) };
        if (image.Source is null)
        {
            _ = PhotoLoader.LoadAsync(file, 300).ContinueWith(t =>
            {
                if (t.Result is { } bitmap)
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => image.Source = bitmap);
            }, TaskScheduler.Default);
        }
        tile.Child = image;
        return tile;
    }

    private Control Problem()
    {
        return new EmptyState
        {
            Icon = _model.ProblemIcon,
            Title = _model.ProblemTitle,
            Message = _model.ProblemText,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(24, 0)
        };
    }

    private static Control Head(Geometry? icon, string title, string? tone)
    {
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        if (icon is not null)
        {
            var path = new PathIcon { Data = icon, Width = 22, Height = 22, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top };
            path.Bind(PathIcon.ForegroundProperty, path.GetResourceObservable(tone == "warning" ? "WarningFgBrush" : "TextSecondaryBrush"));
            head.Children.Add(path);
        }
        var text = Text(title, "body-strong");
        Grid.SetColumn(text, 1);
        head.Children.Add(text);
        return head;
    }

    private static TextBlock Text(string text, string classes, HorizontalAlignment align = HorizontalAlignment.Stretch)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = align };
        foreach (var c in classes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            block.Classes.Add(c);
        return block;
    }

    private static Control Buttons(params (string Text, ICommand Command, string Theme)[] buttons)
    {
        var stack = new StackPanel { Spacing = 8 };
        foreach (var (text, command, theme) in buttons)
        {
            var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
            button.Bind(ThemeProperty, button.GetResourceObservable(theme));
            button.Click += (_, _) => Run(command);
            stack.Children.Add(button);
        }
        return stack;
    }

    private static Control Buttons((string Text, ICommand Command) first, params (string Text, ICommand Command, string Theme)[] rest) =>
        Buttons([(first.Text, first.Command, "PrimaryButton"), .. rest]);

    /// <summary>For the renderer: scrolls the form down once it has been laid out, to show its lower fields.</summary>
    internal void ScrollFormForPreview(double offset)
    {
        if (_formScroll is not { } scroll)
            return;
        void Once(object? sender, EventArgs e)
        {
            if (scroll.Extent.Height <= 0)
                return;
            scroll.LayoutUpdated -= Once;
            scroll.Offset = new Vector(0, Math.Min(offset, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
        }
        scroll.LayoutUpdated += Once;
    }

    private static void Run(ICommand command)
    {
        if (command.CanExecute(null))
            command.Execute(null);
    }
}
