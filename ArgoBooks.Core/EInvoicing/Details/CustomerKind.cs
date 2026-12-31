using ArgoBooks.Core.Models.Entities;

namespace ArgoBooks.Core.EInvoicing.Details;

/// <summary>Tells a business customer from a private person, which decides how each country's e-invoice treats them.</summary>
public static class CustomerKind
{
    /// <summary>True for a private person: what the owner chose for the customer, else a customer with no tax number.</summary>
    public static bool IsConsumer(Customer customer) =>
        customer.EInvoicing?.IsConsumer ?? string.IsNullOrWhiteSpace(customer.TaxNumber);
}
