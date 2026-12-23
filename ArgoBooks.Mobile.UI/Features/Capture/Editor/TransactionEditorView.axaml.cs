using ArgoBooks.Mobile.UI.Features.Capture.Logic;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Capture.Editor;

public partial class TransactionEditorView : UserControl
{
    private TransactionEditorViewModel? _model;

    public TransactionEditorView()
    {
        AvaloniaXamlLoader.Load(this);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null)
            _model.JumpRequested -= OnJump;
        _model = DataContext as TransactionEditorViewModel;
        if (_model is not null)
            _model.JumpRequested += OnJump;
    }

    private void OnJump(object? sender, CaptureField field)
    {
        var target = field switch
        {
            CaptureField.Counterparty => "CounterpartyField",
            CaptureField.Date => "DateField",
            CaptureField.Total => _model?.IsReview == true ? "TotalField" : "HeroAmount",
            CaptureField.Tax => "TaxField",
            CaptureField.Items => "ItemsField",
            _ => null
        };
        if (target is not null && this.FindControl<Control>(target) is { } control)
            control.BringIntoView();
    }
}
