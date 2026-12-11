using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace McModInfo.Parser.Tests;

/// <summary>
/// Parses real mods and checks every node against an independent implementation built on <see cref="ZipArchive"/>,
/// <see cref="JsonDocument"/> and regular expressions. <c>MCMODINFO_SAMPLES</c> lists sample folders (separated by
/// <see cref="Path.PathSeparator"/>); by default <c>~/Documents/minecraft/versions</c> (its <c>mods</c> folders),
/// <c>~/Downloads/legacy-fabric</c> and <c>~/Downloads/liteloader</c>. Skipped when none exist.
/// </summary>
public partial class RealModsTests
{
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static readonly string[] SampleRoots = Environment.GetEnvironmentVariable("MCMODINFO_SAMPLES")?.Split(Path.PathSeparator)
        ?? [Path.Combine(Home, "Documents", "minecraft", "versions"), Path.Combine(Home, "Downloads", "legacy-fabric"), Path.Combine(Home, "Downloads", "liteloader")];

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
            Assert.All(result.Jar.GetDependencyLinks(), link => Assert.True(!link.IsResolved || link.Provider.Id == link.Dependency.ModId || link.Provider.Provides.Contains(link.Dependency.ModId)));
        }
    }

    [Fact]
    public void Known_mods_have_the_expected_trees()
    {
        var mods = FindMods().ToDictionary(path => Path.GetFileName(path));
        JarNode? Parse(string name) => mods.TryGetValue(name, out var path) ? JarParser.Default.Parse(path) : null;

        if (Parse("Connector-1.0.0-beta.49+1.20.1.jar") is { } connector)
        {
            var inner = Assert.Single(connector.NestedJars);
            Assert.Equal(JarInJarSource.Manifest, inner.Source);
            var mod = Assert.Single(inner.Mods);
            Assert.Equal((ModLoader.Forge, "connectormod", "1.0.0-beta.49+1.20.1", "Connector"), (mod.Loader, mod.Id, mod.Version, mod.Name));
            Assert.Contains(inner.Descendants(), jar => jar.Artifact?.Name == "MixinExtras");
        }

        if (Parse("tacz-forge-1.20.1-1.2.0-hotfix2.jar") is { } tacz)
        {
            Assert.Equal(6, tacz.NestedJars.Count);
            Assert.Contains(tacz.NestedJars, jar => jar.Artifact == new MavenArtifact("org.apache.commons", "commons-math3", "3.6.1", "[3.6.1,)"));
            Assert.Equal(3, tacz.Descendants().Max(jar => jar.Depth));
        }

        if (Parse("sodium-fabric-0.8.14-beta.2+mc1.21.1.jar") is { } sodium)
        {
            var link = Assert.Single(sodium.GetDependencyLinks(), l => l.Jar == sodium && l.Dependency.ModId == "fabric-block-view-api-v2");
            Assert.Equal("META-INF/jars/fabric-block-view-api-v2-1.0.11+ebb2264e19.jar", link.ProviderJar?.Path);
        }

        if (Parse("CrashAssistant-fabric-1.13.2-1.11.12.jar") is { } crashAssistant)
        {
            Assert.Equal(ModLoader.LegacyFabric, Assert.Single(crashAssistant.Mods).Loader);
        }

        if (Parse("InstaRestock-Mod-3.0.0.jar") is { } instaRestock)
        {
            Assert.Equal([ModLoader.Fabric, ModLoader.LegacyFabric, ModLoader.NeoForge, ModLoader.Forge], instaRestock.Mods.Select(m => m.Loader));
        }

        if (Parse("litematica-liteloader-1.12.2-0.31.4.zip") is { } litematica)
        {
            var mod = Assert.Single(litematica.Mods);
            Assert.Equal((ModLoader.LiteLoader, "litematica", "https://www.curseforge.com/minecraft/mc-mods/litematica"), (mod.Loader, mod.Id, mod.Url));
            Assert.Equal([new ModDependency("minecraft", "1.12.2", DependencyKind.Required), new ModDependency("malilib", null, DependencyKind.Required)], mod.Dependencies);
        }

        if (Parse("legacy-fabric-api-1.13.5.jar") is { } legacyFabricApi)
        {
            Assert.All(legacyFabricApi.DescendantsAndSelf().SelectMany(jar => jar.Mods).Where(m => m.Id.StartsWith("legacy-fabric", StringComparison.Ordinal)),
                mod => Assert.Equal(ModLoader.LegacyFabric, mod.Loader));
            Assert.Contains(legacyFabricApi.GetDependencyLinks(), l => l.IsResolved && l.Dependency.ModId == "legacy-fabric-lifecycle-events-v1-common");
        }
    }

    private static string[] FindMods()
    {
        var roots = SampleRoots.Where(Directory.Exists).ToArray();
        Assert.SkipWhen(roots.Length == 0, $"No sample mods at {string.Join(", ", SampleRoots)}.");
        var mods = roots
            .SelectMany(root => Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .Where(path => Path.GetExtension(path) is ".jar" or ".zip" or ".litemod")
                .Where(path => Path.GetFileName(root) != "versions" || Path.GetFileName(Path.GetDirectoryName(path)) == "mods"))
            .ToArray();
        Assert.SkipWhen(mods.Length == 0, "No mod files in the sample folders.");
        return mods;
    }

    private static void Verify(JarNode node, byte[] jar)
    {
        using var zip = new ZipArchive(new MemoryStream(jar));
        Assert.Equal(jar.Length, node.Size);
        Assert.Equal(DeclaredJars(zip).Order(), node.NestedJars.Select(nested => nested.Path).Order());
        VerifyMods(node, zip);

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

    private static void VerifyMods(JarNode node, ZipArchive zip)
    {
        if (Json(zip, "fabric.mod.json") is { } fabric)
        {
            var root = fabric.RootElement;
            var mods = node.Mods.Where(m => m.Loader is ModLoader.Fabric or ModLoader.LegacyFabric && m.Id == root.GetProperty("id").GetString()).ToArray();
            Assert.InRange(mods.Length, 1, 2); // Both eras when the Minecraft range spans them.
            Assert.All(mods, mod => Assert.Equal((Text(root, "version"), Text(root, "name"), Text(root, "description")), (mod.Version, mod.Name, mod.Description)));
        }

        if (Json(zip, "quilt.mod.json") is { } quilt)
        {
            var loader = quilt.RootElement.GetProperty("quilt_loader");
            Assert.Contains(node.Mods, m => m.Loader == ModLoader.Quilt && m.Id == loader.GetProperty("id").GetString() && m.Version == Text(loader, "version"));
        }

        if (Json(zip, "litemod.json") is { } liteMod)
        {
            var root = liteMod.RootElement;
            Assert.Contains(node.Mods, m => m.Loader == ModLoader.LiteLoader && m.Id == Text(root, "name") && m.Version == Text(root, "version"));
        }

        foreach (var path in new[] { "META-INF/mods.toml", "META-INF/neoforge.mods.toml" })
        {
            if (zip.GetEntry(path) is { } toml && ModIdPattern().Match(new StreamReader(toml.Open()).ReadToEnd()) is { Success: true } match)
            {
                Assert.Contains(node.Mods, m => m.Loader is ModLoader.Forge or ModLoader.NeoForge && m.Id == match.Groups[1].Value);
            }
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

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static JsonDocument? Json(ZipArchive zip, string path)
    {
        if (zip.GetEntry(path) is not { } entry)
        {
            return null;
        }

        using var stream = entry.Open();
        return JsonDocument.Parse(stream, LenientJson);
    }

    [GeneratedRegex("""\[\[\s*mods\s*\]\][^\[]*?modId\s*=\s*["']([^"']+)["']""")]
    private static partial Regex ModIdPattern();
}
