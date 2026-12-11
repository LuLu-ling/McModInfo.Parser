using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using McModInfo.Parser.Archive;
using McModInfo.Parser.Tests.Support;

namespace McModInfo.Parser.Tests;

public class ZipJarArchiveTests
{
    private static readonly byte[] Large = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("compressible content ", 5000)));

    [Fact]
    public void Finds_and_reads_stored_and_deflated_entries()
    {
        using var archive = Open(new TestJar()
            .With("dir/deflated.txt", Large)
            .With("stored.txt", Large, CompressionLevel.NoCompression)
            .With("empty.txt", []));

        Assert.True(archive.TryGetEntry("dir/deflated.txt", out var deflated));
        Assert.True(archive.TryGetEntry("stored.txt", out var stored));
        Assert.True(archive.TryGetEntry("empty.txt", out var empty));
        Assert.False(archive.TryGetEntry("dir/", out _));
        Assert.False(archive.TryGetEntry("missing.txt", out _));

        Assert.Equal(8, deflated.Method);
        Assert.Equal(0, stored.Method);
        Assert.Equal(Large.Length, deflated.UncompressedSize);
        Assert.Equal(Large, ReadAll(archive, deflated));
        Assert.Equal(Large, ReadAll(archive, stored));
        Assert.Empty(ReadAll(archive, empty));
    }

    [Fact]
    public void Opens_stored_and_deflated_nested_archives()
    {
        var nested = new TestJar().With("inner.txt", "hello");
        using var archive = Open(new TestJar()
            .With("stored.jar", nested, CompressionLevel.NoCompression)
            .With("deflated.jar", nested));

        foreach (var name in new[] { "stored.jar", "deflated.jar" })
        {
            Assert.True(archive.TryGetEntry(name, out var entry));
            using var inner = archive.OpenNested(entry);
            Assert.True(inner.TryGetEntry("inner.txt", out var text));
            Assert.Equal("hello"u8.ToArray(), ReadAll(inner, text));
        }
    }

    [Fact]
    public void Supports_archive_comments_and_prepended_data()
    {
        var zip = new TestJar().With("a.txt", "a").ToArray();
        var comment = Encoding.ASCII.GetBytes("comment PK\u0005\u0006 that looks like an end record but is not one");
        BinaryPrimitives.WriteUInt16LittleEndian(zip.AsSpan(zip.Length - 2), (ushort)comment.Length);
        byte[] patched = [.. "#!/bin/sh stub\n"u8, .. zip, .. comment];

        using var archive = ZipJarArchive.Open(new MemoryByteSource(patched));

        Assert.True(archive.TryGetEntry("a.txt", out var entry));
        Assert.Equal("a"u8.ToArray(), ReadAll(archive, entry));
    }

    [Fact]
    public void Finds_entries_by_extension_ignoring_case()
    {
        using var archive = Open(new TestJar()
            .With("META-INF/jars/", [])
            .With("META-INF/jars/a.jar", [])
            .With("B.JAR", [])
            .With("notajar.txt", [])
            .With(".jar", []));

        Assert.Equal(["META-INF/jars/a.jar", "B.JAR"], archive.FindEntries(".jar"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    [InlineData(400)]
    public void Rejects_data_that_is_not_a_zip(int length)
    {
        var data = new byte[length];
        Random.Shared.NextBytes(data);

        Assert.Throws<InvalidDataException>(() => ZipJarArchive.Open(new MemoryByteSource(data)));
    }

    [Fact]
    public void Rejects_truncated_and_corrupt_entry_data()
    {
        var zip = new TestJar().With("a.txt", Large).ToArray();
        using var archive = ZipJarArchive.Open(new MemoryByteSource(zip));
        Assert.True(archive.TryGetEntry("a.txt", out var entry));

        zip.AsSpan(40, 200).Fill(0xFF); // Inside the deflated data.

        Assert.Throws<InvalidDataException>(() => archive.ReadEntry(entry).Dispose());
    }

    private static ZipJarArchive Open(TestJar jar) => ZipJarArchive.Open(new MemoryByteSource(jar.ToArray()));

    private static byte[] ReadAll(IJarArchive archive, ArchiveEntry entry)
    {
        using var content = archive.ReadEntry(entry);
        return content.Memory.ToArray();
    }
}
