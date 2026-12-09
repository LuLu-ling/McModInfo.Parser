namespace JarInJarParser;

/// <summary>The mod loader whose metadata defines a mod.</summary>
public enum ModLoader
{
    /// <summary>Defined by <c>fabric.mod.json</c>.</summary>
    Fabric,

    /// <summary>Defined by <c>quilt.mod.json</c>.</summary>
    Quilt,

    /// <summary>Defined by <c>META-INF/mods.toml</c>.</summary>
    Forge,

    /// <summary>
    /// Defined by <c>META-INF/neoforge.mods.toml</c>, or by a <c>META-INF/mods.toml</c> that depends on <c>neoforge</c>
    /// (NeoForge before 20.5).
    /// </summary>
    NeoForge,
}
