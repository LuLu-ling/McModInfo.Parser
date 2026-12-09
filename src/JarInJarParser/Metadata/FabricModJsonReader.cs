using System.Text.Json;

namespace JarInJarParser.Metadata;

/// <summary>Reads <c>fabric.mod.json</c>: the mod identity and the <c>jars[].file</c> Jar-in-Jar declarations.</summary>
internal sealed class FabricModJsonReader : IJarMetadataReader
{
    public string EntryPath => "fabric.mod.json";

    public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
    {
        var reader = Json.ReadRootObject(content);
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
            else if (reader.ValueTextEquals("name"u8))
            {
                name = Json.ReadString(ref reader);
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
            sink.AddMod(new ModInfo(ModLoader.Fabric, id, version, name));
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
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                continue;
            }

            while (Json.NextProperty(ref reader))
            {
                if (!reader.ValueTextEquals("file"u8))
                {
                    Json.SkipValue(ref reader);
                }
                else if (Json.ReadString(ref reader) is { } file)
                {
                    sink.AddNestedJar(file, JarInJarSource.Fabric);
                }
            }
        }
    }
}
