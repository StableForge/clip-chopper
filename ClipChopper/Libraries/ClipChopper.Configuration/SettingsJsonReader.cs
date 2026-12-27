using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;

namespace ClipChopper.Configuration;

internal sealed class SettingsJsonReader(string path)
{
    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private static readonly Encoding[] SettingsEncodings =
    [
        new UTF32Encoding(bigEndian: false, byteOrderMark: true, throwOnInvalidCharacters: true),
        new UTF32Encoding(bigEndian: true, byteOrderMark: true, throwOnInvalidCharacters: true),
        new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true),
        new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true),
        new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true),
    ];

    private readonly string _json = ReadJson(path);

    public static void AddDefaults(ConfigurationManager configuration)
    {
        using var defaults = typeof(SettingsFile).Assembly.GetManifestResourceStream(typeof(SettingsFile), SettingsFile.FileName)
            ?? throw new InvalidOperationException($"The application is missing the embedded {SettingsFile.FileName} resource.");
        configuration.AddJsonStream(defaults);
    }

    public void AddTo(ConfigurationManager configuration)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(_json));
        try
        {
            configuration.AddJsonStream(stream);
        }
        catch (Exception error) when (error is JsonException or FormatException or InvalidOperationException)
        {
            // The reader reports half of a surrogate pair as InvalidOperationException.
            throw new InvalidDataException("Invalid settings file.", error);
        }
    }

    public JsonNode? ReadForUpdate()
    {
        var root = JsonNode.Parse(_json, new JsonNodeOptions { PropertyNameCaseInsensitive = true }, JsonOptions);
        if (_json.Contains("\\u", StringComparison.Ordinal))
        {
            // Validate escaped characters before the update can remove a malformed key or value.
            _ = root?.ToJsonString();
        }
        return root;
    }

    public bool HasStructuredValue(string key)
    {
        using var document = JsonDocument.Parse(_json, JsonOptions);
        return Find(document.RootElement, key);

        static bool Find(JsonElement parent, string remaining)
        {
            foreach (var property in parent.EnumerateObject())
            {
                if (remaining.Equals(property.Name, StringComparison.OrdinalIgnoreCase))
                {
                    if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                    {
                        return true;
                    }
                }
                else if (property.Value.ValueKind == JsonValueKind.Object &&
                    remaining.StartsWith(property.Name + ConfigurationPath.KeyDelimiter, StringComparison.OrdinalIgnoreCase) &&
                    Find(property.Value, remaining[(property.Name.Length + 1)..]))
                {
                    return true;
                }
            }
            return false;
        }
    }

    private static string ReadJson(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            // The UTF-32 LE marker starts with the UTF-16 LE marker.
            foreach (var encoding in SettingsEncodings)
            {
                if (bytes.AsSpan().StartsWith(encoding.Preamble))
                {
                    return encoding.GetString(bytes.AsSpan(encoding.Preamble.Length));
                }
            }
            return SettingsEncodings[^1].GetString(bytes);
        }
        catch (DecoderFallbackException error)
        {
            throw new InvalidDataException("Invalid settings file.", error);
        }
    }
}
