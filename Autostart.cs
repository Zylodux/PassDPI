using Microsoft.Win32;

namespace PassDPI;

enum StartMode
{
    Off,        // Windows ile başlamaz
    Background, // Windows ile başlar, sağ altta simgesi görünür
    Invisible   // Windows ile başlar, simgesi de görünmez
}

/// <summary>Programın Windows açılınca arka planda başlaması (yalnızca bu kullanıcı için).</summary>
static class Autostart
{
    const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "PassDPI";
    public const string BackgroundArgument = "--arkada";
    public const string InvisibleArgument = "--gizli";

    public static StartMode Mode
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
            if (key?.GetValue(ValueName) is not string command) return StartMode.Off;
            return command.EndsWith(InvisibleArgument, StringComparison.Ordinal)
                ? StartMode.Invisible
                : StartMode.Background;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
            if (value == StartMode.Off)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                return;
            }
            var argument = value == StartMode.Invisible ? InvisibleArgument : BackgroundArgument;
            key.SetValue(ValueName, $"\"{Environment.ProcessPath}\" {argument}");
        }
    }
}
