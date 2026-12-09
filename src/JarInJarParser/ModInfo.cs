namespace JarInJarParser;

/// <summary>A mod defined by a jar's own loader metadata.</summary>
/// <param name="Loader">The loader whose metadata defines the mod.</param>
/// <param name="Id">The mod id.</param>
/// <param name="Version">The mod version, if declared.</param>
/// <param name="Name">The human-readable name, if declared.</param>
public sealed record ModInfo(ModLoader Loader, string Id, string? Version, string? Name)
{
    /// <inheritdoc />
    public override string ToString() => $"{Loader}:{Id} {Version}".TrimEnd();
}
