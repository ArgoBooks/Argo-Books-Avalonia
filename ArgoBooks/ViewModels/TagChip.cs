using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// One customer tag as the list, the customer form and the filter show it: its name and colour.
/// </summary>
public partial class TagChip(string name, CustomerTagColor color) : ObservableObject
{
    public string Name { get; } = name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRed), nameof(IsYellow), nameof(IsGreen), nameof(IsBlue))]
    private CustomerTagColor _color = color;

    public bool IsRed => Color == CustomerTagColor.Red;
    public bool IsYellow => Color == CustomerTagColor.Yellow;
    public bool IsGreen => Color == CustomerTagColor.Green;
    public bool IsBlue => Color == CustomerTagColor.Blue;

    public static TagChip For(CompanySettings settings, string name) => new(name, CustomerTags.ColorOf(settings, name));

    [RelayCommand]
    private void ChooseColor(CustomerTagColor color) => Color = color;
}
