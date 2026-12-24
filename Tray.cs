using System.Runtime.InteropServices;

namespace PassDPI;

/// <summary>Sağ alttaki simge. Pencere küçültülünce görev çubuğundan kalkar, simgeden geri açılır.</summary>
static class Tray
{
    const uint RootOwner = 3;
    const int Hide = 0, Restore = 9;

    [DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow();
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);

    static IntPtr hidden;
    static bool tipShown, startHidden;

    /// <param name="inBackground">Pencere açılır açılmaz sağ alta alınır.</param>
    public static void Start(bool inBackground)
    {
        startHidden = tipShown = inBackground;
        // Simge menüsü kendi mesaj döngüsüne ihtiyaç duyar.
        var thread = new Thread(Run) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    static void Run()
    {
        using var stream = typeof(Tray).Assembly.GetManifestResourceStream("PassDPI.ico")!;
        using var icon = new Icon(stream, SystemInformation.SmallIconSize);
        using var menu = new ContextMenuStrip();
        using var tray = new NotifyIcon { Icon = icon, Text = "PassDPI", ContextMenuStrip = menu, Visible = true };

        menu.Items.Add("Göster", null, (_, _) => ShowConsole());
        menu.Items.Add("Çıkış", null, (_, _) =>
        {
            ShowConsole();
            tray.Visible = false;
            Environment.Exit(0); // ayarlar ProcessExit'te geri alınır
        });
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowConsole(); };
        // Bilgisayar kapanırken de ayarlar geri alınır.
        Microsoft.Win32.SystemEvents.SessionEnding += (_, _) => Program.Restore();

        using var timer = new System.Windows.Forms.Timer { Interval = 200 };
        timer.Tick += (_, _) => HideIfMinimized(tray);
        timer.Start();
        Application.Run();
    }

    static void HideIfMinimized(NotifyIcon tray)
    {
        if (hidden != IntPtr.Zero) return;

        // Windows Terminal'de asıl pencere, konsol penceresinin sahibidir.
        var window = GetAncestor(GetConsoleWindow(), RootOwner);
        if (window == IntPtr.Zero || !IsWindowVisible(window) || !(startHidden || IsIconic(window))) return;

        startHidden = false;
        ShowWindow(window, Hide);
        hidden = window;
        if (tipShown) return;
        tipShown = true;
        tray.ShowBalloonTip(3000, "PassDPI", "Arka planda çalışıyor. Açmak için simgeye tıklayın.", ToolTipIcon.None);
    }

    static void ShowConsole()
    {
        var window = hidden != IntPtr.Zero ? hidden : GetAncestor(GetConsoleWindow(), RootOwner);
        if (window == IntPtr.Zero) return;
        if (hidden != IntPtr.Zero || IsIconic(window)) ShowWindow(window, Restore);
        SetForegroundWindow(window);
        hidden = IntPtr.Zero;
    }
}
