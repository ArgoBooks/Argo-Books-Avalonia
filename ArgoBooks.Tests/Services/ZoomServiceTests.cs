using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class ZoomServiceTests
{
    [Theory]
    [InlineData(100, 100)]
    [InlineData(125, 125)]
    [InlineData(400, 150)]
    [InlineData(10, 90)]
    [InlineData(120, 125)]
    public void Nearest_SnapsToAnOfferedLevel(int percent, int expected) =>
        Assert.Equal(expected, ZoomService.Nearest(percent));

    [Fact]
    public void ZoomInAndOut_StepThroughTheLevelsAndStopAtTheEnds()
    {
        var zoom = new ZoomService();

        zoom.ZoomIn();
        Assert.Equal(110, zoom.CurrentZoom);
        zoom.ZoomIn();
        zoom.ZoomIn();
        zoom.ZoomIn();
        Assert.Equal(150, zoom.CurrentZoom);

        zoom.Reset();
        zoom.ZoomOut();
        zoom.ZoomOut();
        Assert.Equal(90, zoom.CurrentZoom);
    }

    [Fact]
    public void SetZoom_RaisesChangedOnlyWhenTheZoomChanges()
    {
        var zoom = new ZoomService();
        var raised = 0;
        zoom.ZoomChanged += (_, _) => raised++;

        zoom.SetZoom(100);
        zoom.SetZoom(125);
        zoom.SetZoom(125);

        Assert.Equal(1, raised);
        Assert.Equal(1.25, zoom.Scale);
    }
}
