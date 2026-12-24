using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace PassDPI;

/// <summary>
/// Discord'un güncelleyicisi proxy kullanmadığı için güncelleme isteklerini yerelde karşılar,
/// gerçek sunucudan (sertifikası doğrulanarak) alıp iletir.
/// </summary>
sealed partial class UpdateGateway(int port)
{
    const string Prefix = "/guncelle/";
    const string DefaultHost = "updates.discord.com";
    static readonly string[] ForwardedHeaders = ["User-Agent", "Range", "If-None-Match", "Accept"];

    readonly HttpClient http = new(new SocketsHttpHandler { Proxy = new WebProxy("127.0.0.1", port) })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    [GeneratedRegex("https://([a-z0-9.-]+)/", RegexOptions.IgnoreCase)]
    private static partial Regex HttpsUrl();

    public async Task HandleAsync(Socket client, string[] headerLines)
    {
        var parts = headerLines[0].Split(' ');
        string host = DefaultHost, path = parts[1];
        if (path.StartsWith(Prefix, StringComparison.Ordinal))
        {
            int slash = path.IndexOf('/', Prefix.Length);
            if (slash > 0) (host, path) = (path[Prefix.Length..slash].ToLowerInvariant(), path[slash..]);
        }
        if (!path.StartsWith('/') || !ProxyServer.IsDiscord(host))
        {
            await SendHeadAsync(client, 403, []);
            return;
        }

        using var request = new HttpRequestMessage(new HttpMethod(parts[0]), $"https://{host}{path}");
        foreach (var line in headerLines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon > 0 && ForwardedHeaders.Contains(line[..colon], StringComparer.OrdinalIgnoreCase))
                request.Headers.TryAddWithoutValidation(line[..colon], line[(colon + 1)..].Trim());
        }

        HttpResponseMessage response;
        try { response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead); }
        catch (HttpRequestException e)
        {
            Log.Write($"Güncelleme {host}: {e.GetBaseException().Message}");
            await SendHeadAsync(client, 502, []);
            return;
        }

        using (response)
        {
            Log.Write($"Güncelleme {host}{path.Split('?')[0]}: {(int)response.StatusCode}");
            var content = response.Content;
            var headers = new List<string>();
            if (content.Headers.ContentType is { } type) headers.Add($"Content-Type: {type}");
            if (content.Headers.ContentRange is { } range) headers.Add($"Content-Range: {range}");
            if (response.Headers.ETag is { } tag) headers.Add($"ETag: {tag}");

            // Manifestteki indirme adresleri de bu programa çevrilir.
            if (content.Headers.ContentType?.MediaType == "application/json" && parts[0] == "GET")
            {
                var text = HttpsUrl().Replace(await content.ReadAsStringAsync(), m =>
                    ProxyServer.IsDiscord(m.Groups[1].Value.ToLowerInvariant())
                        ? $"http://127.0.0.1:{port}{Prefix}{m.Groups[1].Value}/"
                        : m.Value);
                var body = Encoding.UTF8.GetBytes(text);
                headers.Add($"Content-Length: {body.Length}");
                await SendHeadAsync(client, (int)response.StatusCode, headers);
                await ClientHello.SendAllAsync(client, body);
            }
            else
            {
                if (content.Headers.ContentLength is { } length) headers.Add($"Content-Length: {length}");
                await SendHeadAsync(client, (int)response.StatusCode, headers);
                if (parts[0] == "GET")
                {
                    await using var stream = await content.ReadAsStreamAsync();
                    var buffer = new byte[65536];
                    int n;
                    while ((n = await stream.ReadAsync(buffer)) > 0)
                        await ClientHello.SendAllAsync(client, buffer.AsMemory(0, n));
                }
            }
            client.Shutdown(SocketShutdown.Send);
        }
    }

    static Task SendHeadAsync(Socket client, int status, IEnumerable<string> headers) =>
        ClientHello.SendAllAsync(client, Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} {(HttpStatusCode)status}\r\n" +
            string.Concat(headers.Select(h => h + "\r\n")) +
            "Connection: close\r\n\r\n"));
}
