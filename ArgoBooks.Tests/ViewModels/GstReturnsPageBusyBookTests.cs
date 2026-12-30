using System.Diagnostics;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Tests.Services.India;
using ArgoBooks.ViewModels;
using Xunit;
using Sample = ArgoBooks.Tests.Services.India.GstReturnListTests;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>How long the GST Returns page takes to open on a busy book.</summary>
public class GstReturnsPageBusyBookTests : ModalViewModelTestBase
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(2);

    private static TimeSpan TimeToOpen(CompanyData data, DateTime today, Func<GstReturnsPageViewModel, bool> shows)
    {
        var time = Stopwatch.StartNew();
        var page = new GstReturnsPageViewModel(() => data, () => today, Sample.Rules, new GstReturnBooks());
        time.Stop();
        page.Cleanup();
        Assert.True(shows(page));
        return time.Elapsed;
    }

    [Fact(DisplayName = "The GST Returns page opens on a busy book in under 2 seconds")]
    [Trait("Category", "Performance")]
    public void BusyBook_OpensInUnderTwoSeconds()
    {
        // The small book runs the code once first, so the time is the page's own work and not compiling it.
        TimeToOpen(Sample.December(), Sample.Today, p => p.HasRows);
        var data = GstBusyBooks.Build();
        var reg = GstBusyBooks.Reg(data);

        // A slow moment on a busy machine gets two more tries, each pairing every GSTR-2B again as the first open does.
        var best = TimeSpan.MaxValue;
        for (int attempt = 0; attempt < 3 && best >= Budget; attempt++)
        {
            if (attempt > 0)
            {
                var imported = data.Gstr2bStatements;
                data.Gstr2bStatements = imported!.Skip(1).ToList();
                Gstr2bMatching.MatchesOf(data, reg);
                data.Gstr2bStatements = imported;
            }

            var time = TimeToOpen(data, GstBusyBooks.Today, p => p.Rows.Count > 20);
            if (time < best)
                best = time;
        }

        Assert.True(best < Budget, $"The page took {best.TotalMilliseconds:0} ms to open.");
    }
}
