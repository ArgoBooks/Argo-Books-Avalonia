using System.ComponentModel;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Navigation;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

public partial class TransactionDetailPage : DetailPage
{
    private readonly Control? _footer;

    public TransactionDetailPage() : this(new TransactionDetailViewModel(string.Empty, false))
    {
    }

    public TransactionDetailPage(TransactionDetailViewModel model)
    {
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
        _footer = Footer as Control;
        UpdateFooter();
        model.PropertyChanged += OnModelChanged;
    }

    public TransactionDetailViewModel Model => (TransactionDetailViewModel)DataContext!;

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TransactionDetailViewModel.ShowFooter) or nameof(TransactionDetailViewModel.State))
            UpdateFooter();
    }

    // The sticky bar shows only when there is something to do, since an empty bar still takes its height.
    private void UpdateFooter() => Footer = Model.ShowFooter ? _footer : null;

    internal static TransactionDetailPage ForTransaction(RouteRequest request) => new(TransactionDetailViewModel.ForTransaction(request));

    internal static TransactionDetailPage ForPending(RouteRequest request) => new(TransactionDetailViewModel.ForPending(request));
}
