using Avalonia.Animation;
using Avalonia.Animation.Easings;

namespace ArgoBooks.Mobile.UI.Navigation;

/// <summary>The motion tokens; with animations off (reduced motion, the screenshot tool) every transition is null.</summary>
public static class Motion
{
    public static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(100);
    public static readonly TimeSpan Short = TimeSpan.FromMilliseconds(150);
    public static readonly TimeSpan Medium = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan Exit = TimeSpan.FromMilliseconds(200);
    public static readonly TimeSpan Long = TimeSpan.FromMilliseconds(350);

    public static readonly Easing Standard = new SplineEasing(0.2, 0, 0, 1);
    public static readonly Easing Decelerate = new SplineEasing(0.05, 0.7, 0.1, 1);
    public static readonly Easing Accelerate = new SplineEasing(0.3, 0, 0.8, 0.15);

    public static bool Enabled => MobileApp.AnimationsEnabled;

    public static IPageTransition? Push => Enabled
        ? new PageSlide(Medium, PageSlide.SlideAxis.Horizontal) { SlideInEasing = Standard, SlideOutEasing = Standard }
        : null;

    public static IPageTransition? Rise => Enabled
        ? new PageSlide(Long, PageSlide.SlideAxis.Vertical) { SlideInEasing = Decelerate, SlideOutEasing = Accelerate }
        : null;

    public static IPageTransition? Fade => Enabled ? new CrossFade(Short) : null;
}
