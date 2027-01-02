using System.Reflection;
using System.Text;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Tests.EInvoicing;

/// <summary>Fills every e-invoicing secret with a value that is easy to find, so a secret added later is checked too.</summary>
public static class PlantedEInvoiceSecrets
{
    /// <summary>Plants every secret and returns the text each one would show up as.</summary>
    public static IReadOnlyList<string> Plant(EInvoiceCredentials credentials)
    {
        var planted = new List<string>();
        foreach (PropertyInfo property in typeof(EInvoiceCredentials).GetProperties().Where(p => p.CanWrite))
        {
            string value = $"PLANTED-{property.Name}-SECRET";
            if (property.PropertyType == typeof(string))
            {
                property.SetValue(credentials, value);
                planted.Add(value);
            }
            else if (property.PropertyType == typeof(byte[]))
            {
                byte[] bytes = Encoding.UTF8.GetBytes(value);
                property.SetValue(credentials, bytes);
                planted.Add(Convert.ToBase64String(bytes));
            }
            else if (property.PropertyType == typeof(Dictionary<string, byte[]>))
            {
                byte[] bytes = Encoding.UTF8.GetBytes(value);
                property.SetValue(credentials, new Dictionary<string, byte[]> { ["planted"] = bytes });
                planted.Add(Convert.ToBase64String(bytes));
            }
            else
            {
                throw new InvalidOperationException($"{property.Name} is a secret of a kind this test cannot plant.");
            }
        }

        return planted;
    }
}
