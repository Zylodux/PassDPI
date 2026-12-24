using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

namespace PassDPI;

/// <summary>Şifreli DNS (DoH). Sağlayıcının sahte DNS yanıtlarını devre dışı bırakır.</summary>
static class Doh
{
    static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false })
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    static readonly string[] Servers = ["https://1.1.1.1/dns-query", "https://8.8.8.8/resolve"];
    static readonly ConcurrentDictionary<string, (IPAddress[] Ips, DateTime Expires)> Cache = new();

    public static async Task<IPAddress[]> ResolveAsync(string host)
    {
        if (IPAddress.TryParse(host, out var literal)) return [literal];
        if (Cache.TryGetValue(host, out var hit) && hit.Expires > DateTime.UtcNow) return hit.Ips;

        foreach (var server in Servers)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get,
                    $"{server}?name={Uri.EscapeDataString(host)}&type=A");
                request.Headers.Add("accept", "application/dns-json");
                using var response = await Http.SendAsync(request);
                response.EnsureSuccessStatusCode();
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

                if (!json.RootElement.TryGetProperty("Answer", out var answers)) continue;
                var ips = answers.EnumerateArray()
                    .Where(a => a.GetProperty("type").GetInt32() == 1)
                    .Select(a => IPAddress.Parse(a.GetProperty("data").GetString()!))
                    .ToArray();
                if (ips.Length == 0) continue;

                Cache[host] = (ips, DateTime.UtcNow.AddMinutes(5));
                return ips;
            }
            catch (Exception e)
            {
                Log.Write($"DoH hatası ({server}): {e.Message}");
            }
        }
        return [];
    }
}
