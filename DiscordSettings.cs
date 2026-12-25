using System.Text.Json;
using System.Text.Json.Nodes;

namespace PassDPI;

/// <summary>Discord'un settings.json dosyasında güncelleme adresini geçici olarak bu programa çevirir.</summary>
static class DiscordSettings
{
    const string Key = "NEW_UPDATE_ENDPOINT";
    static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "discord", "settings.json");

    public static bool Enable(int port) => Edit(json =>
    {
        json[Key] = $"http://127.0.0.1:{port}/";
        return true;
    }, create: true);

    /// <summary>Yalnızca bu programın yazdığı ayarı siler.</summary>
    public static void Disable() => Edit(json =>
        json[Key] is JsonValue value && value.TryGetValue(out string? url) &&
        url.StartsWith("http://127.0.0.1:", StringComparison.Ordinal) && json.Remove(Key), create: false);

    static bool Edit(Func<JsonObject, bool> change, bool create)
    {
        try
        {
            if (!File.Exists(FilePath) && !create) return false;
            var text = File.Exists(FilePath) ? File.ReadAllText(FilePath) : "";
            // Dosya bozuksa JsonException oluşur ve dosyaya dokunulmaz.
            var json = string.IsNullOrWhiteSpace(text) ? new JsonObject() : JsonNode.Parse(text)!.AsObject();
            if (!change(json)) return true;

            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true })) json.WriteTo(writer);
            File.WriteAllBytes(FilePath, buffer.ToArray());
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            Log.Write($"Discord ayarı değiştirilemedi: {e.Message}");
            return false;
        }
    }
}
