using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RigPolice.Probe.Cli;

internal static class Json
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // Written to a file, never into HTML.
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static void Save<T>(string path, T document)
    {
        File.WriteAllText(path, JsonSerializer.Serialize(document, Options));
        Console.Error.WriteLine($"Saved to {path}");
    }
}
