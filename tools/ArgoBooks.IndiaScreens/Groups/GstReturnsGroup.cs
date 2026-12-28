using ArgoBooks.Modals;

namespace ArgoBooks.IndiaScreens;

/// <summary>S14 to S24: the GST Returns page and every return window.</summary>
internal sealed class GstReturnsGroup : IScreenGroup
{
    public void Register(ScreenList screens)
    {
        screens.Add("S23-due-dates", "Due dates, the next 60 days", context =>
        {
            context.AddModals(new DueDatesModal { DataContext = context.Sample });
            context.Sample.IsDueDatesOpen = true;
        });
    }
}
