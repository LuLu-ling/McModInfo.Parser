using System.Text.Json;
using McModInfo.Parser.Tests.Support;

namespace McModInfo.Parser.Tests;

public class MetadataReaderTests
{
    [Fact]
    public void Fabric_reads_every_field_from_lenient_json()
    {
        var sink = RecordingSink.Read(JarMetadataReaders.Fabric, "﻿" + """
            {
              // Fabric tolerates comments and trailing commas.
              "schemaVersion": 1,
              "id": "example",
              "version": "1.2.3",
              "name": "Example é",
              "description": "Does things.",
              "authors": ["Alice", { "name": "Bob", "contact": { "homepage": "https://bob.example" } }, { "contact": {} }],
              "contact": { "sources": "https://github.com/example", "issues": "https://github.com/example/issues" },
              "provides": ["example_alias"],
              "depends": { "fabricloader": ">=0.15", "minecraft": ["1.20.1", "1.20.2"], "fabric-api": "*" },
              "recommends": { "modmenu": "*" },
              "suggests": { "emi": ">=1" },
              "conflicts": { "optifabric": "*" },
              "breaks": { "sodium": "<0.5" },
              "custom": { "jars": [{ "file": "ignored.jar" }] },
              "jars": [
                { "file": "META-INF/jars/a.jar" },
                { "file": null },
                { "other": "x", "file": "META-INF/jars/b.jar" },
                "not-an-object",
              ],
            }
            """);

        var mod = Assert.Single(sink.Mods);
        Assert.Equal(
            new ModInfo
            {
                Loader = ModLoader.Fabric,
                Id = "example",
                Version = "1.2.3",
                Name = "Example é",
                Description = "Does things.",
                Authors = ["Alice", "Bob"],
                Url = "https://github.com/example",
                Provides = ["example_alias"],
                Dependencies =
                [
                    new("fabricloader", ">=0.15", DependencyKind.Required),
                    new("minecraft", "1.20.1 || 1.20.2", DependencyKind.Required),
                    new("fabric-api", "*", DependencyKind.Required),
                    new("modmenu", "*", DependencyKind.Recommended),
                    new("emi", ">=1", DependencyKind.Optional),
                    new("optifabric", "*", DependencyKind.Discouraged),
                    new("sodium", "<0.5", DependencyKind.Incompatible),
                ],
            },
            mod);
        Assert.Equal(["META-INF/jars/a.jar", "META-INF/jars/b.jar"], sink.NestedJars.Select(j => j.Path));
        Assert.All(sink.NestedJars, j => Assert.Equal(JarInJarSource.Fabric, j.Source));
    }

    [Theory]
    [InlineData("\"minecraft\": \"1.21.1\"", ModLoader.Fabric)]
    [InlineData("\"minecraft\": \">=1.14\"", ModLoader.Fabric)]
    [InlineData("\"minecraft\": \">1.13.2\"", ModLoader.Fabric)]
    [InlineData("\"minecraft\": \"26.1\"", ModLoader.Fabric)]
    [InlineData("\"fabricloader\": \"*\"", ModLoader.Fabric)]
    [InlineData("\"minecraft\": \"*\"", ModLoader.Fabric)]
    [InlineData("\"minecraft\": \"19w02a\"", ModLoader.Fabric)]
    [InlineData("\"minecraft\": \"~1.13.2\"", ModLoader.LegacyFabric)]
    [InlineData("\"minecraft\": \"1.8.x\"", ModLoader.LegacyFabric)]
    [InlineData("\"minecraft\": \"1.7.10\"", ModLoader.LegacyFabric)]
    [InlineData("\"minecraft\": \">=1.9 <=1.12.2\"", ModLoader.LegacyFabric)]
    [InlineData("\"minecraft\": [\"1.12\", \"1.12.1\", \"1.12.2\"]", ModLoader.LegacyFabric)]
    [InlineData("\"minecraft\": \"*\", \"legacy-fabric-api\": \"*\"", ModLoader.LegacyFabric)]
    public void Fabric_tells_legacy_fabric_from_its_minecraft_dependency(string depends, ModLoader expected)
    {
        var sink = RecordingSink.Read(JarMetadataReaders.Fabric, $$$"""{"id": "m", "depends": { {{{depends}}} }}""");

        Assert.Equal(expected, Assert.Single(sink.Mods).Loader);
    }

    [Fact]
    public void Fabric_reports_both_eras_when_the_minecraft_range_spans_them()
    {
        var sink = RecordingSink.Read(JarMetadataReaders.Fabric, """{"id": "m", "depends": { "minecraft": ">=1.8" }}""");

        Assert.Equal([ModLoader.Fabric, ModLoader.LegacyFabric], sink.Mods.Select(m => m.Loader));
        Assert.Equal(sink.Mods[0] with { Loader = ModLoader.LegacyFabric }, sink.Mods[1]);
    }

    [Fact]
    public void Fabric_treats_legacy_fabric_modules_as_legacy()
    {
        var sink = RecordingSink.Read(JarMetadataReaders.Fabric, """{"id": "legacy-fabric-api-base"}""");

        Assert.Equal(ModLoader.LegacyFabric, Assert.Single(sink.Mods).Loader);
    }

    [Fact]
    public void Fabric_rejects_malformed_json()
    {
        Assert.ThrowsAny<JsonException>(() => RecordingSink.Read(JarMetadataReaders.Fabric, """{"id": "x", "version": }"""));
        Assert.Throws<InvalidDataException>(() => RecordingSink.Read(JarMetadataReaders.Fabric, "[]"));
    }

    [Fact]
    public void Quilt_reads_loader_section()
    {
        var sink = RecordingSink.Read(JarMetadataReaders.Quilt, """
            {
              "schema_version": 1,
              "quilt_loader": {
                "group": "org.example",
                "id": "example",
                "version": "2.0.0",
                "metadata": {
                  "name": "Example",
                  "description": "A Quilt mod.",
                  "contributors": { "Alice": "Owner", "Bob": "Contributor" },
                  "contact": { "homepage": "https://example.org", "sources": "https://github.com/example" }
                },
                "depends": [
                  "quilt_loader",
                  { "id": "minecraft", "versions": ">=1.20" },
                  { "id": "qsl", "versions": { "any": ["6.0", "7.0"] } },
                  { "id": "modmenu", "optional": true },
                  [{ "id": "either_a" }, { "id": "either_b" }]
                ],
                "breaks": [{ "id": "bad", "versions": ["<1", ">5"] }],
                "provides": ["alias_one", { "id": "alias_two", "version": "1.0" }],
                "jars": ["META-INF/jars/lib.jar", { "nested": true }]
              }
            }
            """);

        Assert.Equal(
            new ModInfo
            {
                Loader = ModLoader.Quilt,
                Id = "example",
                Version = "2.0.0",
                Name = "Example",
                Description = "A Quilt mod.",
                Authors = ["Alice", "Bob"],
                Url = "https://example.org",
                Provides = ["alias_one", "alias_two"],
                Dependencies =
                [
                    new("quilt_loader", null, DependencyKind.Required),
                    new("minecraft", ">=1.20", DependencyKind.Required),
                    new("qsl", "6.0 || 7.0", DependencyKind.Required),
                    new("modmenu", null, DependencyKind.Optional),
                    new("either_a", null, DependencyKind.Required),
                    new("either_b", null, DependencyKind.Required),
                    new("bad", "<1 || >5", DependencyKind.Incompatible),
                ],
            },
            Assert.Single(sink.Mods));
        Assert.Equal([("META-INF/jars/lib.jar", JarInJarSource.Quilt, (MavenArtifact?)null)], sink.NestedJars);
    }

    [Fact]
    public void JarJar_reads_paths_and_maven_coordinates()
    {
        var sink = RecordingSink.Read(JarMetadataReaders.JarJar, """
            {
              "jars": [
                {
                  "identifier": { "group": "io.github.llamalad7", "artifact": "mixinextras-forge" },
                  "version": { "range": "[0.3.6,)", "artifactVersion": "0.3.6" },
                  "path": "META-INF/jarjar/mixinextras-forge-0.3.6.jar",
                  "isObfuscated": false
                },
                { "path": "META-INF/jarjar/bare.jar" }
              ]
            }
            """);

        Assert.Equal(
            [
                ("META-INF/jarjar/mixinextras-forge-0.3.6.jar", JarInJarSource.JarJar,
                    new MavenArtifact("io.github.llamalad7", "mixinextras-forge", "0.3.6", "[0.3.6,)")),
                ("META-INF/jarjar/bare.jar", JarInJarSource.JarJar, null),
            ],
            sink.NestedJars);
    }

    [Fact]
    public void ModsToml_reads_every_mod_with_its_dependencies_and_survives_tricky_toml()
    {
        var sink = RecordingSink.Read(JarMetadataReaders.ForgeModsToml, """"
            # A comment with modId="fake"
            modLoader = "javafml" # trailing comment
            loaderVersion = "[47,)"
            license = 'All rights reserved'
            issueTrackerURL = "https://issues.example"
            weird = [
                "a ] b",       # brackets inside strings and comments ]]
                'c # d',
                { name = "e", roles = ["x", "y"] },
            ]

            [[mods]]
            modId = "first"
            version = "${file.jarVersion}"
            displayName = "First \"Mod\" é"
            displayURL = "https://first.example"
            authors = "Alice, Bob"
            description = '''
            modId = "not-a-mod"
            [[mods]]
            '''

            [[mods]]
            "modId" = 'second'
            version="2.0"
            authors = ["Carol", 'Dave']
            description = """
              Multi-line \
              basic string with "quotes" and a \""" fake end.
              """
            displayName = "Second"

            [[dependencies.first]]
            modId = "forge"
            mandatory = true
            versionRange = "[47,)"

            [[dependencies.first]]
            modId = "jei"
            mandatory = false # comment after a boolean

            [[dependencies.second]]
            modId = "first"
            type = "required"
            versionRange = "[1,)"
            [[dependencies.second]]
            modId = "optifine"
            type = "INCOMPATIBLE"
            [[dependencies.second]]
            modId = "rubidium"
            type = "discouraged"
            """");

        Assert.Equal(
            [
                new ModInfo
                {
                    Loader = ModLoader.Forge,
                    Id = "first",
                    Version = "${file.jarVersion}",
                    Name = "First \"Mod\" é",
                    Description = "modId = \"not-a-mod\"\n[[mods]]",
                    Authors = ["Alice, Bob"],
                    Url = "https://first.example",
                    Dependencies = [new("forge", "[47,)", DependencyKind.Required), new("jei", null, DependencyKind.Optional)],
                },
                new ModInfo
                {
                    Loader = ModLoader.Forge,
                    Id = "second",
                    Version = "2.0",
                    Name = "Second",
                    Description = "Multi-line basic string with \"quotes\" and a \"\"\" fake end.",
                    Authors = ["Carol", "Dave"],
                    Dependencies =
                    [
                        new("first", "[1,)", DependencyKind.Required),
                        new("optifine", null, DependencyKind.Incompatible),
                        new("rubidium", null, DependencyKind.Discouraged),
                    ],
                },
            ],
            sink.Mods);
    }

    [Fact]
    public void ModsToml_depending_on_neoforge_is_attributed_to_NeoForge()
    {
        var sink = RecordingSink.Read(JarMetadataReaders.ForgeModsToml, """
            [[mods]]
            modId = "legacy"
            [[dependencies.legacy]]
            modId = "neoforge"
            type = "optional"
            """);

        var mod = Assert.Single(sink.Mods);
        Assert.Equal(ModLoader.NeoForge, mod.Loader);
        Assert.Equal([new ModDependency("neoforge", null, DependencyKind.Optional)], mod.Dependencies);
    }

    [Fact]
    public void ModsToml_gives_a_lone_mod_dependencies_of_unexpanded_template_tables()
    {
        var sink = RecordingSink.Read(JarMetadataReaders.NeoForgeModsToml, """
            [[mods]]
            modId = "real"
            [[dependencies.${mod_id}]]
            modId = "neoforge"
            """);

        Assert.Equal([new ModDependency("neoforge", null, DependencyKind.Required)], Assert.Single(sink.Mods).Dependencies);
    }

    [Fact]
    public void ModsToml_tolerates_garbage_lines_and_unterminated_strings()
    {
        var sink = RecordingSink.Read(JarMetadataReaders.NeoForgeModsToml, """
            this line is not toml
            [[mods]]
            modId = "ok
            version = "1.0"
            """);

        Assert.Equal(new ModInfo { Loader = ModLoader.NeoForge, Id = "ok", Version = "1.0" }, Assert.Single(sink.Mods));
    }

    [Fact]
    public void McModInfo_reads_both_layouts()
    {
        const string Mod = """
            {
              "modid": "oldmod", "name": "Old Mod", "description": "From 1.7.10.", "version": "1.0",
              "mcversion": "1.7.10", "url": "https://old.example", "authorList": ["Alice", "Bob"],
              "requiredMods": ["Forge@[10.13,)", "corelib"], "dependencies": ["optionalmod@[2,)"], "screenshots": []
            }
            """;
        var expected = new ModInfo
        {
            Loader = ModLoader.Forge,
            Id = "oldmod",
            Version = "1.0",
            Name = "Old Mod",
            Description = "From 1.7.10.",
            Authors = ["Alice", "Bob"],
            Url = "https://old.example",
            Dependencies =
            [
                new("minecraft", "1.7.10", DependencyKind.Required),
                new("Forge", "[10.13,)", DependencyKind.Required),
                new("corelib", null, DependencyKind.Required),
                new("optionalmod", "[2,)", DependencyKind.Optional),
            ],
        };

        Assert.Equal(expected, Assert.Single(RecordingSink.Read(JarMetadataReaders.ForgeMcModInfo, $"[{Mod}]").Mods));
        Assert.Equal(expected, Assert.Single(RecordingSink.Read(JarMetadataReaders.ForgeMcModInfo, $$"""{"modListVersion": 2, "modList": [{{Mod}}]}""").Mods));
    }

    [Fact]
    public void LiteLoader_reads_litemod_json()
    {
        var sink = RecordingSink.Read(JarMetadataReaders.LiteLoader, """
            {
              "name": "litematica",
              "displayName": "Litematica",
              "version": "0.31.4",
              "author": "masa",
              "mcversion": "1.12.2",
              "revision": "9",
              "description": "Schematics.",
              "url": "https://lite.example",
              "dependsOn": ["malilib"],
              "requiredAPIs": ["someapi"],
              "mixinConfigs": ["mixins.litematica.json"]
            }
            """);

        Assert.Equal(
            new ModInfo
            {
                Loader = ModLoader.LiteLoader,
                Id = "litematica",
                Version = "0.31.4",
                Name = "Litematica",
                Description = "Schematics.",
                Authors = ["masa"],
                Url = "https://lite.example",
                Dependencies =
                [
                    new("minecraft", "1.12.2", DependencyKind.Required),
                    new("malilib", null, DependencyKind.Required),
                    new("someapi", null, DependencyKind.Required),
                ],
            },
            Assert.Single(sink.Mods));
    }

    [Fact]
    public void Manifest_reads_version_and_manifest_declarations()
    {
        var sink = RecordingSink.Read(JarMetadataReaders.Manifest,
            "Manifest-Version: 1.0\r\n" +
            "implementation-version: 1.0.0-beta.49+1.20.1\r\n" +
            "Embedded-Dependencies-Mod: META-INF/jarjar/Connector-1.0.0-beta.49+1.20.\r\n" +
            " 1-mod.jar\r\n" +
            "ContainedDeps: a.jar  libs/b.jar\r\n" +
            "\r\n" +
            "Name: some/Class.class\r\n" +
            "ContainedDeps: ignored.jar\r\n");

        Assert.Equal("1.0.0-beta.49+1.20.1", sink.JarVersion);
        Assert.Equal(
            ["META-INF/jarjar/Connector-1.0.0-beta.49+1.20.1-mod.jar", "a.jar", "libs/b.jar"],
            sink.NestedJars.Select(j => j.Path));
        Assert.All(sink.NestedJars, j => Assert.Equal(JarInJarSource.Manifest, j.Source));
    }

    [Fact]
    public void Manifest_reassembles_multibyte_characters_split_across_lines()
    {
        var sink = RecordingSink.Read(JarMetadataReaders.Manifest, "Implementation-Version: 1.0-éè\n à\n");

        Assert.Equal("1.0-éèà", sink.JarVersion);
    }
}
