using System.Text.Encodings.Web;
using System.Text.Json;

namespace Net.Code.ADONet.Tool;

/// <summary>The JSON of every command: indented, camel case, the same line endings on every platform.</summary>
internal static class Json
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        NewLine = "\n",
        // the output is for files, terminals and agents, not for HTML
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options) + "\n";
}
