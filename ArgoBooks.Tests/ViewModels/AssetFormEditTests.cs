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
}
