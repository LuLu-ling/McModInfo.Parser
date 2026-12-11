using System.IO.Compression;
using System.Text;

namespace McModInfo.Parser.Tests.Support;

/// <summary>Builds jar files in memory.</summary>
internal sealed class TestJar
{
    private readonly List<(string Path, byte[] Content, CompressionLevel Level)> _entries = [];

    public TestJar With(string path, string content, CompressionLevel level = CompressionLevel.Optimal) =>
        With(path, Encoding.UTF8.GetBytes(content), level);

    public TestJar With(string path, TestJar nested, CompressionLevel level = CompressionLevel.Optimal) =>
        With(path, nested.ToArray(), level);

    public TestJar With(string path, byte[] content, CompressionLevel level = CompressionLevel.Optimal)
    {
        _entries.Add((path, content, level));
        return this;
    }

    public static TestJar Fabric(string id, string version, params string[] jars) =>
        new TestJar().With("fabric.mod.json",
            $$"""{"schemaVersion":1,"id":"{{id}}","version":"{{version}}","jars":[{{string.Join(',', jars.Select(j => $$"""{"file":"{{j}}"}"""))}}]}""");

    public byte[] ToArray()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content, level) in _entries)
            {
                using var entry = zip.CreateEntry(path, level).Open();
                entry.Write(content);
            }
        }

        return stream.ToArray();
    }

    public JarNode Parse(JarParserOptions? options = null) =>
        new JarParser(options).Parse(new MemoryStream(ToArray()), "test.jar");
}
