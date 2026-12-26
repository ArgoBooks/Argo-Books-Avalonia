using System.Reflection;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class CategoryModalsViewModelTests : ModalViewModelTestBase
{
    private static readonly PropertyInfo ConfirmationDialogProperty =
        typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;

    private Category AddCategory(string id, string? parentId = null)
    {
        var category = new Category { Id = id, Name = id, Type = CategoryType.Expense, ParentId = parentId };
        Company.Categories.Add(category);
        return category;
    }

    /// <summary>Starts a delete and answers the dialog's first question with its primary button.</summary>
    private static void DeleteAnsweringPrimary(Category category)
    {
        var dialog = new ConfirmationDialogViewModel();
        var priorDialog = ConfirmationDialogProperty.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        // With no context, the delete's await resumes inline as soon as the dialog is answered.
        SynchronizationContext.SetSynchronizationContext(null);
        ConfirmationDialogProperty.SetValue(null, dialog);
        try
        {
            new CategoryModalsViewModel().OpenDeleteConfirm(new CategoryDisplayItem { Id = category.Id, Name = category.Name });
            if (dialog.IsOpen)
                dialog.PrimaryActionCommand.Execute(null);
        }
        finally
        {
            ConfirmationDialogProperty.SetValue(null, priorDialog);
            SynchronizationContext.SetSynchronizationContext(priorContext);
        }
    }

    [Fact]
    public void DeleteAll_SubcategoryUsedByAProduct_IsRefused()
    {
        var parent = AddCategory("CAT-PUR-001");
        var child = AddCategory("CAT-PUR-002", parent.Id);
        Company.Products.Add(new Product { Id = "PRD-001", Name = "Widget", CategoryId = child.Id });

        DeleteAnsweringPrimary(parent);

        Assert.Equal([parent, child], Company.Categories);
    }

    [Fact]
    public void Delete_TheMileageCategory_IsRefused()
    {
        var category = AddCategory("CAT-PUR-001");
        Company.Settings.MileageCategoryId = category.Id;

        DeleteAnsweringPrimary(category);

        Assert.Equal([category], Company.Categories);
    }

    [Fact]
    public void DeleteAll_WithTheMileageCategoryUnderIt_IsRefused()
    {
        var parent = AddCategory("CAT-PUR-001");
        var child = AddCategory("CAT-PUR-002", parent.Id);
        Company.Settings.MileageCategoryId = child.Id;

        DeleteAnsweringPrimary(parent);

        Assert.Equal([parent, child], Company.Categories);
    }

    [Fact]
    public void Delete_TheTipsCategory_IsRefused()
    {
        var category = AddCategory("CAT-PUR-001");
        Company.Settings.TipsCategoryId = category.Id;

        DeleteAnsweringPrimary(category);

        Assert.Equal([category], Company.Categories);
    }

    [Fact]
    public void DeleteAll_WithTheTipsCategoryUnderIt_IsRefused()
    {
        var parent = AddCategory("CAT-PUR-001");
        var child = AddCategory("CAT-PUR-002", parent.Id);
        Company.Settings.TipsCategoryId = child.Id;

        DeleteAnsweringPrimary(parent);

        Assert.Equal([parent, child], Company.Categories);
    }

    // The Categories page draws two levels, so a category with subcategories moved under another
    // would put them on a third level nobody can see, edit or delete.
    [Fact]
    public void Move_CategoryWithSubcategoriesUnderAnother_IsRefused()
    {
        var parent = AddCategory("CAT-PUR-001");
        AddCategory("CAT-PUR-002", parent.Id);
        var target = AddCategory("CAT-PUR-003");
        var vm = new CategoryModalsViewModel();

        vm.OpenMoveModal(new CategoryDisplayItem { Id = parent.Id, Name = parent.Name }, isExpensesTab: true);
        vm.MoveTargetCategory = vm.MoveTargetCategories.Single(c => c.Id == target.Id);
        vm.ConfirmMove();

        Assert.Null(parent.ParentId);
        Assert.NotNull(vm.MoveError);
    }

    [Fact]
    public void ANewExpenseCategory_TakesTheKindItsNameSuggests_AndTheCodePicked()
    {
        var vm = new CategoryModalsViewModel();
        vm.OpenAddModal(isExpensesTab: true);
        vm.ModalCategoryName = "Client meals";

        Assert.True(vm.ShowsTaxTreatment);
        Assert.Equal("meals", vm.ModalPurchaseKind?.Id);

        vm.ModalTaxCodeId = "CA:meals-hst-on";
        vm.SaveNewCategory();

        var category = Assert.Single(Company.Categories);
        Assert.Equal("meals", category.PurchaseKind);
        Assert.Equal("CA:meals-hst-on", category.TaxCodeId);
    }

    [Fact]
    public void AKindPickedByHand_StaysWhenTheNameChanges()
    {
        var vm = new CategoryModalsViewModel();
        vm.OpenAddModal(isExpensesTab: true);
        vm.ModalPurchaseKind = vm.PurchaseKindOptions.First(o => o.Id == "phone");
        vm.ModalCategoryName = "Meals";

        Assert.Equal("phone", vm.ModalPurchaseKind?.Id);
    }

    [Fact]
    public void EditingAnOldCategory_ShowsTheGuessedKind_AndAnUntouchedSaveKeepsItsOwn()
    {
        var category = new Category { Id = "CAT-PUR-001", Name = "Fuel", Type = CategoryType.Expense };
        Company.Categories.Add(category);
        var vm = new CategoryModalsViewModel();

        vm.OpenEditModal(new CategoryDisplayItem { Id = category.Id, Name = category.Name }, isExpensesTab: true);
        Assert.Equal("fuel", vm.ModalPurchaseKind?.Id);
        Assert.False(vm.HasEditModalChanges);
        vm.SaveEditedCategory();
        Assert.Null(category.PurchaseKind);

        vm.OpenEditModal(new CategoryDisplayItem { Id = category.Id, Name = category.Name }, isExpensesTab: true);
        vm.ModalPurchaseKind = vm.PurchaseKindOptions.First(o => o.Id == "vehicles");
        vm.ModalTaxCodeId = "CA:gst";
        vm.SaveEditedCategory();
        Assert.Equal("vehicles", category.PurchaseKind);
        Assert.Equal("CA:gst", category.TaxCodeId);

        Undo();
        Assert.Null(category.PurchaseKind);
        Assert.Null(category.TaxCodeId);
    }

    [Fact]
    public void AKindTheListDoesNotKnow_StaysWhenOtherFieldsAreSaved()
    {
        var category = new Category { Id = "CAT-PUR-001", Name = "Boats", Type = CategoryType.Expense, PurchaseKind = "boats" };
        Company.Categories.Add(category);
        var vm = new CategoryModalsViewModel();

        vm.OpenEditModal(new CategoryDisplayItem { Id = category.Id, Name = category.Name }, isExpensesTab: true);
        vm.ModalDescription = "Hulls and sails";
        vm.SaveEditedCategory();

        Assert.Equal("Hulls and sails", category.Description);
        Assert.Equal("boats", category.PurchaseKind);
    }

    [Fact]
    public void ARevenueCategory_HasNoTaxTreatment()
    {
        var vm = new CategoryModalsViewModel();
        vm.OpenAddModal(isExpensesTab: false);
        vm.ModalCategoryName = "Meals";
        vm.SaveNewCategory();

        Assert.False(vm.ShowsTaxTreatment);
        Assert.Null(Assert.Single(Company.Categories).PurchaseKind);
    }
}
