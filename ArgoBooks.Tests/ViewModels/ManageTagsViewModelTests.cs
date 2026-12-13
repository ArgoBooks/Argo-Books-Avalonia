using System.Reflection;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class ManageTagsViewModelTests : ModalViewModelTestBase
{
    private static readonly PropertyInfo ConfirmationDialogProperty =
        typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;

    private static readonly DateTime Stamp = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private Customer AddCustomer(string id, params string[] tags)
    {
        var customer = new Customer { Id = id, Name = id, Tags = [.. tags], UpdatedAt = Stamp };
        Company.Customers.Add(customer);
        return customer;
    }

    private ManageTagsViewModel OpenedViewModel()
    {
        var vm = new ManageTagsViewModel();
        vm.Open();
        return vm;
    }

    private static ManageTagRow Row(ManageTagsViewModel vm, string name) => vm.Rows.Single(r => r.Name == name);

    /// <summary>Starts the command and answers its dialog with the primary button or Cancel; says whether one was asked.</summary>
    private static bool Run(Func<Task> action, bool accept)
    {
        var dialog = new ConfirmationDialogViewModel();
        var priorDialog = ConfirmationDialogProperty.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        ConfirmationDialogProperty.SetValue(null, dialog);
        try
        {
            _ = action();
            var asked = dialog.IsOpen;
            if (asked)
            {
                if (accept) dialog.PrimaryActionCommand.Execute(null);
                else dialog.CancelActionCommand.Execute(null);
            }
            return asked;
        }
        finally
        {
            ConfirmationDialogProperty.SetValue(null, priorDialog);
            SynchronizationContext.SetSynchronizationContext(priorContext);
        }
    }

    private static void Rename(ManageTagsViewModel vm, string from, string to, bool accept = true)
    {
        var row = Row(vm, from);
        vm.StartRenameCommand.Execute(row);
        row.RenameText = to;
        Run(() => vm.SaveRenameCommand.ExecuteAsync(row), accept);
    }

    [Fact]
    public void Open_ListsRowsWithCounts()
    {
        AddCustomer("CUS-1", "VIP", "2026");
        AddCustomer("CUS-2", "vip");

        var vm = OpenedViewModel();

        Assert.True(vm.IsOpen);
        Assert.True(vm.HasTags);
        Assert.Equal(["2026", "VIP"], vm.Rows.Select(r => r.Name));
        Assert.Equal("1 customer", vm.Rows[0].CountText);
        Assert.Equal("2 customers", vm.Rows[1].CountText);
    }

    [Fact]
    public void ChooseColor_AppliesAtOnceAndUndoes()
    {
        AddCustomer("CUS-1", "VIP");
        var vm = OpenedViewModel();
        Company.MarkAsSaved();

        Row(vm, "VIP").Chip.ChooseColorCommand.Execute(CustomerTagColor.Red);

        Assert.Equal(CustomerTagColor.Red, Company.Settings.CustomerTagColors["VIP"]);
        Assert.True(Row(vm, "VIP").Chip.IsRed);
        Assert.True(Company.Settings.ChangesMade);
        Assert.Equal("Edit tag 'VIP'", App.UndoRedoManager.UndoDescription);

        Undo();
        Assert.False(Company.Settings.CustomerTagColors.ContainsKey("VIP"));
        Assert.False(Row(vm, "VIP").Chip.IsRed);

        Redo();
        Assert.Equal(CustomerTagColor.Red, Company.Settings.CustomerTagColors["VIP"]);
    }

    [Fact]
    public void SaveRename_EmptyShowsError()
    {
        AddCustomer("CUS-1", "VIP");
        var vm = OpenedViewModel();

        Rename(vm, "VIP", "  ,, ");

        var row = Row(vm, "VIP");
        Assert.Equal("Enter a tag name.", row.RenameError);
        Assert.True(row.HasRenameError);
        Assert.True(row.IsRenaming);
        Assert.Equal(["VIP"], Company.Customers[0].Tags);
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact]
    public void SaveRename_SameNameJustCloses()
    {
        AddCustomer("CUS-1", "VIP");
        var vm = OpenedViewModel();

        Rename(vm, "VIP", " VIP ");

        Assert.False(Row(vm, "VIP").IsRenaming);
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact]
    public void SaveRename_RenamesAndUndoesExactly()
    {
        var one = AddCustomer("CUS-1", "A", "Old", "B");
        var two = AddCustomer("CUS-2", "old");
        var three = AddCustomer("CUS-3", "B");
        Company.Settings.CustomerTagColors["old"] = CustomerTagColor.Red;
        var vm = OpenedViewModel();

        Rename(vm, "Old", "New");

        Assert.Equal(["A", "New", "B"], one.Tags);
        Assert.Equal(["New"], two.Tags);
        Assert.Equal(CustomerTagColor.Red, Company.Settings.CustomerTagColors["New"]);
        Assert.Equal(["A", "B", "New"], vm.Rows.Select(r => r.Name));
        Assert.Equal(Stamp, one.UpdatedAt);

        Undo();
        Assert.Equal(["A", "Old", "B"], one.Tags);
        Assert.Equal(["old"], two.Tags);
        Assert.Equal(["B"], three.Tags);
        Assert.Equal(["old"], Company.Settings.CustomerTagColors.Keys);
        Assert.Equal(CustomerTagColor.Red, Company.Settings.CustomerTagColors["old"]);
        Assert.False(App.UndoRedoManager.CanUndo);

        Redo();
        Assert.Equal(["A", "New", "B"], one.Tags);
        Assert.Equal(["New"], Company.Settings.CustomerTagColors.Keys);
    }

    [Fact]
    public void SaveRename_IntoAnotherTagAsksFirst()
    {
        var both = AddCustomer("CUS-1", "Old", "Keep");
        var onlyOld = AddCustomer("CUS-2", "Old");
        Company.Settings.CustomerTagColors["Keep"] = CustomerTagColor.Green;
        Company.Settings.CustomerTagColors["Old"] = CustomerTagColor.Red;
        var vm = OpenedViewModel();

        Rename(vm, "Old", "keep", accept: false);
        Assert.Equal(["Old", "Keep"], both.Tags);
        Assert.True(Row(vm, "Old").IsRenaming);
        Assert.False(App.UndoRedoManager.CanUndo);

        Run(() => vm.SaveRenameCommand.ExecuteAsync(Row(vm, "Old")), accept: true);
        Assert.Equal(["Keep"], both.Tags);
        Assert.Equal(["Keep"], onlyOld.Tags);
        Assert.Equal(CustomerTagColor.Green, Company.Settings.CustomerTagColors["Keep"]);
        Assert.False(Company.Settings.CustomerTagColors.ContainsKey("Old"));

        Undo();
        Assert.Equal(["Old", "Keep"], both.Tags);
        Assert.Equal(["Old"], onlyOld.Tags);
        Assert.Equal(2, Company.Settings.CustomerTagColors.Count);
        Assert.Equal(CustomerTagColor.Green, Company.Settings.CustomerTagColors["Keep"]);
        Assert.Equal(CustomerTagColor.Red, Company.Settings.CustomerTagColors["Old"]);

        Redo();
        Assert.Equal(["Keep"], both.Tags);
        Assert.Equal(["Keep"], Company.Settings.CustomerTagColors.Keys);
        Assert.Equal(CustomerTagColor.Green, Company.Settings.CustomerTagColors["Keep"]);
    }

    [Fact]
    public void CustomersFilter_OnTheCombinedIntoTagStaysAfterUndoAndRedo()
    {
        AddCustomer("CUS-1", "Old", "Keep");
        var page = new CustomersPageViewModel { FilterTag = "Keep" };
        var vm = OpenedViewModel();
        vm.TagsChanged += page.OnTagsChanged;

        Rename(vm, "Old", "Keep");
        Assert.Equal("Keep", page.FilterTag);

        Undo();
        Assert.Equal("Keep", page.FilterTag);

        Redo();
        Assert.Equal("Keep", page.FilterTag);
        page.Cleanup();
    }

    [Fact]
    public void Delete_AsksThenRemovesAndUndoes()
    {
        var one = AddCustomer("CUS-1", "VIP", "A");
        var two = AddCustomer("CUS-2", "vip");
        Company.Settings.CustomerTagColors["VIP"] = CustomerTagColor.Green;
        var vm = OpenedViewModel();

        Assert.True(Run(() => vm.DeleteCommand.ExecuteAsync(Row(vm, "VIP")), accept: false));
        Assert.Equal(["VIP", "A"], one.Tags);

        Run(() => vm.DeleteCommand.ExecuteAsync(Row(vm, "VIP")), accept: true);
        Assert.Equal(["A"], one.Tags);
        Assert.Empty(two.Tags);
        Assert.False(Company.Settings.CustomerTagColors.ContainsKey("VIP"));
        Assert.Equal(["A"], vm.Rows.Select(r => r.Name));
        Assert.Equal("Delete tag 'VIP'", App.UndoRedoManager.UndoDescription);

        Undo();
        Assert.Equal(["VIP", "A"], one.Tags);
        Assert.Equal(["vip"], two.Tags);
        Assert.Equal(CustomerTagColor.Green, Company.Settings.CustomerTagColors["VIP"]);
    }

    [Fact]
    public void TagsChanged_CarriesRenameAndDelete()
    {
        AddCustomer("CUS-1", "Old", "Gone");
        var vm = OpenedViewModel();
        var events = new List<TagsChangedEventArgs>();
        vm.TagsChanged += (_, e) => events.Add(e);

        Rename(vm, "Old", "New");
        Assert.Equal(("Old", "New"), (events[^1].RenamedFrom, events[^1].RenamedTo));

        Undo();
        Assert.Equal(("New", "Old"), (events[^1].RenamedFrom, events[^1].RenamedTo));

        Run(() => vm.DeleteCommand.ExecuteAsync(Row(vm, "Gone")), accept: true);
        Assert.Equal("Gone", events[^1].Deleted);
    }

    [Fact]
    public void CustomersFilter_FollowsRenameAndResetsOnDelete()
    {
        AddCustomer("CUS-1", "Old");
        var page = new CustomersPageViewModel { FilterTag = "Old" };
        var vm = OpenedViewModel();
        vm.TagsChanged += page.OnTagsChanged;

        Rename(vm, "Old", "New");
        Assert.Equal("New", page.FilterTag);

        Undo();
        Assert.Equal("Old", page.FilterTag);

        Run(() => vm.DeleteCommand.ExecuteAsync(Row(vm, "Old")), accept: true);
        Assert.Equal("All", page.FilterTag);
        page.Cleanup();
    }

    [Fact]
    public void CustomersFilter_ATagNamedAllNeverTouchesTheNoFilterValue()
    {
        AddCustomer("CUS-1", "All", "Gone");
        var page = new CustomersPageViewModel { ActiveFilterCount = 1 };
        var vm = OpenedViewModel();
        vm.TagsChanged += page.OnTagsChanged;

        Rename(vm, "All", "Everyone");
        Assert.Equal("All", page.FilterTag);

        Run(() => vm.DeleteCommand.ExecuteAsync(Row(vm, "Everyone")), accept: true);
        Assert.Equal("All", page.FilterTag);
        Assert.Equal(1, page.ActiveFilterCount);

        AddCustomer("CUS-2", "all");
        vm.Open();
        Run(() => vm.DeleteCommand.ExecuteAsync(Row(vm, "all")), accept: true);
        Assert.Equal("All", page.FilterTag);
        Assert.Equal(1, page.ActiveFilterCount);
        page.Cleanup();
    }

    [Fact]
    public void ModalsFilter_ATagNamedAllNeverTouchesTheNoFilterValue()
    {
        AddCustomer("CUS-1", "All");
        var modals = new CustomerModalsViewModel();
        modals.ManageTags.Open();

        Rename(modals.ManageTags, "All", "Everyone");
        Assert.Equal("All", modals.FilterTag);
    }

    [Fact]
    public void AddTag_SavesTheNameAndColorAsOneUndoStep()
    {
        AddCustomer("CUS-1", "VIP");
        var vm = OpenedViewModel();
        string? added = null;

        vm.OpenAdd("  Retail ", name => added = name);
        Assert.True(vm.IsAddOpen);
        Assert.Equal("Retail", vm.AddName);
        vm.SelectAddColorCommand.Execute(CustomerTagColor.Blue);
        Assert.True(vm.IsAddBlue);
        vm.SaveAddCommand.Execute(null);

        Assert.False(vm.IsAddOpen);
        Assert.Equal("Retail", added);
        Assert.Equal(CustomerTagColor.Blue, Company.Settings.CustomerTagColors["Retail"]);
        Assert.Equal("0 customers", Row(vm, "Retail").CountText);
        Assert.Equal("Add tag 'Retail'", App.UndoRedoManager.UndoDescription);

        Undo();
        Assert.False(Company.Settings.CustomerTagColors.ContainsKey("Retail"));
        Assert.DoesNotContain(vm.Rows, r => r.Name == "Retail");

        Redo();
        Assert.Equal(CustomerTagColor.Blue, Company.Settings.CustomerTagColors["Retail"]);
        Assert.Contains(vm.Rows, r => r.Name == "Retail");
    }

    [Fact]
    public void AddTag_KeepsAGrayTagInTheList()
    {
        var vm = OpenedViewModel();

        vm.OpenAdd(null);
        Assert.True(vm.IsAddGray);
        vm.AddName = "Retail";
        vm.SaveAddCommand.Execute(null);

        Assert.Equal(CustomerTagColor.Gray, Company.Settings.CustomerTagColors["Retail"]);
        Assert.Equal(["Retail"], vm.Rows.Select(r => r.Name));
    }

    [Fact]
    public void AddTag_NeedsANameNoTagHas()
    {
        AddCustomer("CUS-1", "VIP");
        var vm = OpenedViewModel();
        var calls = 0;

        vm.OpenAdd(null, _ => calls++);
        vm.SaveAddCommand.Execute(null);
        Assert.Equal("Enter a tag name.", vm.AddNameError);

        vm.AddName = "vip";
        Assert.Null(vm.AddNameError);
        vm.SaveAddCommand.Execute(null);
        Assert.Equal("A tag with this name already exists.", vm.AddNameError);

        Assert.True(vm.IsAddOpen);
        Assert.Equal(0, calls);
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact]
    public void AddTag_StartsEmptyAndGrayEachTimeItOpens()
    {
        var vm = OpenedViewModel();
        vm.OpenAdd("Retail");
        vm.SelectAddColorCommand.Execute(CustomerTagColor.Red);
        vm.CloseAddCommand.Execute(null);

        vm.OpenAdd(null);

        Assert.Equal("", vm.AddName);
        Assert.True(vm.IsAddGray);
        Assert.Null(vm.AddNameError);
    }

    [Fact]
    public void Delete_ATagNoCustomerHasAsksToDeleteIt()
    {
        Company.Settings.CustomerTagColors["Retail"] = CustomerTagColor.Gray;
        var vm = OpenedViewModel();
        var dialog = new ConfirmationDialogViewModel();
        var priorDialog = ConfirmationDialogProperty.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        ConfirmationDialogProperty.SetValue(null, dialog);
        try
        {
            _ = vm.DeleteCommand.ExecuteAsync(Row(vm, "Retail"));
            Assert.Equal("Delete the Retail tag?", dialog.Message);
            dialog.PrimaryActionCommand.Execute(null);
        }
        finally
        {
            ConfirmationDialogProperty.SetValue(null, priorDialog);
            SynchronizationContext.SetSynchronizationContext(priorContext);
        }

        Assert.Empty(vm.Rows);
        Assert.False(Company.Settings.CustomerTagColors.ContainsKey("Retail"));
    }
}
