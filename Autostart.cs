using Microsoft.Win32;

namespace PassDPI;

/// <summary>Programın Windows açılınca arka planda başlaması (yalnızca bu kullanıcı için).</summary>
static class Autostart
{
    const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "PassDPI";
    public const string HiddenArgument = "--arkada";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
            return key?.GetValue(ValueName) is string;
        }
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
        if (enabled) key.SetValue(ValueName, $"\"{Environment.ProcessPath}\" {HiddenArgument}");
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
