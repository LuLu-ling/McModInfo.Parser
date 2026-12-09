using System.Text;
using System.Text.Json;

namespace JarInJarParser.Metadata;

/// <summary>Helpers for forward-only, allocation-free reading of lenient JSON with <see cref="Utf8JsonReader"/>.</summary>
internal static class Json
{
    private static readonly JsonReaderOptions Options = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Creates a reader positioned inside the root object.</summary>
    /// <exception cref="InvalidDataException">The root value is not an object.</exception>
    public static Utf8JsonReader ReadRootObject(ReadOnlySpan<byte> utf8)
    {
        var reader = new Utf8JsonReader(utf8.StartsWith(Encoding.UTF8.Preamble) ? utf8[3..] : utf8, Options);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            throw new InvalidDataException("The JSON root is not an object.");
        }

        return reader;
    }

    /// <summary>Advances to the next property name of the current object; <see langword="false"/> at its end.</summary>
    public static bool NextProperty(ref Utf8JsonReader reader) =>
        reader.Read() && reader.TokenType == JsonTokenType.PropertyName;

    /// <summary>Advances to the next item of the current array; <see langword="false"/> at its end.</summary>
    public static bool NextItem(ref Utf8JsonReader reader) =>
        reader.Read() && reader.TokenType != JsonTokenType.EndArray;

    /// <summary>Reads a property value; enters it when it is an object, otherwise skips it.</summary>
    public static bool EnterObject(ref Utf8JsonReader reader) => Enter(ref reader, JsonTokenType.StartObject);

    /// <summary>Reads a property value; enters it when it is an array, otherwise skips it.</summary>
    public static bool EnterArray(ref Utf8JsonReader reader) => Enter(ref reader, JsonTokenType.StartArray);

    /// <summary>Reads a property value as text: strings, numbers and booleans; <see langword="null"/> otherwise.</summary>
    public static string? ReadString(ref Utf8JsonReader reader)
    {
        reader.Read();
        return GetString(ref reader);
    }

    /// <summary>The current scalar token as text; containers are skipped and yield <see langword="null"/>.</summary>
    public static string? GetString(ref Utf8JsonReader reader)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return reader.GetString();
            case JsonTokenType.Number or JsonTokenType.True or JsonTokenType.False:
                return Encoding.UTF8.GetString(reader.ValueSpan);
            default:
                reader.Skip();
                return null;
        }
    }

    /// <summary>Skips a property value.</summary>
    public static void SkipValue(ref Utf8JsonReader reader)
    {
        reader.Read();
        reader.Skip();
    }

    private static bool Enter(ref Utf8JsonReader reader, JsonTokenType start)
    {
        reader.Read();
        if (reader.TokenType == start)
        {
            return true;
        }

        reader.Skip();
        return false;
    }
}
