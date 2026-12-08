using ArgoBooks.Core.Models.Entities;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class LocationsModalsViewModelTests : ModalViewModelTestBase
{
    private static void Add(LocationsModalsViewModel vm, string name, string code = "")
    {
        vm.OpenAddModal();
        vm.ModalName = name;
        vm.ModalCode = code;
        vm.SaveFormCommand.Execute(null);
    }

    // A location added without a code must get one that's free, not fail with "already exists"
    // because the next number was typed by hand earlier.
    [Fact]
    public void SaveNew_BlankCode_SkipsACodeTypedEarlier()
    {
        var vm = new LocationsModalsViewModel();

        Add(vm, "Main", "LOC-002");
        Add(vm, "Back room");
        Add(vm, "Garage");

        Assert.Equal(["LOC-002", "LOC-001", "LOC-003"], Company.Locations.Select(l => l.Id));
    }

    [Fact]
    public void Type_IsSavedAndShown_AndUndoPutsItBack()
    {
        var vm = new LocationsModalsViewModel();
        vm.OpenAddModal();
        vm.ModalName = "Main Warehouse";
        vm.ModalType = "Retail Store";
        vm.SaveFormCommand.Execute(null);

        var location = Company.Locations.Single();
        Assert.Equal("Retail Store", LocationsPageViewModel.GetLocationType(location));

        vm.OpenEditModal(new LocationDisplayItem { Id = location.Id, Name = location.Name, Type = "Retail Store" });
        vm.ModalType = "Factory";
        vm.SaveFormCommand.Execute(null);
        Assert.Equal("Factory", location.Type);

        Undo();
        Assert.Equal("Retail Store", location.Type);
    }

    [Fact]
    public void Type_NotSaved_IsGuessedFromTheName()
    {
        Assert.Equal("Retail Store", LocationsPageViewModel.GetLocationType(new Location { Name = "Corner store" }));
    }

    [Fact]
    public void SaveNew_NameAlreadyUsed_IsRefused()
    {
        var vm = new LocationsModalsViewModel();
        Add(vm, "Main");
        Add(vm, "main");

        Assert.Single(Company.Locations);
        Assert.NotNull(vm.ModalNameError);
    }
}
