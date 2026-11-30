using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.AI;
using ClosedXML.Excel;

namespace ArgoBooks.Core.Services;

/// <summary>A spreadsheet laid out like another program's export, made from the sample's own customers and products, with the reading the AI would give it so the AI is never asked.</summary>
public static class SampleSpreadsheet
{
    public const string FileName = "Store orders.xlsx";

    private const string ClientsSheet = "Clients";
    private const string OrdersSheet = "Orders";

    private static readonly (string Name, string Email, string Phone, string City, string Province)[] NewClients =
    [
        ("Northwind Dental Clinic", "office@northwinddental.example", "+1 6135550188", "Ottawa", "ON"),
        ("Maple Ridge Accounting", "hello@mapleridgecpa.example", "+1 6045550123", "Vancouver", "BC"),
        ("Prairie Fresh Bakery", "orders@prairiefresh.example", "+1 4035550176", "Calgary", "AB")
    ];

    private static readonly string[] SalesReps = ["Priya Shah", "Marcus Lee"];

    /// <summary>Writes the spreadsheet to <paramref name="path"/> and returns how its sheets and columns read.</summary>
    public static SpreadsheetAnalysisResult Write(CompanyData data, DateTime today, string path)
    {
        using var workbook = new XLWorkbook();

        var clients = workbook.Worksheets.Add(ClientsSheet);
        string[] clientHeaders = ["Client", "Contact Email", "Phone", "City", "Province"];
        WriteHeaders(clients, clientHeaders);
        var clientRows = 0;
        foreach (var client in NewClients.Where(c => data.Customers.All(existing => !string.Equals(existing.Name, c.Name, StringComparison.OrdinalIgnoreCase))))
        {
            var row = clientRows + 2;
            clients.Cell(row, 1).Value = client.Name;
            clients.Cell(row, 2).Value = client.Email;
            clients.Cell(row, 3).Value = client.Phone;
            clients.Cell(row, 4).Value = client.City;
            clients.Cell(row, 5).Value = client.Province;
            clientRows++;
        }
        clients.Columns().AdjustToContents();

        var orders = workbook.Worksheets.Add(OrdersSheet);
        string[] orderHeaders = ["Order Date", "Order #", "Client", "Item", "Qty", "Price", "HST", "Order Total", "Sales Rep"];
        WriteHeaders(orders, orderHeaders);
        var orderRows = 0;
        var products = data.Products
            .Where(p => p.Type == CategoryType.Revenue)
            .Select(p => (Product: p, Price: LastPrice(data, p.Id)))
            .Where(p => p.Price > 0)
            .Take(5)
            .ToList();
        for (var i = 0; i < products.Count && data.Customers.Count > 0; i++)
        {
            var (product, price) = products[i];
            var quantity = 1 + i % 3;
            var subtotal = quantity * price;
            var tax = Math.Round(subtotal * 0.13m, 2, MidpointRounding.AwayFromZero);
            var row = orderRows + 2;
            orders.Cell(row, 1).Value = today.Date.AddDays(i - products.Count);
            orders.Cell(row, 1).Style.DateFormat.Format = "yyyy-mm-dd";
            orders.Cell(row, 2).Value = $"WEB-{1041 + i}";
            orders.Cell(row, 3).Value = data.Customers[(i * 3) % data.Customers.Count].Name;
            orders.Cell(row, 4).Value = product.Name;
            orders.Cell(row, 5).Value = quantity;
            orders.Cell(row, 6).Value = price;
            orders.Cell(row, 7).Value = tax;
            orders.Cell(row, 8).Value = subtotal + tax;
            orders.Cell(row, 9).Value = SalesReps[i % SalesReps.Length];
            orderRows++;
        }
        orders.Columns().AdjustToContents();

        workbook.SaveAs(path);

        return new SpreadsheetAnalysisResult
        {
            FileName = FileName,
            Sheets =
            [
                new SheetAnalysis
                {
                    SourceSheetName = ClientsSheet,
                    DetectedType = SpreadsheetSheetType.Customers,
                    Confidence = 0.97,
                    Tier = ProcessingTier.Tier1_Mapping,
                    RowCount = clientRows,
                    ColumnMappings =
                    [
                        Map("Client", "Name"),
                        Map("Contact Email", "Email"),
                        Map("Phone", "Phone"),
                        Map("City", "City"),
                        Map("Province", "Province")
                    ]
                },
                new SheetAnalysis
                {
                    SourceSheetName = OrdersSheet,
                    DetectedType = SpreadsheetSheetType.Revenue,
                    Confidence = 0.95,
                    Tier = ProcessingTier.Tier1_Mapping,
                    RowCount = orderRows,
                    ColumnMappings =
                    [
                        Map("Order Date", "Date"),
                        Map("Order #", "Reference"),
                        Map("Client", "Customer ID"),
                        Map("Item", "Product"),
                        Map("Qty", "Quantity"),
                        Map("Price", "Unit Price"),
                        Map("HST", "Tax"),
                        Map("Order Total", "Total")
                    ],
                    UnmappedSourceColumns = ["Sales Rep"]
                }
            ]
        };
    }

    private static ColumnMapping Map(string source, string target) =>
        new() { SourceColumn = source, TargetColumn = target, Confidence = 0.95 };

    private static void WriteHeaders(IXLWorksheet sheet, string[] headers)
    {
        for (var i = 0; i < headers.Length; i++)
            sheet.Cell(1, i + 1).Value = headers[i];
        sheet.Row(1).Style.Font.Bold = true;
    }

    /// <summary>The price a product last sold at, since the sample's products carry no price of their own.</summary>
    private static decimal LastPrice(CompanyData data, string productId) =>
        data.Revenues.OrderByDescending(r => r.Date)
            .SelectMany(r => r.LineItems)
            .FirstOrDefault(li => li.ProductId == productId && li.UnitPrice > 0)?.UnitPrice ?? 0m;
}
