using ArgoBooks.Mobile.UI.Features.More;
using ArgoBooks.Mobile.UI.Features.SampleBooks;
using ArgoBooks.Mobile.UI.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Onboarding;

public enum OnboardingArt { Books, Private, Scan }

/// <summary>One onboarding screen: a picture, a headline and a sentence or two.</summary>
public sealed record OnboardingSlide(OnboardingArt Art, string Title, string Body)
{
    public bool IsBooks => Art == OnboardingArt.Books;

    public Avalonia.Media.Geometry? Icon => Art switch
    {
        OnboardingArt.Private => Icons.VerifiedUser,
        OnboardingArt.Scan => Icons.DocumentScanner,
        _ => null
    };
}

/// <summary>The first-run screens before pairing: what the app does, how it stays private, and scanning receipts.</summary>
public sealed partial class OnboardingViewModel : ObservableObject, IBackAware
{
    private readonly Action<string> _open;
    private readonly Func<Task> _explore;

    public OnboardingViewModel(Action<string>? open = null, Func<Task>? explore = null)
    {
        _open = open ?? (route => MobileApp.Navigator.Open(route));
        _explore = explore ?? (() => SampleBooksActions.ExploreAsync());
        Slides =
        [
            new(OnboardingArt.Books, "Your books, in your pocket".Translate(),
                "See what's coming in, who owes you and what's due, straight from Argo Books on your computer.".Translate()),
            new(OnboardingArt.Private, "Private by design".Translate(),
                "Only your computer and your phone hold the key to your books. Nobody else can read them, not even us.".Translate()),
            new(OnboardingArt.Scan, "Scan receipts as they happen".Translate(),
                "Snap a receipt, check the details and send it. It lands in your books the next time Argo Books opens on your computer.".Translate())
        ];
        UpdateDots();
    }

    public IReadOnlyList<OnboardingSlide> Slides { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLast), nameof(NextText))]
    public partial int Index { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<bool> Dots { get; private set; } = [];

    public bool IsLast => Index >= Slides.Count - 1;

    public string NextText => IsLast ? "Pair with your computer".Translate() : "Next".Translate();

    [RelayCommand]
    private void Next()
    {
        if (IsLast)
            _open(MoreRoutes.Pair);
        else
            Index++;
    }

    [RelayCommand]
    private void Skip() => _open(MoreRoutes.Pair);

    public string ExploreText => SampleBooksText.Explore;

    [RelayCommand]
    private Task ExploreAsync() => _explore();

    public bool OnBackRequested()
    {
        if (Index == 0)
            return false;
        Index--;
        return true;
    }

    partial void OnIndexChanged(int value)
    {
        var clamped = Math.Clamp(value, 0, Slides.Count - 1);
        if (clamped != value)
        {
            Index = clamped;
            return;
        }
        UpdateDots();
    }

    private void UpdateDots() => Dots = Slides.Select((_, i) => i == Index).ToList();
}
