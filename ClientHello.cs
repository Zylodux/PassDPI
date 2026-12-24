using System.Buffers.Binary;
using System.Net.Sockets;

namespace PassDPI;

enum Strategy
{
    Direct,         // değişiklik yok (karşılaştırma için)
    Split,          // alan adını iki TCP parçasına böl
    MultiSplit,     // alan adını harf harf ayrı TCP parçalarında gönder
    Disorder,       // ilk parça TTL=1 ile yolda kaybolur, sonradan yeniden iletilir
    Oob,            // araya sunucunun yok saydığı acil (OOB) bir bayt koy
    OobDisorder     // ikisi birlikte
}

/// <summary>TLS ClientHello paketini DPI'ın alan adını okuyamayacağı biçimde gönderir.</summary>
static class ClientHello
{
    public static async Task SendAsync(Socket socket, byte[] record, Strategy strategy)
    {
        if (strategy == Strategy.Direct || FindName(record) is not var (start, length))
        {
            await SendAllAsync(socket, record);
            return;
        }

        int cut = start + length / 2;
        switch (strategy)
        {
            case Strategy.Split:
                await SendPartsAsync(socket, record, [cut]);
                break;

            case Strategy.MultiSplit:
                await SendPartsAsync(socket, record, [1, .. Enumerable.Range(start, length + 1)]);
                break;

            case Strategy.Disorder:
                await WithTtlAsync(socket, 1, () => SendAllAsync(socket, record.AsMemory(0, cut)));
                await SendAllAsync(socket, record.AsMemory(cut));
                break;

            case Strategy.Oob:
                SendOob(socket, record.AsSpan(0, cut));
                await Task.Delay(20);
                await SendAllAsync(socket, record.AsMemory(cut));
                break;

            case Strategy.OobDisorder:
                await WithTtlAsync(socket, 1, () => { SendOob(socket, record.AsSpan(0, cut)); return Task.CompletedTask; });
                await SendAllAsync(socket, record.AsMemory(cut));
                break;
        }
    }

    public static async Task SendAllAsync(Socket socket, ReadOnlyMemory<byte> data)
    {
        while (data.Length > 0)
            data = data[await socket.SendAsync(data)..];
    }

    static async Task SendPartsAsync(Socket socket, byte[] data, int[] cuts)
    {
        int from = 0;
        foreach (int to in cuts)
        {
            await SendAllAsync(socket, data.AsMemory(from, to - from));
            await Task.Delay(1);
            from = to;
        }
        await SendAllAsync(socket, data.AsMemory(from));
    }

    static async Task WithTtlAsync(Socket socket, short ttl, Func<Task> send)
    {
        short normal = socket.Ttl;
        socket.Ttl = ttl;
        try
        {
            await send();
            await Task.Delay(5);
        }
        finally { socket.Ttl = normal; }
    }

    static void SendOob(Socket socket, ReadOnlySpan<byte> data)
    {
        // Son bayt "acil" işaretlenir; sunucu onu akışa katmaz, DPI katar.
        socket.Send((byte[])[.. data, (byte)'a'], SocketFlags.OutOfBand);
    }

    /// <summary>SNI içindeki alan adının yerini döndürür.</summary>
    static (int Start, int Length)? FindName(byte[] b)
    {
        try
        {
            if (b[0] != 0x16 || b[5] != 0x01) return null;
            int U16(int i) => BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(i));

            int p = 5 + 4 + 2 + 32;  // kayıt + handshake başlığı + sürüm + random
            p += 1 + b[p];           // session id
            p += 2 + U16(p);         // cipher suites
            p += 1 + b[p];           // compression
            int end = p + 2 + U16(p);
            p += 2;
            while (p + 4 <= end)
            {
                int type = U16(p), size = U16(p + 2);
                if (type == 0)
                {
                    int length = U16(p + 7);
                    return length > 0 && p + 9 + length < b.Length ? (p + 9, length) : null;
                }
                p += 4 + size;
            }
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException) { }
        return null;
    }
}
