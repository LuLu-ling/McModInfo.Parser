using BenchmarkDotNet.Attributes;

namespace McModInfo.Parser.Benchmarks;

/// <summary>
/// Parses every jar in the <c>mods</c> folders under <c>MCMODINFO_SAMPLES</c>
/// (default <c>~/Documents/minecraft/versions</c>), including all nested jars.
/// </summary>
[MemoryDiagnoser]
public class ParseBenchmarks
{
    private string[] _mods = [];

    [GlobalSetup]
    public void Setup()
    {
        var root = Environment.GetEnvironmentVariable("MCMODINFO_SAMPLES")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents", "minecraft", "versions");
        _mods = Directory.GetFiles(root, "*.jar", SearchOption.AllDirectories)
            .Where(path => Path.GetFileName(Path.GetDirectoryName(path)) == "mods")
            .ToArray();
        if (_mods.Length == 0)
        {
            throw new InvalidOperationException($"No mods found under {root}.");
        }
    }

    [Benchmark(Baseline = true, Description = "ZipArchive + JsonDocument")]
    public int ZipArchiveBaseline()
    {
        var jars = 0;
        foreach (var mod in _mods)
        {
            jars += ZipArchiveParser.Parse(mod);
        }

        return jars;
    }

    [Benchmark(Description = "JarParser")]
    public int JarParserSequential()
    {
        var jars = 0;
        foreach (var mod in _mods)
        {
            jars += JarParser.Default.Parse(mod).DescendantsAndSelf().Count();
        }

        return jars;
    }

    [Benchmark(Description = "JarParser.ParseManyAsync")]
    public async Task<int> JarParserParallel()
    {
        var results = await JarParser.Default.ParseManyAsync(_mods).ConfigureAwait(false);
        return results.Sum(result => result.Jar!.DescendantsAndSelf().Count());
    }
}
