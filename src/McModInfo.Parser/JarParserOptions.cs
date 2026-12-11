namespace McModInfo.Parser;

/// <summary>Configures a <see cref="JarParser"/>. Use <c>with</c> expressions to derive variants.</summary>
public sealed record JarParserOptions
{
    /// <summary>The default options.</summary>
    public static JarParserOptions Default { get; } = new();

    /// <summary>
    /// The deepest nesting level whose jars are opened and inspected; the root is level 0. Jars declared beyond it
    /// are still listed, without their mods or nested jars. 0 lists only the root's direct nested jars. Default: 8.
    /// </summary>
    public int MaxDepth { get; init; } = 8;

    /// <summary>
    /// Also lists <c>.jar</c> entries that no metadata declares (reported with <see cref="JarInJarSource.None"/>).
    /// Loaders ignore such jars, so this is off by default.
    /// </summary>
    public bool IncludeUndeclaredJars { get; init; }

    /// <summary>The largest metadata file read, in bytes; larger ones are reported as problems. Default: 4 MiB.</summary>
    public int MaxMetadataSize { get; init; } = 4 * 1024 * 1024;

    /// <summary>
    /// The largest nested jar inspected, in uncompressed bytes. Compressed nested jars are inflated into pooled memory,
    /// so this bounds the memory used per nesting level. Default: 256 MiB.
    /// </summary>
    public int MaxNestedJarSize { get; init; } = 256 * 1024 * 1024;

    /// <summary>The metadata readers to apply to every jar. Default: <see cref="JarMetadataReaders.All"/>.</summary>
    public IReadOnlyList<IJarMetadataReader> MetadataReaders { get; init; } = JarMetadataReaders.All;
}
