using System.Reflection;

namespace ArgoBooks.ViewModels;

/// <summary>Closes the windows an object holds in its public properties, so a holder such as a country's payroll hub closes each window added to it without listing them.</summary>
public static class HeldWindows
{
    /// <summary>Closes through <see cref="CompanyWindows.Close"/> every view model <paramref name="holder"/> keeps in a public instance property.</summary>
    public static void CloseAll(object holder)
    {
        foreach (var property in holder.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (typeof(ViewModelBase).IsAssignableFrom(property.PropertyType) && property.GetIndexParameters().Length == 0)
                CompanyWindows.Close(property.GetValue(holder));
        }
    }
}
