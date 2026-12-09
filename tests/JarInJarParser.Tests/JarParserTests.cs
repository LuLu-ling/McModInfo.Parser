using System.IO.Compression;
using JarInJarParser.Tests.Support;

namespace JarInJarParser.Tests;

public class JarParserTests
{
    [Fact]
    public void Builds_the_nested_tree_recursively()
    {
        var leaf = TestJar.Fabric("leaf", "3.0");
        var middle = TestJar.Fabric("middle", "2.0", "META-INF/jars/leaf.jar").With("META-INF/jars/leaf.jar", leaf);
        var root = TestJar.Fabric("root", "1.0", "META-INF/jars/middle.jar").With("META-INF/jars/middle.jar", middle).Parse();

        Assert.Equal(["root", "middle", "leaf"], root.DescendantsAndSelf().Select(jar => jar.Mods.Single().Id));
        Assert.Equal([0, 1, 2], root.DescendantsAndSelf().Select(jar => jar.Depth));

        var leafNode = root.Descendants().Last();
        Assert.Equal("test.jar!/META-INF/jars/middle.jar!/META-INF/jars/leaf.jar", leafNode.FullPath);
        Assert.Same(root, leafNode.Parent!.Parent);
        Assert.Equal(JarInJarSource.Fabric, leafNode.Source);
        Assert.Equal(JarInJarSource.None, root.Source);
        Assert.All(root.DescendantsAndSelf(), jar => Assert.Empty(jar.Problems));
    }

    [Fact]
    public void Resolves_forge_version_placeholder_from_manifest()
    {
        var mod = new TestJar()
            .With("META-INF/MANIFEST.MF", "Manifest-Version: 1.0\nImplementation-Version: 4.5.6\n")
            .With("META-INF/mods.toml", "[[mods]]\nmodId=\"forgemod\"\nversion=\"${file.jarVersion}\"\n")
            .With("META-INF/neoforge.mods.toml", "[[mods]]\nmodId=\"forgemod\"\nversion=\"4.5.6\"\n")
            .Parse();

        Assert.Equal(
            [new ModInfo(ModLoader.Forge, "forgemod", "4.5.6", null), new ModInfo(ModLoader.NeoForge, "forgemod", "4.5.6", null)],
            mod.Mods);
    }

    [Fact]
    public void Merges_declarations_of_the_same_jar_across_formats()
    {
        var root = TestJar.Fabric("multi", "1.0", "/META-INF/jars/shared.jar")
            .With("META-INF/jarjar/metadata.json", """
                {"jars":[{"identifier":{"group":"g","artifact":"a"},"version":{"range":"[1,)","artifactVersion":"1"},"path":"META-INF/jars/shared.jar"}]}
                """)
            .With("META-INF/jars/shared.jar", new TestJar())
            .Parse();

        var shared = Assert.Single(root.NestedJars);
        Assert.Equal("META-INF/jars/shared.jar", shared.Path);
        Assert.Equal(JarInJarSource.Fabric | JarInJarSource.JarJar, shared.Source);
        Assert.Equal(new MavenArtifact("g", "a", "1", "[1,)"), shared.Artifact);
    }

    [Fact]
    public void Records_problems_on_the_affected_jar_and_keeps_going()
    {
        var root = TestJar.Fabric("root", "1.0", "missing.jar", "corrupt.jar", "bad-metadata.jar", "good.jar")
            .With("corrupt.jar", "this is not a zip")
            .With("bad-metadata.jar", new TestJar()
                .With("fabric.mod.json", "{ \"id\": \"bad\", ")
                .With("META-INF/MANIFEST.MF", "ContainedDeps: inner.jar\n")
                .With("inner.jar", new TestJar()))
            .With("good.jar", TestJar.Fabric("good", "1.0"))
            .Parse();

        Assert.Empty(root.Problems);
        var (missing, corrupt, badMetadata, good) = (root.NestedJars[0], root.NestedJars[1], root.NestedJars[2], root.NestedJars[3]);
        Assert.Equal(JarProblemKind.MissingEntry, Assert.Single(missing.Problems).Kind);
        Assert.Equal(JarProblemKind.InvalidArchive, Assert.Single(corrupt.Problems).Kind);

        var problem = Assert.Single(badMetadata.Problems);
        Assert.Equal((JarProblemKind.InvalidMetadata, "fabric.mod.json"), (problem.Kind, problem.EntryPath));
        Assert.Equal(JarInJarSource.Manifest, Assert.Single(badMetadata.NestedJars).Source);

        Assert.Equal("good", Assert.Single(good.Mods).Id);
    }

    [Fact]
    public void Lists_but_does_not_open_jars_beyond_max_depth()
    {
        var jar = TestJar.Fabric("root", "1.0", "a.jar").With("a.jar", TestJar.Fabric("a", "1.0", "b.jar").With("b.jar", new TestJar()));

        var shallow = jar.Parse(JarParserOptions.Default with { MaxDepth = 0 });
        var nested = Assert.Single(shallow.NestedJars);
        Assert.Empty(nested.Mods);
        Assert.Empty(nested.NestedJars);
        Assert.True(nested.Size > 0);

        Assert.Equal(2, jar.Parse(JarParserOptions.Default with { MaxDepth = 1 }).Descendants().Count());
    }

    [Fact]
    public void Enforces_size_limits()
    {
        var root = TestJar.Fabric("root", "1.0", "big.jar")
            .With("big.jar", new TestJar().With("filler.bin", new byte[4096], CompressionLevel.NoCompression))
            .Parse(JarParserOptions.Default with { MaxNestedJarSize = 1024 });
        Assert.Equal(JarProblemKind.LimitExceeded, Assert.Single(Assert.Single(root.NestedJars).Problems).Kind);

        var metadata = TestJar.Fabric("root", "1.0").Parse(JarParserOptions.Default with { MaxMetadataSize = 8 });
        Assert.Equal(JarProblemKind.LimitExceeded, Assert.Single(metadata.Problems).Kind);
    }

    [Fact]
    public void Optionally_lists_undeclared_jars()
    {
        var jar = TestJar.Fabric("root", "1.0", "declared.jar")
            .With("declared.jar", new TestJar())
            .With("libs/undeclared.jar", TestJar.Fabric("hidden", "1.0"));

        Assert.Single(jar.Parse().NestedJars);

        var all = jar.Parse(JarParserOptions.Default with { IncludeUndeclaredJars = true });
        Assert.Equal(
            [("declared.jar", JarInJarSource.Fabric), ("libs/undeclared.jar", JarInJarSource.None)],
            all.NestedJars.Select(n => (n.Path, n.Source)));
        Assert.Equal("hidden", all.NestedJars[1].Mods.Single().Id);
    }

    [Fact]
    public void Applies_custom_metadata_readers()
    {
        var options = JarParserOptions.Default with { MetadataReaders = [new LegacyLiteLoaderReader()] };

        var jar = new TestJar().With("litemod.json", "ignored").With("fabric.mod.json", "{\"id\":\"x\"}").Parse(options);

        Assert.Equal("litemod", Assert.Single(jar.Mods).Id);
    }

    [Fact]
    public void Parses_non_seekable_streams()
    {
        var bytes = TestJar.Fabric("streamed", "1.0").ToArray();
        using var stream = new NonSeekableStream(bytes);

        Assert.Equal("streamed", Assert.Single(JarParser.Default.Parse(stream).Mods).Id);
    }

    [Fact]
    public void Honors_cancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var jar = TestJar.Fabric("root", "1.0", "a.jar").With("a.jar", new TestJar()).ToArray();

        Assert.Throws<OperationCanceledException>(() => JarParser.Default.Parse(new MemoryStream(jar), cancellationToken: cancellation.Token));
    }

    [Fact]
    public void Validates_options()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new JarParser(JarParserOptions.Default with { MaxDepth = -1 }));
        Assert.Throws<ArgumentException>(() => new JarParser(JarParserOptions.Default with { MetadataReaders = [null!] }));
    }

    [Fact]
    public async Task ParseManyAsync_reports_each_file_in_input_order()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var good = Path.Combine(directory.FullName, "good.jar");
            var corrupt = Path.Combine(directory.FullName, "corrupt.jar");
            var missing = Path.Combine(directory.FullName, "missing.jar");
            await File.WriteAllBytesAsync(good, TestJar.Fabric("good", "1.0").ToArray(), TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(corrupt, "not a jar", TestContext.Current.CancellationToken);

            var results = await JarParser.Default.ParseManyAsync([good, corrupt, missing], cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal([good, corrupt, missing], results.Select(r => r.Path));
            Assert.Equal("good", Assert.Single(results[0].Jar!.Mods).Id);
            Assert.IsType<InvalidDataException>(results[1].Error);
            Assert.IsType<FileNotFoundException>(results[2].Error);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private sealed class LegacyLiteLoaderReader : IJarMetadataReader
    {
        public string EntryPath => "litemod.json";

        public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink) =>
            sink.AddMod(new ModInfo(ModLoader.Fabric, "litemod", null, null));
    }

    private sealed class NonSeekableStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }
}
