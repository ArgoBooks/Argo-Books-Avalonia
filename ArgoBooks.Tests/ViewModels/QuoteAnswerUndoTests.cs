using System.Reflection;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// Recording a customer's answer to a quote by hand, then undoing and redoing it.
/// </summary>
public class QuoteAnswerUndoTests : ModalViewModelTestBase
{
    [Fact]
    public void RedoingAnAcceptedAnswer_PutsTheAnswerTimeBack()
    {
        var quote = new Quote { Id = "QUO-1", QuoteNumber = "QUO-1", Status = QuoteStatus.Sent, SentAt = DateTime.UtcNow.AddDays(-2) };
        Company.Quotes.Add(quote);

        AnswerEachDialogWithPrimary(() => new QuotesPageViewModel().MarkAcceptedCommand
            .Execute(new QuoteDisplayItem { Id = "QUO-1", QuoteNumber = "QUO-1" }));
        var answeredAt = quote.RespondedAt;
        Assert.Equal(QuoteStatus.Accepted, quote.Status);
        Assert.NotNull(answeredAt);

        Undo();
        Assert.Null(quote.RespondedAt);

        Redo();
        Assert.Equal((QuoteStatus.Accepted, answeredAt), (quote.Status, quote.RespondedAt));
    }

    private static void AnswerEachDialogWithPrimary(Action start)
    {
        var dialog = new ConfirmationDialogViewModel();
        var priorDialog = ConfirmationDialogProperty.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        // With no context, the await resumes inline as soon as the dialog is answered.
        SynchronizationContext.SetSynchronizationContext(null);
        ConfirmationDialogProperty.SetValue(null, dialog);
        try
        {
            start();
            for (var answered = 0; answered < 3 && dialog.IsOpen; answered++)
                dialog.PrimaryActionCommand.Execute(null);
        }
        finally
        {
            ConfirmationDialogProperty.SetValue(null, priorDialog);
            SynchronizationContext.SetSynchronizationContext(priorContext);
        }
    }

    private static readonly PropertyInfo ConfirmationDialogProperty =
        typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;
}
