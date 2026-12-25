using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace PassDPI;

/// <summary>Ayrıntılar ekrana değil, %LOCALAPPDATA%\PassDPI\log.txt dosyasına yazılır.</summary>
static class Log
{
    static readonly string FilePath = Path.Combine(Directory.CreateDirectory(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PassDPI")).FullName, "log.txt");
    static readonly Lock Gate = new();

    public static void Write(string message)
    {
        lock (Gate)
        {
            try { File.AppendAllText(FilePath, $"{DateTime.Now:HH:mm:ss} {message}{Environment.NewLine}"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public static void Clear()
    {
        try { File.Delete(FilePath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

static class Program
{
    static async Task Main()
    {
        // Ekran ve ayar değişikliği olmadan yalnızca sunucu: PassDPI.exe --sunucu 18881
        if (Environment.GetCommandLineArgs() is [_, "--sunucu", var fixedPort])
        {
            new ProxyServer().Start(int.Parse(fixedPort));
            await Task.Delay(Timeout.Infinite);
        }

        var args = Environment.GetCommandLineArgs();
        bool inBackground = args.Contains(Autostart.BackgroundArgument) || args.Contains(Autostart.InvisibleArgument);

        using var mutex = new Mutex(true, "PassDPI-tek-kopya", out bool first);
        if (!first)
        {
            // Gizli çalışırken exe'yi yeniden açmak pencereyi geri getirir.
            if (!inBackground) Tray.ShowRunningInstance();
            return;
        }

        Ui.Start();
        Log.Clear();

        // Ayarlar her tür kapanışta geri alınır; çökmeden kalmışsa şimdi temizlenir.
        Restore();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Restore();
        using var onClose = PosixSignalRegistration.Create(PosixSignal.SIGHUP, _ => Restore());
        using var onShutdown = PosixSignalRegistration.Create(PosixSignal.SIGTERM, _ => Restore());
        using var onCtrlC = PosixSignalRegistration.Create(PosixSignal.SIGINT, _ => Restore());

        Tray.Start(inBackground);
        if (Autostart.Mode is var mode and not StartMode.Off) Autostart.Mode = mode; // program taşındıysa yolu günceller

        var proxy = new ProxyServer();
        int port = proxy.Start(0);

        bool kasperskyShown = false;
        while (true)
        {
            var (strategy, kaspersky) = await Ui.SpinAsync("Başlatılıyor...", FindStrategyAsync());
            if (strategy is { } found)
            {
                proxy.Prefer(found);
                break;
            }
            if (kaspersky && !kasperskyShown)
            {
                kasperskyShown = true;
                Ui.Error("Kaspersky bağlantıya karışıyor.",
                    $"Güvenilir uygulamalara şu dosyayı ekleyip\n\"ağ trafiğini tarama\" seçeneğini işaretleyin:\n{Environment.ProcessPath}");
            }
            Ui.Warn("Discord'a ulaşılamadı, birazdan tekrar denenecek.");
            await Task.Delay(TimeSpan.FromSeconds(10));
        }

        // Yalnızca Discord adresleri programdan geçer.
        DiscordSettings.Enable(port);
        if (SystemPac.Enable(port))
            Ui.Ready(hint: "Pencereyi küçültürseniz sağ altta çalışmaya devam eder.");
        else
            Ui.Error("Windows'ta zaten bir proxy ayarı var.",
                "Mevcut ayara dokunulmadı. O ayarı kapatıp programı yeniden başlatın.");

        ShowAutostart();
        while (true)
        {
            switch (Console.ReadKey(true).KeyChar)
            {
                case '1':
                    Autostart.Mode = Autostart.Mode == StartMode.Off ? StartMode.Background : StartMode.Off;
                    break;
                case '2': // gizli mod, Windows ile başlatmayı da açar
                    Autostart.Mode = Autostart.Mode == StartMode.Invisible ? StartMode.Background : StartMode.Invisible;
                    break;
                default: continue;
            }
            ShowAutostart();
        }
    }

    static void ShowAutostart()
    {
        var mode = Autostart.Mode;
        Ui.Toggles(
            ("1", "Windows ile arka planda başlat", mode != StartMode.Off),
            ("2", "Tamamen gizli çalış (simge yok)", mode == StartMode.Invisible));
    }

    public static void Restore()
    {
        SystemPac.Disable();
        DiscordSettings.Disable();
    }

    /// <summary>Tüm yöntemleri aynı anda dener, tercih sırasına göre ilk çalışanı döndürür.</summary>
    static async Task<(Strategy? Strategy, bool Kaspersky)> FindStrategyAsync()
    {
        var kaspersky = IsInterceptedAsync();
        var tests = ProxyServer.Order.Select(s => (Strategy: s, Works: TryStrategyAsync(s))).ToArray();
        foreach (var test in tests)
            if (await test.Works)
            {
                Log.Write($"Seçilen yöntem: {test.Strategy}");
                return (test.Strategy, false);
            }
        return (null, await kaspersky);
    }

    static async Task<bool> TryStrategyAsync(Strategy strategy)
    {
        using var server = new ProxyServer(strategy);
        int testPort = server.Start(0);
        using var http = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy("127.0.0.1", testPort) })
        {
            Timeout = TimeSpan.FromSeconds(12)
        };
        try
        {
            using var response = await http.GetAsync("https://discord.com/");
            return true; // sertifika doğrulandı, gerçek sunucudan yanıt geldi
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            Log.Write($"Kontrol {strategy}: {e.GetBaseException().Message}");
            return false;
        }
    }

    /// <summary>Kaspersky'nin bu programın bağlantılarına girip girmediğine bakar.</summary>
    static async Task<bool> IsInterceptedAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var tcp = new TcpClient();
            await tcp.ConnectAsync("www.cloudflare.com", 443, timeout.Token);
            string? issuer = null;
            // Sertifika yalnızca okunur, bağlantıdan veri gönderilmez.
            using var ssl = new SslStream(tcp.GetStream(), false, (_, cert, _, _) =>
            {
                issuer = cert?.Issuer;
                return true;
            });
            await ssl.AuthenticateAsClientAsync(
                new SslClientAuthenticationOptions { TargetHost = "www.cloudflare.com" }, timeout.Token);
            return issuer?.Contains("Kaspersky", StringComparison.OrdinalIgnoreCase) == true;
        }
        catch (Exception e)
        {
            Log.Write($"Sertifika kontrolü: {e.Message}");
            return false;
        }
    }
}
