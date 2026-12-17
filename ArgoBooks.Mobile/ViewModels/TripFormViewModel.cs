using System;
using System.Globalization;
using System.Threading.Tasks;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Mobile;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.Mobile.ViewModels;

/// <summary>The Add trip form opened from the Capture tab; <see cref="TripForm"/> checks its fields.</summary>
public partial class TripFormViewModel : ViewModelBase
{
    private readonly string _unit;
    private readonly Func<CapturedTransaction, Task> _onSave;
    private readonly Action _onCancel;

    [ObservableProperty]
    private string _dateText;

    [ObservableProperty]
    private string _whereTo = string.Empty;

    [ObservableProperty]
    private string _purpose = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnitText))]
    private string _distanceText = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    /// <summary>The unit beside the distance box.</summary>
    public string UnitText => TripForm.UnitText(_unit, DistanceText, CultureInfo.CurrentCulture);

    public TripFormViewModel(string unit, Func<CapturedTransaction, Task> onSave, Action onCancel)
    {
        _unit = unit;
        _onSave = onSave ?? throw new ArgumentNullException(nameof(onSave));
        _onCancel = onCancel ?? throw new ArgumentNullException(nameof(onCancel));
        _dateText = DateTime.Today.ToString(ReviewFieldParser.DateFormat, CultureInfo.InvariantCulture);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var error = TripForm.Validate(DateText, WhereTo, Purpose, DistanceText, CultureInfo.CurrentCulture, out var trip);
        if (error != null || trip == null)
        {
            ErrorMessage = error ?? string.Empty;
            return;
        }

        ErrorMessage = string.Empty;
        IsBusy = true;
        try
        {
            await _onSave(trip);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel() => _onCancel();
}
