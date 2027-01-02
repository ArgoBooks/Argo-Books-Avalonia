using System.Reflection;
using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Features.More;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.ViewModels;
using Xunit;
using Xunit.Sdk;

namespace ArgoBooks.Mobile.Tests.UI;

/// <summary>Every screen test, run one at a time because the screens share the app's display settings, clock, books and UI thread.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PhoneUi : ICollectionFixture<PhoneUiPlatform>
{
    public const string Name = "Phone UI";
}

/// <summary>Starts Avalonia without a window before the first screen test, so view models can hand out icons.</summary>
public sealed class PhoneUiPlatform
{
    public PhoneUiPlatform() => HeadlessAvalonia.Ensure();
}

/// <summary>Puts the app-wide state back after each test, so no test sees the currency, clock or books another one set.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class FreshPhoneUiAttribute : BeforeAfterTestAttribute
{
    public override void After(MethodInfo methodUnderTest)
    {
        var display = DisplaySettings.Current;
        display.Currency = CurrencyInfo.Default;
        display.HideAmounts = false;
        display.DayFirst = true;
        MobileApp.Clock = SystemClock.Instance;
        MobileApp.Hub = null;
        AppLock.Stop();
        MobileApp.Detach();
        UiThread.Post = action => action();
    }
}
