using JarInJarParser.Metadata;

namespace JarInJarParser;

/// <summary>The built-in <see cref="IJarMetadataReader"/> implementations.</summary>
public static class JarMetadataReaders
{
    /// <summary><c>META-INF/MANIFEST.MF</c>: jar version, <c>ContainedDeps</c> and <c>Embedded-Dependencies-Mod</c>.</summary>
    public static IJarMetadataReader Manifest { get; } = new ManifestReader();

    /// <summary><c>fabric.mod.json</c>: Fabric mod identity and <c>jars</c>.</summary>
    public static IJarMetadataReader Fabric { get; } = new FabricModJsonReader();

    /// <summary><c>quilt.mod.json</c>: Quilt mod identity and <c>quilt_loader.jars</c>.</summary>
    public static IJarMetadataReader Quilt { get; } = new QuiltModJsonReader();

    /// <summary><c>META-INF/jarjar/metadata.json</c>: Forge and NeoForge JarJar declarations.</summary>
    public static IJarMetadataReader JarJar { get; } = new JarJarMetadataReader();

    /// <summary><c>META-INF/mods.toml</c>: Forge (and pre-20.5 NeoForge) mod identities.</summary>
    public static IJarMetadataReader ForgeModsToml { get; } = new ModsTomlReader("META-INF/mods.toml", ModLoader.Forge);

    /// <summary><c>META-INF/neoforge.mods.toml</c>: NeoForge mod identities.</summary>
    public static IJarMetadataReader NeoForgeModsToml { get; } = new ModsTomlReader("META-INF/neoforge.mods.toml", ModLoader.NeoForge);

    /// <summary>All built-in readers.</summary>
    public static IReadOnlyList<IJarMetadataReader> All { get; } =
        [Manifest, Fabric, Quilt, JarJar, ForgeModsToml, NeoForgeModsToml];
}
