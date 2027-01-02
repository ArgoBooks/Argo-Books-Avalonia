using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Whether the plan includes the nonprofit pack, which is part of Premium, for the prompt each nonprofit page shows without it.</summary>
public partial class NonprofitPlan : ObservableObject, IDisposable
{
    public const string UpgradeSource = "nonprofit";

    public NonprofitPlan()
    {
        _showUpgradePrompt = !App.HasPremiumFeatures;
        App.PlanStatusChanged += OnPlanStatusChanged;
    }

    [ObservableProperty]
    private bool _showUpgradePrompt;

    private void OnPlanStatusChanged(object? sender, PlanStatusChangedEventArgs e) => ShowUpgradePrompt = !e.HasTrialFeatures;

    [RelayCommand]
    private static void Upgrade() => App.OpenUpgradeModal(UpgradeSource);

    /// <summary>True with Premium; otherwise opens the upgrade window and returns false.</summary>
    public static bool Allows()
    {
        if (App.HasPremiumFeatures)
            return true;
        App.OpenUpgradeModal(UpgradeSource);
        return false;
    }

    public void Dispose()
    {
        App.PlanStatusChanged -= OnPlanStatusChanged;
        GC.SuppressFinalize(this);
    }
}
