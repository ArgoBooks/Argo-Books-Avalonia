using System.Reflection;

namespace ArgoBooks.ViewModels;

/// <summary>A window that keeps records or unsaved work of the company it was opened on, so closing it for a company change has to let go of them too.</summary>
public interface ICompanyWindow
{
    /// <summary>Closes the window without saving and drops what it holds, so nothing of this company is shown in or written to the next one.</summary>
    void CloseForCompanyChange();
}

/// <summary>Closes the windows that show or change a company's records when that company closes.</summary>
public static class CompanyWindows
{
    /// <summary>Closes <paramref name="window"/>: one that holds records lets go of them, and every flag that keeps it or a part of it open is turned off.</summary>
    public static void Close(object? window)
    {
        if (window == null)
            return;
        (window as ICompanyWindow)?.CloseForCompanyChange();
        foreach (var flag in OpenFlags(window.GetType()))
        {
            if (flag.GetValue(window) is true)
                flag.SetValue(window, false);
        }
    }

    /// <summary>The flags a window shows itself or one of its parts with, such as IsOpen, IsEditModalOpen or IsDeleteConfirmOpen.</summary>
    public static IEnumerable<PropertyInfo> OpenFlags(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(bool) && p.SetMethod?.IsPublic == true && p.GetIndexParameters().Length == 0
                && p.Name.StartsWith("Is", StringComparison.Ordinal) && p.Name.EndsWith("Open", StringComparison.Ordinal));
}
