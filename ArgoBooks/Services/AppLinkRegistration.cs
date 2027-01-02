using Microsoft.Win32;

namespace ArgoBooks.Services;

/// <summary>Registers the argobooks:// scheme for the current Windows user, so a link in a browser starts this app.</summary>
public static class AppLinkRegistration
{
    /// <summary>Writes the scheme's registry keys when they are missing or point at another copy of the app; does nothing off Windows.</summary>
    public static void EnsureRegistered()
    {
        if (!OperatingSystem.IsWindows() || Environment.ProcessPath is not { } path)
            return;

        try
        {
            var command = $"\"{path}\" \"%1\"";
            using var commandKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\argobooks\shell\open\command");
            if (commandKey.GetValue(null) as string == command)
                return;

            using var root = Registry.CurrentUser.CreateSubKey(@"Software\Classes\argobooks");
            root.SetValue(null, "URL:Argo Books");
            root.SetValue("URL Protocol", "");
            commandKey.SetValue(null, command);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogWarning($"Could not register the argobooks link: {ex.Message}", "Startup");
        }
    }
}
