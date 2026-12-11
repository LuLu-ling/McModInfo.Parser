using McModInfo.Parser.Archive;
using McModInfo.Parser.Tests.Support;

namespace McModInfo.Parser.Tests;

public sealed class FileLockingTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();

    public void Dispose() => _directory.Delete(recursive: true);

    [Fact]
    public void Open_file_can_be_read_overwritten_renamed_and_deleted_by_others()
    {
        var path = CreateJar("open.jar");
        using var source = FileByteSource.Open(path); // As held during a parse.

        using (var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            Assert.True(reader.ReadByte() >= 0);
        }

        using (var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            writer.WriteByte(0);
        }

        var renamed = Path.Combine(_directory.FullName, "renamed.jar");
        File.Move(path, renamed);
        File.Delete(renamed);
        Assert.False(File.Exists(renamed));
    }

    [Fact]
    public void Parse_releases_the_file_before_returning()
    {
        var path = CreateJar("released.jar");

        JarParser.Default.Parse(path);

        // Exclusive access fails while any handle (or, on Unix, any .NET advisory lock) remains.
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
        }

        File.Delete(path);
    }

    [Fact]
    public void Parse_releases_the_file_when_it_is_not_a_jar()
    {
        var path = Path.Combine(_directory.FullName, "broken.jar");
        File.WriteAllText(path, "not a zip");

        Assert.Throws<InvalidDataException>(() => JarParser.Default.Parse(path));

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
        }
    }

    private string CreateJar(string name)
    {
        var path = Path.Combine(_directory.FullName, name);
        File.WriteAllBytes(path, TestJar.Fabric("mod", "1.0", "a.jar").With("a.jar", new TestJar()).ToArray());
        return path;
    }
}
