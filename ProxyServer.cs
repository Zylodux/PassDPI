using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace PassDPI;

/// <summary>Yalnızca bu bilgisayardan (127.0.0.1) erişilebilen HTTPS CONNECT proxy'si.</summary>
sealed class ProxyServer(Strategy? forced = null) : IDisposable
{
    public static readonly Strategy[] Order =
        [Strategy.Oob, Strategy.OobDisorder, Strategy.MultiSplit, Strategy.Split, Strategy.Disorder];

    static readonly string[] DiscordDomains =
    [
        "discord.com", "discord.gg", "discordapp.com", "discordapp.net", "discord.media",
        "discord.gift", "discord.new", "discord.dev", "discordcdn.com", "dis.gd"
    ];

    readonly ConcurrentDictionary<string, Strategy> known = new();
    volatile Strategy preferred = Order[0];
    TcpListener? active;
    UpdateGateway? gateway;

    /// <summary>İlk denenecek yöntemi belirler.</summary>
    public void Prefer(Strategy strategy)
    {
        preferred = strategy;
        known.Clear();
    }

    public static bool IsDiscord(string host) =>
        DiscordDomains.Any(d => host == d || host.EndsWith("." + d, StringComparison.Ordinal));

    IEnumerable<Strategy> Candidates(string host, int port)
    {
        if (forced is { } only) return [only];
        // Discord'un indirme sunucusu engelli değil ve Oob ile çalışmıyor.
        bool blocked = IsDiscord(host) && !host.EndsWith(".dl2.discordapp.net", StringComparison.Ordinal);
        Strategy[] order = blocked ? [preferred, .. Order] : [Strategy.Direct, .. Order];
        return (known.TryGetValue($"{host}:{port}", out var last) ? order.Prepend(last) : order).Distinct();
    }

    public void Dispose() => active?.Dispose();

    /// <param name="port">0 verilirse boş bir port seçilir.</param>
    public int Start(int port)
    {
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        active = listener;
        int actualPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        gateway = new UpdateGateway(actualPort);
        _ = AcceptLoopAsync(listener);
        return actualPort;
    }

    async Task AcceptLoopAsync(TcpListener listener)
    {
        while (true)
        {
            Socket client;
            try { client = await listener.AcceptSocketAsync(); }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { continue; }
            _ = Task.Run(() => HandleAsync(client));
        }
    }

    async Task HandleAsync(Socket client)
    {
        using var _ = client;
        client.NoDelay = true;
        try
        {
            using var setup = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var header = await ReadHeaderAsync(client, setup.Token);
            var request = header?.Split("\r\n") ?? [];
            var parts = request.Length > 0 ? request[0].Split(' ') : [];
            if (parts is ["GET", SystemPac.FileName, ..])
            {
                await SendPacAsync(client);
                return;
            }
            if (parts is ["GET" or "HEAD", ['/', ..], ..] && gateway is not null)
            {
                await gateway.HandleAsync(client, request);
                return;
            }
            // Ses sunucuları (discord.media) 2083 gibi başka portlar da kullanır.
            if (ParseConnect(parts) is not var (host, port) || (port != 443 && !IsDiscord(host)))
            {
                await ReplyAsync(client, "405 Method Not Allowed");
                return;
            }

            var ips = await Doh.ResolveAsync(host);
            if (ips.Length == 0)
            {
                await ReplyAsync(client, "502 Bad Gateway");
                return;
            }

            await ReplyAsync(client, "200 Connection Established");
            var hello = await ReadTlsRecordAsync(client, setup.Token);
            if (hello is null) return;

            var opened = await OpenAsync(host, ips, port, hello);
            if (opened is not var (server, firstReply)) return;

            using (server)
            {
                await ClientHello.SendAllAsync(client, firstReply);
                await Task.WhenAll(PumpAsync(client, server), PumpAsync(server, client));
            }
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or IOException or ObjectDisposedException) { }
        catch (Exception e) { Log.Write($"Beklenmeyen hata: {e}"); }
    }

    /// <summary>Yanıt gelene kadar yöntemleri sırayla dener, işe yarayanı hatırlar.</summary>
    async Task<(Socket, byte[])?> OpenAsync(string host, IPAddress[] ips, int port, byte[] hello)
    {
        int i = 0;
        foreach (var strategy in Candidates(host, port))
        {
            var ip = ips[i++ % ips.Length];
            var server = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await server.ConnectAsync(new IPEndPoint(ip, port), timeout.Token);
                await ClientHello.SendAsync(server, hello, strategy);

                var buffer = new byte[16384];
                int n = await server.ReceiveAsync(buffer, timeout.Token);
                if (n > 0 && buffer[0] == 0x16) // sunucudan gerçek handshake yanıtı
                {
                    if (!known.TryGetValue($"{host}:{port}", out var old) || old != strategy)
                    {
                        known[$"{host}:{port}"] = strategy;
                        Log.Write($"{host}:{port}: {strategy}");
                    }
                    return (server, buffer[..n]);
                }
                Log.Write($"{host} {strategy}: geçersiz yanıt");
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException)
            {
                Log.Write($"{host} ({ip}) {strategy}: {(e is SocketException s ? s.SocketErrorCode : "zaman aşımı")}");
            }
            server.Dispose();
        }
        return null;
    }

    static async Task PumpAsync(Socket from, Socket to)
    {
        var buffer = new byte[65536];
        try
        {
            int n;
            while ((n = await from.ReceiveAsync(buffer)) > 0)
                await ClientHello.SendAllAsync(to, buffer.AsMemory(0, n));
            to.Shutdown(SocketShutdown.Send);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            from.Dispose();
            to.Dispose();
        }
    }

    static (string Host, int Port)? ParseConnect(string[] parts)
    {
        if (parts.Length < 2 || parts[0] != "CONNECT") return null;
        int colon = parts[1].LastIndexOf(':');
        return colon > 0 && int.TryParse(parts[1][(colon + 1)..], out int port)
            ? (parts[1][..colon].Trim('[', ']').ToLowerInvariant(), port)
            : null;
    }

    static async Task<string?> ReadHeaderAsync(Socket client, CancellationToken ct)
    {
        // Başlığın ötesini okumamak için bayt bayt ilerler.
        var header = new List<byte>(256);
        var one = new byte[1];
        while (header.Count < 16384)
        {
            if (await client.ReceiveAsync(one, ct) == 0) return null;
            header.Add(one[0]);
            if (header.Count >= 4 && header[^1] == '\n' && header[^2] == '\r' && header[^3] == '\n')
                return Encoding.ASCII.GetString([.. header]);
        }
        return null;
    }

    static async Task<byte[]?> ReadTlsRecordAsync(Socket client, CancellationToken ct)
    {
        var head = new byte[5];
        if (!await FillAsync(client, head, ct)) return null;
        var record = new byte[5 + (head[3] << 8 | head[4])];
        head.CopyTo(record, 0);
        return await FillAsync(client, record.AsMemory(5), ct) ? record : null;
    }

    static async Task<bool> FillAsync(Socket socket, Memory<byte> buffer, CancellationToken ct)
    {
        while (buffer.Length > 0)
        {
            int n = await socket.ReceiveAsync(buffer, ct);
            if (n == 0) return false;
            buffer = buffer[n..];
        }
        return true;
    }

    /// <summary>Tarayıcıya hangi adreslerin programdan geçeceğini söyleyen betik.</summary>
    static async Task SendPacAsync(Socket client)
    {
        int port = ((IPEndPoint)client.LocalEndPoint!).Port;
        var domains = string.Join(",", DiscordDomains.Select(d => $"\"{d}\""));
        var body = $$"""
            function FindProxyForURL(url, host) {
              var domains = [{{domains}}];
              for (var i = 0; i < domains.length; i++)
                if (host == domains[i] || dnsDomainIs(host, "." + domains[i]))
                  return "PROXY 127.0.0.1:{{port}}";
              return "DIRECT";
            }
            """;
        await ClientHello.SendAllAsync(client, Encoding.ASCII.GetBytes(
            "HTTP/1.1 200 OK\r\nContent-Type: application/x-ns-proxy-autoconfig\r\n" +
            $"Content-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n{body}"));
        client.Shutdown(SocketShutdown.Send);
    }

    static Task ReplyAsync(Socket client, string status) =>
        ClientHello.SendAllAsync(client, Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\n\r\n"));
}
