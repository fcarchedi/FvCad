using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace FvCad;

internal static class ThemeManager
{
    private const string RegistryPath = @"Software\FV Cad";
    public static string Current { get; private set; } = "Light";

    public static void Initialize()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryPath);
            var value = key?.GetValue("Theme");
            if (value is not null && value is not ("Light" or "Dark"))
            {
                throw new InvalidDataException("La preferenza del tema non è valida.");
            }

            Current = (string?)value ?? "Light";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            MessageBox.Show($"Impossibile leggere la preferenza del tema: {ex.Message}\nVerrà usato il tema chiaro.",
                "FV Cad", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        Apply();
    }

    public static void Select(string theme)
    {
        if (theme is not ("Light" or "Dark"))
        {
            throw new ArgumentOutOfRangeException(nameof(theme));
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RegistryPath)
                ?? throw new IOException("Impossibile aprire le impostazioni.");
            key.SetValue("Theme", theme, RegistryValueKind.String);
            Current = theme;
            Apply();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            MessageBox.Show($"Impossibile salvare la preferenza del tema: {ex.Message}",
                "FV Cad", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void Apply()
    {
        var dark = Current == "Dark";
        Set("AccentBrush", dark ? "#7CB2FF" : "#2563EB");
        Set("TextPrimaryBrush", dark ? "#F1F5F9" : "#1E293B");
        Set("TextSecondaryBrush", dark ? "#B7C4D4" : "#64748B");
        Set("BodyTextBrush", dark ? "#D5DFEB" : "#475569");
        Set("BorderBrush", dark ? "#526174" : "#D8E0EA");
        Set("SurfaceBrush", dark ? "#283548" : "#FFFFFF");
        Set("BackgroundBrush", dark ? "#17212F" : "#F1F5F9");
        Set("SidebarBrush", dark ? "#202C3C" : "#E8EEF5");
        Set("WorkspaceBrush", dark ? "#1B2635" : "#F4F5F7");
        Set("UnassignedPanelBrush", dark ? "#707070" : "#555555");
        Set("CardInsetBrush", dark ? "#202C3C" : "#F8FAFC");
        Set("HoverBrush", dark ? "#3A506A" : "#EEF4FF");
        Set("PressedBrush", dark ? "#4A6280" : "#DCE9FD");
        Set("InfoBackgroundBrush", dark ? "#263B55" : "#EFF6FF");
        Set("InfoBorderBrush", dark ? "#516F91" : "#BFDBFE");
        Set("HighlightBackgroundBrush", dark ? "#53431D" : "#FEF3C7");
        Set("HighlightBorderBrush", dark ? "#D9A441" : "#D97706");
        Set("WarningBackgroundBrush", dark ? "#493719" : "#FFFBEB");
        Set("WarningBorderBrush", dark ? "#C89838" : "#FCD34D");
        Set("WarningTextBrush", dark ? "#FFE3A0" : "#78350F");
        Set("RequiredBrush", dark ? "#FF8989" : "#B22222");
    }

    private static void Set(string key, string color)
    {
        Application.Current.Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
    }
}
