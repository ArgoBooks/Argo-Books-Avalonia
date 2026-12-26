using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class ProductModalsViewModelTests : ModalViewModelTestBase
{
    private static void Add(ProductModalsViewModel vm, string name, string id = "")
    {
        vm.ModalId = id;
        vm.ModalProductName = name;
        vm.ModalCategoryId = "CAT-PUR-001";
        vm.SaveNewProduct();
    }

    [Fact]
    public void SaveNew_BlankId_SkipsAnIdTypedEarlier()
    {
        Company.IdCounters.Product = 3;
        var vm = new ProductModalsViewModel();

        Add(vm, "Widget", "PRD-005");
        Add(vm, "Gadget");
        Add(vm, "Gizmo");

        Assert.Equal(["PRD-005", "PRD-004", "PRD-006"], Company.Products.Select(p => p.Id));
    }

    // Typing a category that doesn't exist yet used to fail validation, so the product could not be saved.
    [Fact]
    public void SaveNew_TypedCategoryName_CreatesTheCategoryAndLinksIt()
    {
        var vm = new ProductModalsViewModel();
        vm.ModalProductName = "Flour";
        vm.ModalCategoryText = "Ingredients";

        vm.SaveNewProduct();

        var category = Assert.Single(Company.Categories);
        Assert.Equal("Ingredients", category.Name);
        Assert.Equal(category.Id, Assert.Single(Company.Products).CategoryId);

        Undo();
        Assert.Empty(Company.Products);
        Undo();
        Assert.Empty(Company.Categories);
    }

    [Fact]
    public void SaveNew_TypedCategoryNameThatExists_ReusesItWhateverTheCapitalisation()
    {
        Company.Categories.Add(new Category { Id = "CAT-PUR-001", Name = "Ingredients", Type = CategoryType.Expense });
        var vm = new ProductModalsViewModel();
        vm.ModalProductName = "Flour";
        vm.ModalCategoryText = "ingredients";

        vm.SaveNewProduct();

        Assert.Single(Company.Categories);
        Assert.Equal("CAT-PUR-001", Assert.Single(Company.Products).CategoryId);
    }

    [Fact]
    public void SaveNew_TypedSupplierName_CreatesTheSupplierAndLinksIt()
    {
        var vm = new ProductModalsViewModel();
        vm.ModalProductName = "Flour";
        vm.ModalCategoryText = "Ingredients";
        vm.ModalSupplierText = "Mill Co";

        vm.SaveNewProduct();

        var supplier = Assert.Single(Company.Suppliers);
        Assert.Equal("Mill Co", supplier.Name);
        Assert.Equal(supplier.Id, Assert.Single(Company.Products).SupplierId);
    }

    [Fact]
    public void FormSaveText_FollowsTheItemType()
    {
        var vm = new ProductModalsViewModel { ModalItemType = "Product" };
        Assert.Equal("Add Product", vm.FormSaveText);

        vm.ModalItemType = "Service";
        Assert.Equal("Add Service", vm.FormSaveText);
    }

    [Fact]
    public void SaveEdit_UnitOnly_SavesTheUnitOnTheProductAndItsStock()
    {
        Company.Categories.Add(new Category { Id = "CAT-PUR-001", Name = "Ingredients", Type = CategoryType.Expense });
        Company.Products.Add(new Product { Id = "PRD-1", Name = "Flour", Sku = "PRD-1", CategoryId = "CAT-PUR-001", TrackInventory = true, UnitOfMeasure = StockUnits.Each });
        Company.Inventory.Add(new InventoryItem { Id = "INV-1", ProductId = "PRD-1", LocationId = "LOC-1", UnitOfMeasure = StockUnits.Each });
        var vm = new ProductModalsViewModel();
        vm.OpenEditModal(new ProductDisplayItem { Id = "PRD-1", Name = "Flour" });

        vm.ModalUnitOfMeasure = "kg";
        vm.SaveEditedProduct();

        Assert.Equal("kg", Company.Products.Single().UnitOfMeasure);
        Assert.Equal("kg", Company.Inventory.Single().UnitOfMeasure);

        Undo();
        Assert.Equal(StockUnits.Each, Company.Products.Single().UnitOfMeasure);
        Assert.Equal(StockUnits.Each, Company.Inventory.Single().UnitOfMeasure);

        Redo();
        Assert.Equal("kg", Company.Inventory.Single().UnitOfMeasure);
    }

    [Fact]
    public void SaveEdit_Thresholds_ReachTheProductsStock()
    {
        Company.Categories.Add(new Category { Id = "CAT-PUR-001", Name = "Ingredients", Type = CategoryType.Expense });
        Company.Products.Add(new Product { Id = "PRD-1", Name = "Flour", Sku = "PRD-1", CategoryId = "CAT-PUR-001", TrackInventory = true, ReorderPoint = 2, OverstockThreshold = 50 });
        Company.Inventory.Add(new InventoryItem { Id = "INV-1", ProductId = "PRD-1", LocationId = "LOC-1", InStock = 8, ReorderPoint = 2, OverstockThreshold = 50 });
        var vm = new ProductModalsViewModel();
        vm.OpenEditModal(new ProductDisplayItem { Id = "PRD-1", Name = "Flour" });

        vm.ModalReorderPoint = "10";
        vm.ModalOverstockThreshold = "200";
        vm.SaveEditedProduct();

        var item = Company.Inventory.Single();
        Assert.Equal(10, item.ReorderPoint);
        Assert.Equal(200, item.OverstockThreshold);
        Assert.Equal(InventoryStatus.LowStock, item.Status);

        Undo();
        Assert.Equal(2, item.ReorderPoint);
        Assert.Equal(50, item.OverstockThreshold);

        Redo();
        Assert.Equal(10, item.ReorderPoint);
    }

    [Fact]
    public void SaveEdit_Thresholds_LeaveOnesSetForALocationAlone()
    {
        Company.Categories.Add(new Category { Id = "CAT-PUR-001", Name = "Ingredients", Type = CategoryType.Expense });
        Company.Products.Add(new Product { Id = "PRD-1", Name = "Flour", Sku = "PRD-1", CategoryId = "CAT-PUR-001", TrackInventory = true, ReorderPoint = 2, OverstockThreshold = 50 });
        var shop = new InventoryItem { Id = "INV-1", ProductId = "PRD-1", LocationId = "LOC-1", InStock = 8, ReorderPoint = 2, OverstockThreshold = 50 };
        var warehouse = new InventoryItem { Id = "INV-2", ProductId = "PRD-1", LocationId = "LOC-2", InStock = 8, ReorderPoint = 5, OverstockThreshold = 50 };
        Company.Inventory.Add(shop);
        Company.Inventory.Add(warehouse);
        var vm = new ProductModalsViewModel();
        vm.OpenEditModal(new ProductDisplayItem { Id = "PRD-1", Name = "Flour" });

        vm.ModalReorderPoint = "10";
        vm.ModalOverstockThreshold = "200";
        vm.SaveEditedProduct();

        Assert.Equal(10, shop.ReorderPoint);
        Assert.Equal(5, warehouse.ReorderPoint);
        Assert.Equal(200, warehouse.OverstockThreshold);

        Undo();
        Assert.Equal(5, warehouse.ReorderPoint);
        Assert.Equal(50, warehouse.OverstockThreshold);

        Redo();
        Assert.Equal(5, warehouse.ReorderPoint);
        Assert.Equal(200, warehouse.OverstockThreshold);
    }

    [Fact]
    public void TheTaxType_IsSavedOnAddAndEdit_AndUndoPutsItBack()
    {
        var vm = new ProductModalsViewModel();
        vm.ModalTaxKind = vm.ProductKindOptions.First(o => o.Id == "groceries");
        Add(vm, "Bread");
        Assert.Equal("groceries", Assert.Single(Company.Products).TaxKind);

        Company.Categories.Add(new Category { Id = "CAT-PUR-001", Name = "Ingredients", Type = CategoryType.Expense });
        var flour = new Product { Id = "PRD-9", Name = "Flour", Sku = "PRD-9", CategoryId = "CAT-PUR-001", TaxKind = "groceries" };
        Company.Products.Add(flour);
        var editor = new ProductModalsViewModel();
        editor.OpenEditModal(new ProductDisplayItem { Id = "PRD-9", Name = "Flour" });
        Assert.Equal("groceries", editor.ModalTaxKind?.Id);
        editor.ModalTaxKind = editor.ProductKindOptions.First(o => o.Id == "books");
        editor.SaveEditedProduct();
        Assert.Equal("books", flour.TaxKind);

        Undo();
        Assert.Equal("groceries", flour.TaxKind);
    }
}
