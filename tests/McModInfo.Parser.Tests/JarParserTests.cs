using System.IO.Compression;
using McModInfo.Parser.Tests.Support;

namespace McModInfo.Parser.Tests;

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
            [(ModLoader.NeoForge, "forgemod", "4.5.6"), (ModLoader.Forge, "forgemod", "4.5.6")],
            mod.Mods.Select(m => (m.Loader, m.Id, m.Version)));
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
        var jar = TestJar.Fabric("root", "1.0", "a.jar")
            .With("a.jar", TestJar.Fabric("a", "1.0", "b.jar").With("b.jar", TestJar.Fabric("b", "1.0", "c.jar").With("c.jar", new TestJar())));

        var shallow = jar.Parse(JarParserOptions.Default with { MaxDepth = 1 });
        var opened = Assert.Single(shallow.NestedJars);
        Assert.Equal("a", Assert.Single(opened.Mods).Id);
        var listed = Assert.Single(opened.NestedJars);
        Assert.Empty(listed.Mods);
        Assert.Empty(listed.NestedJars);
        Assert.True(listed.Size > 0);

        Assert.Equal(["a", "b"], jar.Parse(JarParserOptions.Default with { MaxDepth = 2 }).Descendants().SelectMany(n => n.Mods).Select(m => m.Id));
    }

    [Fact]
    public void Skips_jar_in_jar_entirely_when_scanning_is_disabled()
    {
        var options = JarParserOptions.Default with { ScanNestedJars = false, IncludeUndeclaredJars = true };

        var root = TestJar.Fabric("root", "1.0", "missing.jar", "corrupt.jar", "good.jar")
            .With("META-INF/jarjar/metadata.json", """{"jars": [{"path": "good.jar"}]}""")
            .With("corrupt.jar", "not a zip") // Would be an InvalidArchive problem if it were opened.
            .With("good.jar", TestJar.Fabric("good", "1.0"))
            .With("libs/undeclared.jar", new TestJar())
            .Parse(options);

        Assert.Equal("root", Assert.Single(root.Mods).Id);
        Assert.Empty(root.NestedJars);
        Assert.Empty(root.Problems);
        Assert.Empty(root.GetDependencyLinks());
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
        var options = JarParserOptions.Default with { MetadataReaders = [new CustomReader()] };

        var jar = new TestJar().With("custom.json", "ignored").With("fabric.mod.json", "{\"id\":\"x\"}").Parse(options);

        Assert.Equal("custom", Assert.Single(jar.Mods).Id);
    }

    [Fact]
    public void Reports_every_loader_a_multi_loader_jar_declares()
    {
        var jar = new TestJar()
            .With("fabric.mod.json", """{"id": "multi", "version": "1.0", "depends": {"minecraft": ">=1.8"}}""")
            .With("quilt.mod.json", """{"quilt_loader": {"id": "multi", "version": "1.0"}}""")
            .With("META-INF/neoforge.mods.toml", "[[mods]]\nmodId=\"multi\"\nversion=\"1.0\"\n")
            .With("META-INF/mods.toml", "[[mods]]\nmodId=\"multi\"\nversion=\"1.0\"\n")
            .With("mcmod.info", """[{"modid": "multi", "version": "1.0", "mcversion": "1.12.2"}]""")
            .With("litemod.json", """{"name": "multi_lite", "version": "1.0"}""")
            .Parse();

        Assert.Equal(
            [ModLoader.Fabric, ModLoader.LegacyFabric, ModLoader.Quilt, ModLoader.NeoForge, ModLoader.Forge, ModLoader.LiteLoader],
            jar.Mods.Select(m => m.Loader));
        Assert.DoesNotContain(jar.Mods, m => m.Dependencies.Contains(new ModDependency("minecraft", "1.12.2", DependencyKind.Required)));
    }

    [Fact]
    public void Mcmod_info_completes_the_liteloader_mod_it_describes()
    {
        var jar = new TestJar()
            .With("litemod.json", """{"name": "litematica", "displayName": "Litematica", "author": "masa", "mcversion": "1.12.2"}""")
            .With("mcmod.info", """[{"modid": "litematica", "description": "Schematics.", "url": "https://lite.example", "authorList": ["other"]}]""")
            .Parse();

        var mod = Assert.Single(jar.Mods);
        Assert.Equal(
            (ModLoader.LiteLoader, "Schematics.", "https://lite.example", "masa"),
            (mod.Loader, mod.Description, mod.Url, Assert.Single(mod.Authors)));
    }

    [Fact]
    public void Links_dependencies_to_the_jars_that_provide_them()
    {
        var library = new TestJar().With("fabric.mod.json", """{"id": "lib", "version": "2.0", "provides": ["lib_alias"], "depends": {"sibling": "*"}}""");
        var root = new TestJar()
            .With("fabric.mod.json", """
                {"id": "root", "jars": [{"file": "lib.jar"}, {"file": "sibling.jar"}],
                 "depends": {"lib_alias": ">=1", "minecraft": "1.21.1", "forge_only": "*"}, "breaks": {"sibling": "<1"}}
                """)
            .With("lib.jar", library)
            .With("sibling.jar", TestJar.Fabric("sibling", "1.0"))
            .With("META-INF/mods.toml", "[[mods]]\nmodId=\"forge_only\"\n")
            .Parse();

        var links = root.GetDependencyLinks().Select(l => (l.Mod.Id, l.Dependency.ModId, l.Dependency.Kind, l.ProviderJar?.Path, l.Provider?.Id));

        Assert.Equal(
            [
                ("root", "lib_alias", DependencyKind.Required, "lib.jar", "lib"),
                ("root", "minecraft", DependencyKind.Required, null, null),
                ("root", "forge_only", DependencyKind.Required, null, null), // A Forge mod cannot satisfy a Fabric dependency.
                ("root", "sibling", DependencyKind.Incompatible, "sibling.jar", "sibling"),
                ("lib", "sibling", DependencyKind.Required, "sibling.jar", "sibling"),
            ],
            links);
    }

    [Fact]
    public void Links_prefer_the_copy_nested_in_the_dependent_jar()
    {
        var shared = TestJar.Fabric("shared", "1.0");
        var root = TestJar.Fabric("root", "1.0", "first.jar", "second.jar")
            .With("first.jar", TestJar.Fabric("first", "1.0", "shared.jar").With("shared.jar", shared))
            .With("second.jar", new TestJar()
                .With("fabric.mod.json", """{"id": "second", "jars": [{"file": "shared.jar"}], "depends": {"shared": "*"}}""")
                .With("shared.jar", shared))
            .Parse();

        var link = Assert.Single(root.GetDependencyLinks());
        Assert.Equal("test.jar!/second.jar!/shared.jar", link.ProviderJar!.FullPath);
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

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void Rejects_limits_that_are_not_positive(int value)
    {
        Assert.Equal(nameof(JarParserOptions.MaxDepth),
            Assert.Throws<ArgumentOutOfRangeException>(() => JarParserOptions.Default with { MaxDepth = value }).ParamName);
        Assert.Equal(nameof(JarParserOptions.MaxMetadataSize),
            Assert.Throws<ArgumentOutOfRangeException>(() => JarParserOptions.Default with { MaxMetadataSize = value }).ParamName);
        Assert.Equal(nameof(JarParserOptions.MaxNestedJarSize),
            Assert.Throws<ArgumentOutOfRangeException>(() => JarParserOptions.Default with { MaxNestedJarSize = value }).ParamName);
    }

    [Fact]
    public void Accepts_the_smallest_positive_limits()
    {
        var options = JarParserOptions.Default with { MaxDepth = 1, MaxMetadataSize = 1, MaxNestedJarSize = 1 };

        Assert.Equal((1, 1, 1), (options.MaxDepth, options.MaxMetadataSize, options.MaxNestedJarSize));
        Assert.Equal((8, 4 << 20, 256 << 20, true), (JarParserOptions.Default.MaxDepth, JarParserOptions.Default.MaxMetadataSize,
            JarParserOptions.Default.MaxNestedJarSize, JarParserOptions.Default.ScanNestedJars));
    }

    [Fact]
    public void Validates_and_copies_metadata_readers()
    {
        Assert.Throws<ArgumentNullException>(() => JarParserOptions.Default with { MetadataReaders = null! });
        Assert.Throws<ArgumentException>(() => JarParserOptions.Default with { MetadataReaders = [null!] });

        var readers = new List<IJarMetadataReader> { JarMetadataReaders.Fabric };
        var options = JarParserOptions.Default with { MetadataReaders = readers };
        readers.Add(null!); // Later changes to the caller's list cannot affect the options.

        Assert.Equal([JarMetadataReaders.Fabric], options.MetadataReaders);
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

    private sealed class CustomReader : IJarMetadataReader
    {
        public string EntryPath => "custom.json";

        public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink) =>
            sink.AddMod(new ModInfo { Loader = ModLoader.Fabric, Id = "custom" });
    }

    private sealed class NonSeekableStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }
}
