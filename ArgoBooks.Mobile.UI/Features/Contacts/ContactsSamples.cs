using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>Fills in the sample company's blank catalogue prices and quote amounts so the renders show what real books look like.</summary>
internal static class ContactsSamples
{
    // The sample company never set prices on items it has not sold, so these stand in for a real catalogue.
    private static readonly Dictionary<string, decimal> ListPrices = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AirLink WiFi Access Point"] = 189.00m,
        ["CamPro HD Webcam"] = 89.99m,
        ["KeyPro Wireless Keyboard"] = 64.99m,
        ["MousePro Wireless Mouse"] = 39.99m,
        ["IT Support - Hourly"] = 125.00m,
        ["HD Projector"] = 85.00m,
        ["Conference Room AV Kit"] = 140.00m,
        ["Laptop Rental Unit"] = 45.00m,
        ["Portable PA System"] = 95.00m,
        ["Display Monitor (Large)"] = 40.00m
    };

    /// <summary>Prices from each item's latest sale or purchase line, a list price for the rest, and a cost under each product's price.</summary>
    public static PhoneSnapshot WithPrices(PhoneSnapshot books)
    {
        var latest = books.Lists.Transactions
            .OrderByDescending(t => t.Date)
            .SelectMany(t => t.Lines.Where(l => l.ProductId is not null && l.UnitPrice > 0).Select(l => (t.Kind, Line: l)))
            .GroupBy(x => (x.Kind, x.Line.ProductId!))
            .ToDictionary(g => g.Key, g => g.First().Line.UnitPrice);
        foreach (var product in books.Lists.Products)
        {
            if (string.Equals(product.Type, "Expense", StringComparison.OrdinalIgnoreCase))
            {
                if (product.CostPrice == 0 && latest.TryGetValue((SnapTransactionKind.Expense, product.Id), out var paid))
                    product.CostPrice = paid;
                continue;
            }
            if (product.UnitPrice == 0)
                product.UnitPrice = latest.TryGetValue((SnapTransactionKind.Revenue, product.Id), out var sold) ? sold : ListPrices.GetValueOrDefault(product.Name);
            if (product.CostPrice == 0 && product.UnitPrice > 0 && ProductsViewModel.IsProduct(product) && product.Type != "Rental")
                product.CostPrice = Math.Round(product.UnitPrice * 0.64m, 2);
        }
        return books;
    }

    /// <summary>Quote lines priced from the catalogue, totals with their taxes, history on the quote's own dates, and one quote in US dollars still waiting for its rate.</summary>
    public static PhoneSnapshot WithQuotes(PhoneSnapshot books)
    {
        var prices = books.Lists.Products.ToDictionary(p => p.Id, p => p.UnitPrice);
        var home = books.Company.Currency.Code;
        foreach (var quote in books.Lists.Quotes)
        {
            foreach (var line in quote.Lines)
            {
                line.UnitPrice = line.ProductId is { } id ? prices.GetValueOrDefault(id) : line.UnitPrice;
                line.Amount = Math.Round(line.UnitPrice * line.Quantity - line.Discount, 2);
            }
            quote.Subtotal = quote.Lines.Sum(l => l.Amount);
            foreach (var part in quote.TaxParts)
                part.Amount = Math.Round(quote.Subtotal * part.Percent / 100m, 2);
            quote.Tax = quote.TaxParts.Sum(p => p.Amount);
            quote.Total = quote.Subtotal + quote.Tax;
            quote.Currency = quote.Pending ? "USD" : home;
            quote.OriginalTotal = quote.Total;
            var at = quote.IssueDate.ToDateTime(new TimeOnly(15, 20), DateTimeKind.Utc);
            for (var i = 0; i < quote.History.Count; i++)
                quote.History[i].At = at.AddDays(quote.History[i].Action switch
                {
                    "Created" => 0,
                    "Sent" => 0.02,
                    "Accepted" or "Declined" => 3,
                    "Converted" => 4,
                    _ => i
                });
        }
        return books;
    }
}
