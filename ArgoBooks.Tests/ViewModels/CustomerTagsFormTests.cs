using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class CustomerTagsFormTests : ModalViewModelTestBase
{
    private CustomerModalsViewModel EditJane(params List<string> tags)
    {
        Company.Customers.Add(new Customer { Id = "CUS-001", Name = "Jane Doe", Tags = tags });
        var vm = new CustomerModalsViewModel();
        vm.OpenEditModal(new CustomerDisplayItem { Id = "CUS-001", Name = "Jane Doe" });
        return vm;
    }

    private Customer Jane => Company.Customers.Single(c => c.Id == "CUS-001");

    private static TagChip Chip(CustomerModalsViewModel vm, string name) => vm.ModalTags.Single(t => t.Name == name);

    [Fact]
    public void AddTag_UsesTheCompanysSpellingAndSkipsRepeats()
    {
        Company.Customers.Add(new Customer { Id = "CUS-009", Name = "Other", Tags = ["Red Flag"] });
        var vm = new CustomerModalsViewModel();
        vm.OpenAddModal();

        vm.AddTag("red flag");
        vm.AddTag("RED FLAG");

        Assert.Equal(["Red Flag"], vm.ModalTags.Select(t => t.Name));
    }

    [Fact]
    public void CreateNewTag_OpensAddTagWithTheTypedNameAndPutsTheNewTagOnTheForm()
    {
        var vm = new CustomerModalsViewModel();
        vm.OpenAddModal();
        vm.TagSearchText = "Retail";

        vm.OpenCreateTagCommand.Execute(vm.TagSearchText);
        Assert.True(vm.ManageTags.IsAddOpen);
        Assert.Equal("Retail", vm.ManageTags.AddName);

        vm.ManageTags.SelectAddColorCommand.Execute(CustomerTagColor.Green);
        vm.ManageTags.SaveAddCommand.Execute(null);

        Assert.Equal(["Retail"], vm.ModalTags.Select(t => t.Name));
        Assert.Equal(CustomerTagColor.Green, vm.ModalTags[0].Color);
        Assert.Null(vm.TagSearchText);
        Assert.DoesNotContain(vm.TagSuggestions, t => t.Name == "Retail");
    }

    [Fact]
    public void AddTag_WithACommaAddsEachTag()
    {
        var vm = new CustomerModalsViewModel();
        vm.OpenAddModal();

        vm.AddTag("Red Flag, 2026");

        Assert.Equal(["Red Flag", "2026"], vm.ModalTags.Select(t => t.Name));
    }

    [Fact]
    public async Task SaveNew_SavesTagsAndChosenColor()
    {
        var vm = new CustomerModalsViewModel();
        vm.OpenAddModal();
        vm.ModalFirstName = "Jane";

        vm.AddTag("Red Flag");
        Chip(vm, "Red Flag").ChooseColorCommand.Execute(CustomerTagColor.Red);
        await vm.SaveNewCustomerAsync();

        Assert.Equal(["Red Flag"], Assert.Single(Company.Customers).Tags);
        Assert.Equal(CustomerTagColor.Red, CustomerTags.ColorOf(Company.Settings, "Red Flag"));
    }

    [Fact]
    public async Task SaveNew_KeepsTextLeftInTheTagBox()
    {
        var vm = new CustomerModalsViewModel();
        vm.OpenAddModal();
        vm.ModalFirstName = "Jane";

        vm.TagSearchText = "VIP";
        await vm.SaveNewCustomerAsync();

        Assert.Equal(["VIP"], Assert.Single(Company.Customers).Tags);
    }

    [Fact]
    public async Task SaveEdit_WithOnlyTextInTheTagBox_SavesThatTag()
    {
        var vm = EditJane("Green Flag");

        vm.TagSearchText = "VIP";
        await vm.SaveEditedCustomerAsync();

        Assert.Equal(["Green Flag", "VIP"], Jane.Tags);
    }

    [Fact]
    public async Task ColorChange_ReachesSettingsOnlyOnSave()
    {
        var vm = EditJane("Green Flag");

        Chip(vm, "Green Flag").ChooseColorCommand.Execute(CustomerTagColor.Green);
        Assert.Equal(CustomerTagColor.Gray, CustomerTags.ColorOf(Company.Settings, "Green Flag"));

        await vm.SaveEditedCustomerAsync();
        Assert.Equal(CustomerTagColor.Green, CustomerTags.ColorOf(Company.Settings, "Green Flag"));
    }

    [Fact]
    public void Cancel_DiscardsTagAndColorChanges()
    {
        var vm = EditJane("Green Flag");

        vm.AddTag("2026");
        Chip(vm, "Green Flag").ChooseColorCommand.Execute(CustomerTagColor.Green);
        vm.CloseEditModal();

        Assert.Equal(["Green Flag"], Jane.Tags);
        Assert.Empty(Company.Settings.CustomerTagColors);
    }

    [Fact]
    public async Task Undo_RestoresTagsAndColor()
    {
        var vm = EditJane("Green Flag");

        vm.AddTag("2026");
        Chip(vm, "Green Flag").ChooseColorCommand.Execute(CustomerTagColor.Green);
        await vm.SaveEditedCustomerAsync();

        Undo();
        Assert.Equal(["Green Flag"], Jane.Tags);
        Assert.Equal(CustomerTagColor.Gray, CustomerTags.ColorOf(Company.Settings, "Green Flag"));

        Redo();
        Assert.Equal(["Green Flag", "2026"], Jane.Tags);
        Assert.Equal(CustomerTagColor.Green, CustomerTags.ColorOf(Company.Settings, "Green Flag"));
    }

    [Fact]
    public void TagSuggestions_LeaveOutTagsTheCustomerHas()
    {
        Company.Customers.Add(new Customer { Id = "CUS-009", Name = "Other", Tags = ["Red Flag", "2026"] });
        var vm = EditJane("2026");

        Assert.Equal(["Red Flag"], vm.TagSuggestions.Select(t => t.Name));
    }

    [Fact]
    public void HasEditModalChanges_TrueAfterATagIsAdded()
    {
        var vm = EditJane();
        Assert.False(vm.HasEditModalChanges);

        vm.AddTag("2026");

        Assert.True(vm.HasEditModalChanges);
    }
}
