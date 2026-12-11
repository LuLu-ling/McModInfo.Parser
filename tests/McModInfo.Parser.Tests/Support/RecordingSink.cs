namespace McModInfo.Parser.Tests.Support;

/// <summary>Records what a metadata reader reports.</summary>
internal sealed class RecordingSink : IJarMetadataSink
{
    public List<ModInfo> Mods { get; } = [];

    public List<(string Path, JarInJarSource Source, MavenArtifact? Artifact)> NestedJars { get; } = [];

    public string? JarVersion { get; private set; }

    public static RecordingSink Read(IJarMetadataReader reader, string content)
    {
        var sink = new RecordingSink();
        reader.Read(System.Text.Encoding.UTF8.GetBytes(content), sink);
        return sink;
    }

    public void AddMod(ModInfo modInfo) => Mods.Add(modInfo);

    public void AddNestedJar(string path, JarInJarSource source, MavenArtifact? artifact = null) =>
        NestedJars.Add((path, source, artifact));

    public void SetJarVersion(string version) => JarVersion = version;
}
