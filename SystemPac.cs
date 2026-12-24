using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PassDPI;

/// <summary>
/// Windows'un otomatik proxy ayarını geçici olarak açar. Yalnızca Discord adresleri
/// programdan geçer, program kapanınca ayar geri alınır.
/// </summary>
static class SystemPac
{
    const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    const string ValueName = "AutoConfigURL";
    public const string FileName = "/passdpi.pac";

    [DllImport("wininet.dll", SetLastError = true)]
    static extern bool InternetSetOption(IntPtr internet, int option, IntPtr buffer, int length);

    /// <returns>Kullanıcının kendi proxy ayarı varsa dokunmaz ve false döner.</returns>
    public static bool Enable(int port)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
        bool hasOwnScript = key.GetValue(ValueName) is string { Length: > 0 } url && !IsOurs(url);
        bool hasOwnProxy = key.GetValue("ProxyEnable") is int and not 0;
        if (hasOwnScript || hasOwnProxy) return false;

        key.SetValue(ValueName, $"http://127.0.0.1:{port}{FileName}");
        Notify();
        return true;
    }

    /// <summary>Yalnızca bu programın yazdığı ayarı siler.</summary>
    public static void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, writable: true);
        if (key?.GetValue(ValueName) is not string url || !IsOurs(url)) return;
        key.DeleteValue(ValueName, throwOnMissingValue: false);
        Notify();
    }

    static bool IsOurs(string url) =>
        url.StartsWith("http://127.0.0.1:", StringComparison.Ordinal) &&
        url.EndsWith(FileName, StringComparison.Ordinal);

    static void Notify()
    {
        InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0); // ayarlar değişti
        InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0); // yeniden oku
    }
}
