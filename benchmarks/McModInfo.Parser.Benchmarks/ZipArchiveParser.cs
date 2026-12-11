using System.IO.Compression;
using System.Text.Json;

namespace McModInfo.Parser.Benchmarks;

/// <summary>
/// The conventional approach, for comparison: <see cref="ZipArchive"/> over a <see cref="FileStream"/>,
/// <see cref="JsonDocument"/> for metadata, and each nested jar copied into a <see cref="MemoryStream"/>.
/// It reads only Fabric and JarJar declarations, so it does less work than <see cref="JarParser"/>.
/// </summary>
internal static class ZipArchiveParser
{
    private static readonly JsonDocumentOptions Options = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static int Parse(string path)
    {
        using var stream = File.OpenRead(path);
        return Parse(stream);
    }

    private static int Parse(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var jars = 1;
        foreach (var path in DeclaredJars(zip))
        {
            if (zip.GetEntry(path) is not { } entry)
            {
                continue;
            }

            using var nested = new MemoryStream();
            using (var content = entry.Open())
            {
                content.CopyTo(nested);
            }

            nested.Position = 0;
            jars += Parse(nested);
        }

        return jars;
    }

    private static List<string> DeclaredJars(ZipArchive zip)
    {
        var paths = new List<string>();
        if (Read(zip, "fabric.mod.json") is { } fabric)
        {
            using (fabric)
            {
                _ = fabric.RootElement.TryGetProperty("id", out _);
                if (fabric.RootElement.TryGetProperty("jars", out var jars))
                {
                    paths.AddRange(jars.EnumerateArray().Select(jar => jar.GetProperty("file").GetString()!));
                }
            }
        }

        if (Read(zip, "META-INF/jarjar/metadata.json") is { } jarJar)
        {
            using (jarJar)
            {
                paths.AddRange(jarJar.RootElement.GetProperty("jars").EnumerateArray().Select(jar => jar.GetProperty("path").GetString()!));
            }
        }

        return paths;
    }

    private static JsonDocument? Read(ZipArchive zip, string path)
    {
        if (zip.GetEntry(path) is not { } entry)
        {
            return null;
        }

        using var stream = entry.Open();
        return JsonDocument.Parse(stream, Options);
    }
}
