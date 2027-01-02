using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Onboarding;

public partial class OnboardingPage : UserControl
{
    public OnboardingPage() : this(new OnboardingViewModel())
    {
    }

    public OnboardingPage(OnboardingViewModel model)
    {
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
    }
}
