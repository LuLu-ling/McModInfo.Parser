using System.IO.Compression;
using System.Text.Json;

namespace JarInJarParser.Tests;

/// <summary>
/// Parses real mods and checks every node against an independent implementation built on
/// <see cref="ZipArchive"/> and <see cref="JsonDocument"/>. Set <c>JARINJAR_SAMPLES</c> to a folder containing mod
/// jars (searched recursively); defaults to <c>~/Documents/minecraft/versions</c>. Skipped when absent.
/// </summary>
public class RealModsTests
{
    private static readonly string SamplesRoot = Environment.GetEnvironmentVariable("JARINJAR_SAMPLES")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents", "minecraft", "versions");

    private static readonly JsonDocumentOptions LenientJson = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    [Fact]
    public async Task Every_real_mod_matches_an_independent_reading()
    {
        var mods = FindMods();
        var results = await JarParser.Default.ParseManyAsync(mods, cancellationToken: TestContext.Current.CancellationToken);

        foreach (var result in results)
        {
            Assert.True(result.Succeeded, $"{result.Path}: {result.Error}");
            Verify(result.Jar, File.ReadAllBytes(result.Path));
            Assert.All(result.Jar.DescendantsAndSelf(), jar => Assert.Empty(jar.Problems));
            Assert.All(result.Jar.DescendantsAndSelf().SelectMany(jar => jar.Mods), mod => Assert.DoesNotContain("${", mod.Version ?? ""));
        }
    }

    [Fact]
    public void Known_mods_have_the_expected_trees()
    {
        var mods = FindMods().ToDictionary(path => Path.GetFileName(path));

        if (mods.TryGetValue("Connector-1.0.0-beta.49+1.20.1.jar", out var connector))
        {
            var inner = Assert.Single(JarParser.Default.Parse(connector).NestedJars);
            Assert.Equal(JarInJarSource.Manifest, inner.Source);
            Assert.Equal(new ModInfo(ModLoader.Forge, "connectormod", "1.0.0-beta.49+1.20.1", "Connector"), Assert.Single(inner.Mods));
            Assert.Contains(inner.Descendants(), jar => jar.Artifact?.Name == "MixinExtras");
        }

        if (mods.TryGetValue("tacz-forge-1.20.1-1.2.0-hotfix2.jar", out var tacz))
        {
            var root = JarParser.Default.Parse(tacz);
            Assert.Equal(6, root.NestedJars.Count);
            Assert.Contains(root.NestedJars, jar => jar.Artifact == new MavenArtifact("org.apache.commons", "commons-math3", "3.6.1", "[3.6.1,)"));
            Assert.Equal(3, root.Descendants().Max(jar => jar.Depth));
        }
    }

    private static string[] FindMods()
    {
        Assert.SkipUnless(Directory.Exists(SamplesRoot), $"No sample mods at {SamplesRoot}.");
        var mods = Directory.GetFiles(SamplesRoot, "*.jar", SearchOption.AllDirectories)
            .Where(path => Path.GetFileName(Path.GetDirectoryName(path)) == "mods")
            .ToArray();
        Assert.SkipWhen(mods.Length == 0, $"No mods folders under {SamplesRoot}.");
        return mods;
    }

    private static void Verify(JarNode node, byte[] jar)
    {
        using var zip = new ZipArchive(new MemoryStream(jar));
        Assert.Equal(jar.Length, node.Size);
        Assert.Equal(DeclaredJars(zip).Order(), node.NestedJars.Select(nested => nested.Path).Order());

        foreach (var nested in node.NestedJars)
        {
            var entry = zip.GetEntry(nested.Path);
            Assert.NotNull(entry);
            using var stream = new MemoryStream();
            using (var content = entry.Open())
            {
                content.CopyTo(stream);
            }

            Verify(nested, stream.ToArray());
        }
    }

    private static HashSet<string> DeclaredJars(ZipArchive zip)
    {
        var paths = new HashSet<string>();
        if (Json(zip, "fabric.mod.json") is { } fabric && fabric.RootElement.TryGetProperty("jars", out var fabricJars))
        {
            paths.UnionWith(fabricJars.EnumerateArray().Select(jar => jar.GetProperty("file").GetString()!));
        }

        if (Json(zip, "quilt.mod.json") is { } quilt && quilt.RootElement.GetProperty("quilt_loader").TryGetProperty("jars", out var quiltJars))
        {
            paths.UnionWith(quiltJars.EnumerateArray().Select(jar => jar.GetString()!));
        }

        if (Json(zip, "META-INF/jarjar/metadata.json") is { } jarJar)
        {
            paths.UnionWith(jarJar.RootElement.GetProperty("jars").EnumerateArray().Select(jar => jar.GetProperty("path").GetString()!));
        }

        if (zip.GetEntry("META-INF/MANIFEST.MF") is { } manifestEntry)
        {
            using var reader = new StreamReader(manifestEntry.Open());
            var manifest = reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n ", "", StringComparison.Ordinal);
            foreach (var line in manifest.Split('\n').TakeWhile(line => line.Length > 0))
            {
                if (line.StartsWith("ContainedDeps:", StringComparison.Ordinal) || line.StartsWith("Embedded-Dependencies-Mod:", StringComparison.Ordinal))
                {
                    paths.UnionWith(line[(line.IndexOf(':', StringComparison.Ordinal) + 1)..].Split([' ', ','], StringSplitOptions.RemoveEmptyEntries));
                }
            }
        }

        return paths;
    }

    private static JsonDocument? Json(ZipArchive zip, string path)
    {
        if (zip.GetEntry(path) is not { } entry)
        {
            return null;
        }

        using var stream = entry.Open();
        return JsonDocument.Parse(stream, LenientJson);
    }
}
