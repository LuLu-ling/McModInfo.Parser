namespace JarInJarParser.Resolution;

/// <summary>A nested jar declared by its parent's metadata.</summary>
internal readonly record struct NestedJarDeclaration(string Path, JarInJarSource Source, MavenArtifact? Artifact);

/// <summary>Accumulates what the metadata readers report for one jar.</summary>
internal sealed class JarMetadataCollector : IJarMetadataSink
{
    private const string JarVersionPlaceholder = "${file.jarVersion}";

    private List<ModInfo>? _mods;
    private List<NestedJarDeclaration>? _nestedJars;
    private List<JarProblem>? _problems;
    private string? _jarVersion;

    public IReadOnlyList<NestedJarDeclaration> NestedJars => _nestedJars ?? (IReadOnlyList<NestedJarDeclaration>)[];

    public IReadOnlyList<JarProblem> Problems => _problems ?? (IReadOnlyList<JarProblem>)[];

    public void AddMod(ModInfo modInfo)
    {
        ArgumentNullException.ThrowIfNull(modInfo);
        (_mods ??= []).Add(modInfo);
    }

    public void AddNestedJar(string path, JarInJarSource source, MavenArtifact? artifact = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        path = path.Trim().TrimStart('/');
        if (path.Length == 0)
        {
            return;
        }

        _nestedJars ??= [];
        var index = _nestedJars.FindIndex(jar => jar.Path == path);
        if (index < 0)
        {
            _nestedJars.Add(new NestedJarDeclaration(path, source, artifact));
            return;
        }

        var existing = _nestedJars[index];
        _nestedJars[index] = existing with { Source = existing.Source | source, Artifact = existing.Artifact ?? artifact };
    }

    public void SetJarVersion(string version) => _jarVersion ??= version;

    public void AddProblem(JarProblemKind kind, string entryPath, string message) =>
        (_problems ??= []).Add(new JarProblem(kind, entryPath, message));

    /// <summary>
    /// The distinct reported mods, with <c>${file.jarVersion}</c> resolved from the jar version. Jars that ship both
    /// <c>mods.toml</c> and <c>neoforge.mods.toml</c> often describe the same mod twice.
    /// </summary>
    public IReadOnlyList<ModInfo> GetMods()
    {
        if (_mods is null)
        {
            return [];
        }

        var mods = new List<ModInfo>(_mods.Count);
        foreach (var mod in _mods)
        {
            var resolved = _jarVersion is not null && mod.Version == JarVersionPlaceholder ? mod with { Version = _jarVersion } : mod;
            if (!mods.Contains(resolved))
            {
                mods.Add(resolved);
            }
        }

        return mods;
    }
}
