using System.Text.Json;

namespace JarInJarParser.Metadata;

/// <summary>Reads <c>quilt.mod.json</c>: the mod identity and the <c>quilt_loader.jars</c> Jar-in-Jar declarations.</summary>
internal sealed class QuiltModJsonReader : IJarMetadataReader
{
    public string EntryPath => "quilt.mod.json";

    public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
    {
        var reader = Json.ReadRootObject(content);
        while (Json.NextProperty(ref reader))
        {
            if (reader.ValueTextEquals("quilt_loader"u8))
            {
                ReadLoader(ref reader, sink);
            }
            else
            {
                Json.SkipValue(ref reader);
            }
        }
    }

    private static void ReadLoader(ref Utf8JsonReader reader, IJarMetadataSink sink)
    {
        if (!Json.EnterObject(ref reader))
        {
            return;
        }

        string? id = null, version = null, name = null;
        while (Json.NextProperty(ref reader))
        {
            if (reader.ValueTextEquals("id"u8))
            {
                id = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("version"u8))
            {
                version = Json.ReadString(ref reader);
            }
            else if (reader.ValueTextEquals("metadata"u8))
            {
                name = ReadName(ref reader) ?? name;
            }
            else if (reader.ValueTextEquals("jars"u8))
            {
                ReadJars(ref reader, sink);
            }
            else
            {
                Json.SkipValue(ref reader);
            }
        }

        if (id is not null)
        {
            sink.AddMod(new ModInfo(ModLoader.Quilt, id, version, name));
        }
    }

    private static void ReadJars(ref Utf8JsonReader reader, IJarMetadataSink sink)
    {
        if (!Json.EnterArray(ref reader))
        {
            return;
        }

        while (Json.NextItem(ref reader))
        {
            if (Json.GetString(ref reader) is { } path)
            {
                sink.AddNestedJar(path, JarInJarSource.Quilt);
            }
        }
    }

    private static string? ReadName(ref Utf8JsonReader reader)
    {
        string? name = null;
        if (Json.EnterObject(ref reader))
        {
            while (Json.NextProperty(ref reader))
            {
                if (reader.ValueTextEquals("name"u8))
                {
                    name = Json.ReadString(ref reader);
                }
                else
                {
                    Json.SkipValue(ref reader);
                }
            }
        }

        return name;
    }
}
