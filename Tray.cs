using System.Runtime.InteropServices;

namespace PassDPI;

/// <summary>
/// Sağ alttaki simge. Pencere küçültülünce görev çubuğundan kalkar, simgeden geri açılır.
/// Exe küçük kalsın diye WinForms yerine doğrudan Windows işlevleri kullanılır.
/// </summary>
static class Tray
{
    const int WmEndSession = 0x16, WmTimer = 0x113, WmLeftUp = 0x202, WmRightUp = 0x205, WmTray = 0x8001;
    const uint IconAdd = 0, IconModify = 1, IconDelete = 2;
    const uint HasMessage = 1, HasIcon = 2, HasTip = 4, HasInfo = 16;
    const uint RootOwner = 3;
    const int Hide = 0, Restore = 9, AnyProcess = -1;
    const int MenuShow = 1, MenuExit = 2;
    const int ExeIcon = 32512; // ApplicationIcon exe'ye bu numarayla konur

    delegate IntPtr WindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WindowClass
    {
        public uint Style;
        public IntPtr Proc;
        public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background;
        public string? MenuName;
        public string ClassName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct IconData
    {
        public int Size;
        public IntPtr Window;
        public uint Id, Flags, CallbackMessage;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public IntPtr BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    struct Message
    {
        public IntPtr Window;
        public uint Id;
        public IntPtr WParam, LParam;
        public uint Time;
        public Point Point;
        public uint Private;
    }

    [DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string? name);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(uint action, ref IconData data);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClassW(ref WindowClass windowClass);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateWindowExW(uint exStyle, string className, string title, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] static extern IntPtr DefWindowProcW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern int GetMessageW(out Message message, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessageW(ref Message message);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] static extern UIntPtr SetTimer(IntPtr window, UIntPtr id, uint interval, IntPtr callback);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")]
    static extern IntPtr LoadImageW(IntPtr instance, IntPtr name, uint type, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool AppendMenuW(IntPtr menu, uint flags, UIntPtr id, string text);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")]
    static extern int TrackPopupMenu(IntPtr menu, uint flags, int x, int y, int reserved, IntPtr window, IntPtr rect);

    // Exe yeniden açılınca çalışan kopyaya "pencereni göster" demek için.
    static readonly EventWaitHandle ShowRequest = new(false, EventResetMode.AutoReset, "PassDPI-goster");
    static readonly WindowProc Proc = OnMessage; // Windows kullandığı sürece bellekte kalmalı

    static IntPtr hidden, owner, menu;
    static IconData icon;
    static bool iconVisible, tipShown, startHidden;
    static uint taskbarCreated, interval;

    /// <summary>Zaten çalışan kopyanın penceresini açtırır.</summary>
    public static void ShowRunningInstance()
    {
        AllowSetForegroundWindow(AnyProcess);
        ShowRequest.Set();
    }

    /// <param name="inBackground">Pencere açılır açılmaz gizlenir.</param>
    public static void Start(bool inBackground)
    {
        startHidden = tipShown = inBackground;
        // Simge kendi mesaj döngüsüne ihtiyaç duyar.
        new Thread(Run) { IsBackground = true }.Start();
    }

    static void Run()
    {
        var instance = GetModuleHandleW(null);
        var windowClass = new WindowClass
        {
            Proc = Marshal.GetFunctionPointerForDelegate(Proc),
            Instance = instance,
            ClassName = "PassDPI-simge"
        };
        RegisterClassW(ref windowClass);
        taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
        // Hiç gösterilmeyen pencere: simgenin ve Windows'un kapanış mesajları buraya gelir.
        owner = CreateWindowExW(0, windowClass.ClassName, "PassDPI", 0, 0, 0, 0, 0, 0, 0, instance, 0);
        if (owner == IntPtr.Zero)
        {
            Log.Write("Simge penceresi oluşturulamadı.");
            return;
        }

        menu = CreatePopupMenu();
        AppendMenuW(menu, 0, MenuShow, "Göster");
        AppendMenuW(menu, 0, MenuExit, "Çıkış");

        icon = new IconData
        {
            Size = Marshal.SizeOf<IconData>(),
            Window = owner,
            Id = 1,
            Flags = HasMessage | HasIcon | HasTip,
            CallbackMessage = WmTray,
            Icon = LoadImageW(instance, ExeIcon, 1, GetSystemMetrics(49), GetSystemMetrics(50), 0),
            Tip = "PassDPI",
            Info = "",
            InfoTitle = ""
        };
        SetIcon(!(startHidden && Autostart.Mode == StartMode.Invisible));

        // Açılışta pencere mümkün olduğunca kısa görünsün diye önce sık bakılır.
        SetInterval(startHidden ? 20u : 200u);
        while (GetMessageW(out var message, 0, 0, 0) > 0) DispatchMessageW(ref message);
    }

    static IntPtr OnMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == WmTimer) OnTimer();
        else if (message == WmTray && (int)lParam == WmLeftUp) ShowConsole();
        else if (message == WmTray && (int)lParam == WmRightUp) ShowMenu();
        // Bilgisayar kapanırken de ayarlar geri alınır.
        else if (message == WmEndSession && wParam != IntPtr.Zero) Program.Restore();
        // Gezgin yeniden başlarsa simge kaybolur, yeniden eklenir.
        else if (message == taskbarCreated && iconVisible) Shell_NotifyIconW(IconAdd, ref icon);
        else return DefWindowProcW(window, message, wParam, lParam);
        return IntPtr.Zero;
    }

    static void SetInterval(uint milliseconds)
    {
        if (interval == milliseconds) return;
        interval = milliseconds;
        SetTimer(owner, 1, milliseconds, 0);
    }

    static void SetIcon(bool visible)
    {
        if (iconVisible == visible) return;
        iconVisible = visible;
        // Oturum yeni açılırken görev çubuğu hazır değilse TaskbarCreated gelince eklenir.
        Shell_NotifyIconW(visible ? IconAdd : IconDelete, ref icon);
    }

    static void ShowMenu()
    {
        GetCursorPos(out var point);
        SetForegroundWindow(owner); // yoksa menü dışarı tıklayınca kapanmaz
        const uint returnCommand = 0x100, rightButton = 2;
        int command = TrackPopupMenu(menu, returnCommand | rightButton, point.X, point.Y, 0, owner, 0);
        PostMessageW(owner, 0, 0, 0);

        if (command is MenuShow or MenuExit) ShowConsole();
        if (command != MenuExit) return;
        SetIcon(false);
        Environment.Exit(0); // ayarlar ProcessExit'te geri alınır
    }

    static void OnTimer()
    {
        if (ShowRequest.WaitOne(0))
        {
            startHidden = false;
            ShowConsole();
        }
        else HideIfMinimized();
        if (!startHidden) SetInterval(200);
    }

    static void HideIfMinimized()
    {
        if (hidden != IntPtr.Zero) return;

        // Windows Terminal'de asıl pencere, konsol penceresinin sahibidir.
        var window = GetAncestor(GetConsoleWindow(), RootOwner);
        if (window == IntPtr.Zero || !IsWindowVisible(window) || !(startHidden || IsIconic(window))) return;

        startHidden = false;
        ShowWindow(window, Hide);
        hidden = window;
        SetIcon(Autostart.Mode != StartMode.Invisible);
        if (tipShown || !iconVisible) return;
        tipShown = true;

        var balloon = icon;
        balloon.Flags = HasInfo;
        balloon.InfoTitle = "PassDPI";
        balloon.Info = "Arka planda çalışıyor. Açmak için simgeye tıklayın.";
        Shell_NotifyIconW(IconModify, ref balloon);
    }

    static void ShowConsole()
    {
        SetIcon(true);
        var window = hidden != IntPtr.Zero ? hidden : GetAncestor(GetConsoleWindow(), RootOwner);
        if (window == IntPtr.Zero) return;
        if (hidden != IntPtr.Zero || IsIconic(window)) ShowWindow(window, Restore);
        SetForegroundWindow(window);
        hidden = IntPtr.Zero;
    }
}
