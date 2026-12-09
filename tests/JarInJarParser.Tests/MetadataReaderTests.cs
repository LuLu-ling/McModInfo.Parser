using System.Text.Json;
using JarInJarParser.Tests.Support;

namespace JarInJarParser.Tests;

public class MetadataReaderTests
{
    [Fact]
    public void Fabric_reads_identity_and_jars_from_lenient_json()
    {
        var sink = RecordingSink.Read(JarMetadataReaders.Fabric, "\uFEFF" + """
            {
              // Fabric tolerates comments and trailing commas.
              "schemaVersion": 1,
              "id": "example",
              "version": "1.2.3",
              "name": "Example é",
              "custom": { "jars": [{ "file": "ignored.jar" }] },
              "jars": [
                { "file": "META-INF/jars/a.jar" },
                { "file": null },
                { "other": "x", "file": "META-INF/jars/b.jar" },
                "not-an-object",
              ],
              "depends": { "fabricloader": ">=0.15" },
            }
            """);

        Assert.Equal([new ModInfo(ModLoader.Fabric, "example", "1.2.3", "Example é")], sink.Mods);
        Assert.Equal(["META-INF/jars/a.jar", "META-INF/jars/b.jar"], sink.NestedJars.Select(j => j.Path));
        Assert.All(sink.NestedJars, j => Assert.Equal(JarInJarSource.Fabric, j.Source));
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
                "metadata": { "name": "Example", "contributors": { "a": "Owner" } },
                "jars": ["META-INF/jars/lib.jar", { "nested": true }]
              }
            }
            """);

        Assert.Equal([new ModInfo(ModLoader.Quilt, "example", "2.0.0", "Example")], sink.Mods);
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
    public void ModsToml_reads_every_mod_and_survives_tricky_toml()
    {
        var sink = RecordingSink.Read(JarMetadataReaders.ForgeModsToml, """"
            # A comment with modId="fake"
            modLoader = "javafml" # trailing comment
            loaderVersion = "[47,)"
            license = 'All rights reserved'
            authors = [
                "a ] b",       # brackets inside strings and comments ]]
                'c # d',
                { name = "e", roles = ["x", "y"] },
            ]

            [[mods]]
            modId = "first"
            version = "${file.jarVersion}"
            displayName = "First \"Mod\" é"
            description = '''
            modId = "not-a-mod"
            [[mods]]
            '''

            [[mods]]
            "modId" = 'second'
            version="2.0"
            description = """
              Multi-line \
              basic string with "quotes" and a \""" fake end.
              """
            displayName = "Second"

            [[dependencies.first]]
            modId = "forge"
            mandatory = true
            """");

        Assert.Equal(
            [
                new ModInfo(ModLoader.Forge, "first", "${file.jarVersion}", "First \"Mod\" é"),
                new ModInfo(ModLoader.Forge, "second", "2.0", "Second"),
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
            """);

        Assert.Equal([new ModInfo(ModLoader.NeoForge, "legacy", null, null)], sink.Mods);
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

        Assert.Equal([new ModInfo(ModLoader.NeoForge, "ok", "1.0", null)], sink.Mods);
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
