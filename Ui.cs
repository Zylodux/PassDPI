using System.Runtime.InteropServices;
using System.Text;

namespace PassDPI;

/// <summary>PassDPI konsol arayüzü.</summary>
static class Ui
{
    const int StdOutputHandle = -11;
    const uint EnableVirtualTerminalProcessing = 0x0004;

    static bool _ansi = true;
    static readonly Lock _lock = new();

    static string R => _ansi ? "\x1b[0m" : "";
    static string B => _ansi ? "\x1b[1m" : "";
    static string Dim => _ansi ? "\x1b[2m" : "";
    static string White => _ansi ? "\x1b[38;2;235;235;245m" : "";
    static string Gray => _ansi ? "\x1b[38;2;120;120;140m" : "";
    static string Purple => _ansi ? "\x1b[38;2;150;110;255m" : "";
    static string Green => _ansi ? "\x1b[38;2;80;230;150m" : "";
    static string Yellow => _ansi ? "\x1b[38;2;255;200;90m" : "";
    static string Red => _ansi ? "\x1b[38;2;255;95;110m" : "";

    [DllImport("kernel32.dll")]
    static extern IntPtr GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll")]
    static extern bool GetConsoleMode(IntPtr hConsoleHandle, out uint lpMode);

    [DllImport("kernel32.dll")]
    static extern bool SetConsoleMode(IntPtr hConsoleHandle, uint dwMode);

    public static void Start(string subtitle = "Discord erişim aracı")
    {
        Console.OutputEncoding = Encoding.UTF8;
        _ansi = EnableAnsi();

        try { Console.Title = "PassDPI"; } catch { }

        int width = GetLineWidth(58);
        Console.WriteLine();
        Console.WriteLine($"   {B}{White}PassDPI{R}  {Gray}•{R}  {Dim}{subtitle}{R}  {Gray}•{R}  {Purple}by Zylodux{R}");
        Console.WriteLine($"   {Gray}{new string('─', width)}{R}");
        Console.WriteLine();
    }

    /// <summary>İş bitene kadar dönen simge gösterir; bitince satırı temizler.</summary>
    public static async Task<T> SpinAsync<T>(string text, Task<T> work)
    {
        if (Console.IsOutputRedirected)
        {
            Console.WriteLine($"   ... {text}");
            return await work;
        }

        const string frames = "⠋⠙⠹⠸⠼⠴⠦⠧⠇⠏";
        using var cts = new CancellationTokenSource();
        HideCursor();

        var spinner = Task.Run(async () =>
        {
            for (int i = 0; !cts.Token.IsCancellationRequested; i++)
            {
                WriteStatus($"{Purple}{frames[i % frames.Length]}{R}  {White}{text}{R}");
                try { await Task.Delay(80, cts.Token); }
                catch (TaskCanceledException) { break; }
            }
        });

        try
        {
            return await work;
        }
        finally
        {
            await cts.CancelAsync();
            await spinner;
            ClearLine();
        }
    }

    public static void Ready(string message = "Discord'a giriş yapabilirsiniz.", string hint = "Bu pencereyi açık bırakın.")
    {
        lock (_lock)
        {
            WriteStatus($"{Green}●{R}  {B}{Green}HAZIR{R}");
            Console.WriteLine();
            Console.WriteLine($"      {White}{message}{R}");
            Console.WriteLine($"      {Gray}{hint}{R}");
            Console.WriteLine();
        }
    }

    public static void Warn(string text)
    {
        lock (_lock)
        {
            WriteStatus($"{Yellow}●{R}  {White}{text}{R}");
        }
    }

    public static void Error(string text, string? detail = null)
    {
        lock (_lock)
        {
            WriteStatus($"{Red}●{R}  {White}{text}{R}");
            Console.WriteLine();

            if (string.IsNullOrWhiteSpace(detail)) return;
            foreach (var line in detail.Split('\n'))
                Console.WriteLine($"      {Gray}{line.TrimEnd()}{R}");
            Console.WriteLine();
        }
    }

    static bool _togglesDrawn;

    /// <summary>Açık/kapalı ayarları gösterir; her çağrıda aynı satırların üstüne yazar.</summary>
    public static void Toggles(params (string Key, string Text, bool On)[] items)
    {
        lock (_lock)
        {
            if (_togglesDrawn && _ansi && items.Length > 1) Console.Write($"\x1b[{items.Length - 1}A");
            for (int i = 0; i < items.Length; i++)
            {
                var (key, text, on) = items[i];
                if (i > 0) Console.WriteLine();
                WriteStatus($"{Purple}[{key}]{R} {White}{text}:{R} {(on ? $"{Green}AÇIK  {R}" : $"{Gray}KAPALI{R}")}");
            }
            _togglesDrawn = true;
        }
    }

    static void WriteStatus(string text)
    {
        if (_ansi) Console.Write($"\r\x1b[2K   {text}");
        else Console.Write($"\r   {text}");
    }

    static void ClearLine()
    {
        if (_ansi) Console.Write("\r\x1b[2K");
    }

    static void HideCursor()
    {
        try { Console.CursorVisible = false; } catch { }
    }

    static int GetLineWidth(int preferred)
    {
        try { return Math.Clamp(Console.WindowWidth - 6, 20, preferred); }
        catch { return preferred; }
    }

    static bool EnableAnsi()
    {
        if (Console.IsOutputRedirected) return false;

        var handle = GetStdHandle(StdOutputHandle);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1)) return false;
        if (!GetConsoleMode(handle, out uint mode)) return false;

        return SetConsoleMode(handle, mode | EnableVirtualTerminalProcessing);
    }
}
