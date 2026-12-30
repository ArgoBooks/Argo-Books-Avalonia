using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.Kernel;
using LiveChartsCore.Kernel.Sketches;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace ArgoBooks.Services;

/// <summary>
/// A line or area drawn in one color above zero and another below it, the way the
/// column chart colors profit and loss bars.
/// </summary>
internal sealed class SignedLineSeries : LineSeries<ObservablePoint>
{
    private readonly ZeroCrossingPaints _paints;

    public SignedLineSeries(SKColor aboveZero, SKColor belowZero, bool filled)
    {
        _paints = new ZeroCrossingPaints(aboveZero, belowZero, filled);
        Fill = null;
        GeometryFill = _paints.DotFill;
        GeometryStroke = _paints.DotStroke;
    }

    public override void Invalidate(Chart chart)
    {
        _paints.MoveToZero(this, chart);
        base.Invalidate(chart);
    }

    protected override void OnPointCreated(ChartPoint chartPoint)
    {
        _paints.ColorDot(chartPoint);
        base.OnPointCreated(chartPoint);
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        // The base class raises changes while it is being built, before the paints exist.
        if (_paints?.IsSwapping != true)
            base.OnPropertyChanged(propertyName);
    }
}

/// <summary>
/// A step line drawn in one color above zero and another below it, the way the
/// column chart colors profit and loss bars.
/// </summary>
internal sealed class SignedStepLineSeries : StepLineSeries<ObservablePoint>
{
    private readonly ZeroCrossingPaints _paints;

    public SignedStepLineSeries(SKColor aboveZero, SKColor belowZero)
    {
        _paints = new ZeroCrossingPaints(aboveZero, belowZero, filled: false);
        Fill = null;
        GeometryFill = _paints.DotFill;
        GeometryStroke = _paints.DotStroke;
    }

    public override void Invalidate(Chart chart)
    {
        _paints.MoveToZero(this, chart);
        base.Invalidate(chart);
    }

    protected override void OnPointCreated(ChartPoint chartPoint)
    {
        _paints.ColorDot(chartPoint);
        base.OnPointCreated(chartPoint);
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        // The base class raises changes while it is being built, before the paints exist.
        if (_paints?.IsSwapping != true)
            base.OnPropertyChanged(propertyName);
    }
}

/// <summary>
/// The paints of a line that changes color where it crosses zero.
/// </summary>
internal sealed class ZeroCrossingPaints(SKColor aboveZero, SKColor belowZero, bool filled)
{
    private const byte AreaAlpha = 80;
    private const float LineThickness = 2;

    private readonly SolidColorPaint _belowDotFill = new(belowZero);
    private readonly SolidColorPaint _belowDotStroke = new(belowZero, LineThickness);
    private float _zeroAt = float.NaN;

    public SolidColorPaint DotFill { get; } = new(aboveZero);

    public SolidColorPaint DotStroke { get; } = new(aboveZero, LineThickness);

    /// <summary>
    /// True while a layout replaces the line's paints. That layout draws the new ones,
    /// so the series keeps the change from asking the chart for another layout.
    /// </summary>
    public bool IsSwapping { get; private set; }

    /// <summary>
    /// Puts the change of color where zero now sits on the value axis. Called before the
    /// series lays out its points, so zooming, panning, resizing and new data all move it.
    /// </summary>
    public void MoveToZero<TSeries>(TSeries series, Chart chart) where TSeries : ICartesianSeries, IStrokedAndFilled
    {
        var engine = (CartesianChartEngine)chart;
        var height = engine.DrawMarginSize.Height;
        if (height <= 0) return;

        var zeroPixel = engine.GetYAxis(series).GetNextScaler(engine).ToPixels(0);
        var zeroAt = Math.Clamp((zeroPixel - engine.DrawMarginLocation.Y) / height, 0f, 1f);
        if (Math.Abs(zeroAt - _zeroAt) < 0.001f) return;
        _zeroAt = zeroAt;

        // A gradient's stops are fixed once it is made, so moving the change of color takes a new one.
        IsSwapping = true;
        series.Stroke = Gradient(zeroAt, byte.MaxValue, LineThickness);
        if (filled)
            series.Fill = Gradient(zeroAt, AreaAlpha, 0);
        IsSwapping = false;
    }

    /// <summary>
    /// Gives a point below zero a dot in the color for below zero, which its tooltip shows too.
    /// </summary>
    public void ColorDot(ChartPoint point)
    {
        if (point.Coordinate.PrimaryValue >= 0 || point.Context.Visual is not { } dot) return;

        dot.Fill = _belowDotFill;
        dot.Stroke = _belowDotStroke;
        dot.StrokeThickness = LineThickness;
    }

    // The gradient runs from the top of the plot area to the bottom, so two stops at zero's share of that height switch the color exactly on the zero line.
    private LinearGradientPaint Gradient(float zeroAt, byte alpha, float thickness)
    {
        var above = aboveZero.WithAlpha(alpha);
        var below = belowZero.WithAlpha(alpha);
        return new LinearGradientPaint([above, above, below, below], new SKPoint(0.5f, 0), new SKPoint(0.5f, 1), [0, zeroAt, zeroAt, 1])
        {
            StrokeThickness = thickness
        };
    }
}
