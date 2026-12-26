using ArgoBooks.Mobile.UI.Features.Capture.Logic;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Capture.Editor;

/// <summary>One item on the receipt, as a row the user can change or remove.</summary>
public sealed partial class EditorLine : ObservableObject
{
    private CurrencyInfo _currency;

    public EditorLine(string description, decimal quantity, decimal unitPrice, double confidence, CurrencyInfo currency)
    {
        _currency = currency;
        Description = description;
        Quantity = quantity <= 0 ? 1 : quantity;
        UnitPrice = unitPrice;
        Confidence = confidence;
    }

    public static EditorLine From(ReadLine line, CurrencyInfo currency)
    {
        var quantity = line.Quantity <= 0 ? 1 : line.Quantity;
        var unit = line.UnitPrice > 0 ? line.UnitPrice : TaxMath.Round(line.Total / quantity);
        return new EditorLine(line.Description, quantity, unit, line.Confidence, currency);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial string Description { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Total), nameof(TotalText), nameof(Detail))]
    public partial decimal Quantity { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Total), nameof(TotalText), nameof(Detail))]
    public partial decimal UnitPrice { get; set; }

    /// <summary>How sure the read was of this line; a typed line is sure.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnsure))]
    public partial double Confidence { get; set; }

    /// <summary>The currency the line's amounts are written in, which follows the form's.</summary>
    public CurrencyInfo Currency
    {
        get => _currency;
        set
        {
            if (SetProperty(ref _currency, value))
            {
                OnPropertyChanged(nameof(TotalText));
                OnPropertyChanged(nameof(Detail));
            }
        }
    }

    public string Title => string.IsNullOrWhiteSpace(Description) ? "Item".Translate() : Description;

    public decimal Total => TaxMath.Round(Quantity * UnitPrice);

    public string TotalText => Money.Format(Total, currency: _currency);

    /// <summary>"2 × $3.95" when more than one, otherwise nothing.</summary>
    public string? Detail => Quantity == 1 ? null : $"{Quantity.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} \u00d7 {Money.Format(UnitPrice, currency: _currency)}";

    public bool IsUnsure => Confidence > 0 && Confidence < ReceiptChecks.NameThreshold;

    public ReadLine ToRead() => new() { Description = Description, Quantity = Quantity, UnitPrice = UnitPrice, Total = Total, Confidence = Confidence };
}
