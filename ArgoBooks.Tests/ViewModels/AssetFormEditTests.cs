using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// Saving an asset from the Add/Edit Asset form.
/// </summary>
public class AssetFormEditTests : ModalViewModelTestBase
{
    [Fact]
    public void EditingAnImportedAsset_KeepsItsDepreciationFromThePurchaseDate()
    {
        var asset = new FixedAsset
        {
            Id = "AST-001",
            Name = "Delivery van",
            Type = AssetType.Vehicle,
            PurchaseDate = new DateTime(2019, 3, 1),
            Cost = 12000m,
            Currency = "USD",
            Method = DepreciationMethod.StraightLine,
            UsefulLifeYears = 10,
            CreatedAt = DateTime.UtcNow
        };
        Company.Assets.Add(asset);
        var depreciatedBefore = AssetDepreciation.AccumulatedAsOf(asset, DateTime.Today);
        var vm = new AssetModalsViewModel();

        vm.OpenEditModal(new AssetDisplayItem { Id = "AST-001" });
        Assert.False(vm.ShowPriorDepreciation);
        vm.ModalNotes = "Kept in the north lot";
        vm.SaveFormCommand.Execute(null);

        Assert.Null(asset.TrackedFrom);
        Assert.Equal("Kept in the north lot", asset.Notes);
        Assert.Equal(depreciatedBefore, AssetDepreciation.AccumulatedAsOf(asset, DateTime.Today));
    }

    [Fact]
    public void MovingAnAssetsPurchaseDateBeforeTheYearItWasAdded_AsksForEarlierDepreciation()
    {
        var added = new DateTime(DateTime.Today.Year, 1, 15, 12, 0, 0, DateTimeKind.Utc);
        var asset = new FixedAsset
        {
            Id = "AST-001",
            Name = "Delivery van",
            Type = AssetType.Vehicle,
            PurchaseDate = added.Date,
            Cost = 12000m,
            Currency = "USD",
            Method = DepreciationMethod.StraightLine,
            UsefulLifeYears = 10,
            CreatedAt = added
        };
        Company.Assets.Add(asset);
        var vm = new AssetModalsViewModel();

        vm.OpenEditModal(new AssetDisplayItem { Id = "AST-001" });
        vm.ModalPurchaseDate = new DateTimeOffset(added.Date.AddYears(-4));
        Assert.True(vm.ShowPriorDepreciation);
        vm.ModalPriorDepreciation = 4000m;
        vm.SaveFormCommand.Execute(null);

        Assert.Equal(new DateTime(DateTime.Today.Year, 1, 1), asset.TrackedFrom);
        Assert.Equal(4000m, asset.PriorDepreciation);
    }
}
