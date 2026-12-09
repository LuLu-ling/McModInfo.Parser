# JarInJarParser

Fast, allocation-conscious, non-locking parser for the **Jar-in-Jar (JiJ)** dependencies embedded in Minecraft
**Fabric**, **Quilt**, **Forge** and **NeoForge** mods. Targets .NET 10; runs on Windows, Linux and macOS; trimming/AOT compatible; no dependencies.

```csharp
using JarInJarParser;

JarNode mod = JarParser.Default.Parse("mods/tacz-forge-1.20.1-1.2.0-hotfix2.jar");

foreach (JarNode jar in mod.DescendantsAndSelf())
    Console.WriteLine($"{new string(' ', jar.Depth * 2)}{jar.Path} {jar.Artifact} [{string.Join(", ", jar.Mods)}]");
```

```
mods/tacz-forge-1.20.1-1.2.0-hotfix2.jar  [Forge:tacz 1.2.0-hotfix2]
  META-INF/jarjar/simplebedrockmodel-2.6.3-forge-mc1.20.1.jar com.github.mcmodderanchor:simplebedrockmodel:2.6.3-forge-mc1.20.1 [Forge:simplebedrockmodel 2.6.3-forge-mc1.20.1]
    META-INF/jarjar/mae-1.1.4.jar com.maydaymemory:mae:1.1.4 []
    META-INF/jarjar/mixinextras-forge-0.3.6.jar io.github.llamalad7:mixinextras-forge:0.3.6 [Forge:mixinextras 0.3.6]
      META-INF/jars/MixinExtras-0.3.6.jar com.github.LlamaLad7:MixinExtras:0.3.6 []
  META-INF/jarjar/commons-math3-3.6.1.jar org.apache.commons:commons-math3:3.6.1 []
  ...
```

A whole mods folder, in parallel, with per-file error isolation:

```csharp
IReadOnlyList<JarParseResult> results =
    await JarParser.Default.ParseManyAsync(Directory.EnumerateFiles(modsDir, "*.jar"));

foreach (var result in results)
    Console.WriteLine(result.Succeeded ? $"{result.Path}: {result.Jar.Descendants().Count()} nested" : $"{result.Path}: {result.Error!.Message}");
```

## What it understands

| Mechanism | Declared in | Reported as |
|---|---|---|
| Fabric JiJ | `fabric.mod.json` → `jars[].file` | `JarInJarSource.Fabric` |
| Quilt JiJ | `quilt.mod.json` → `quilt_loader.jars[]` | `JarInJarSource.Quilt` |
| Forge (1.18.2+) / NeoForge JarJar | `META-INF/jarjar/metadata.json` (with Maven coordinates) | `JarInJarSource.JarJar` + `MavenArtifact` |
| Legacy Forge (≤ 1.12.2), Sinytra Connector | `MANIFEST.MF` → `ContainedDeps`, `Embedded-Dependencies-Mod` | `JarInJarSource.Manifest` |

Every jar, root or nested, also reports the **mods it defines** (`ModInfo`: loader, id, version, name) from
`fabric.mod.json`, `quilt.mod.json`, `META-INF/mods.toml` and `META-INF/neoforge.mods.toml`. A `mods.toml` that
depends on `neoforge` is attributed to NeoForge, and `${file.jarVersion}` is resolved from `Implementation-Version`.
Nesting is followed recursively; a jar declared by several mechanisms appears once, with combined `Source` flags.

Broken input never aborts the walk: missing, corrupt, oversized or encrypted nested jars and malformed metadata are
recorded as `JarProblem`s on the affected node. Only an unreadable *root* file throws (`InvalidDataException`,
`FileNotFoundException`, ...).

## Options

```csharp
var parser = new JarParser(JarParserOptions.Default with
{
    MaxDepth = 1,                 // open the root and its direct nested jars; list deeper ones without opening them
    IncludeUndeclaredJars = true, // also list *.jar entries no metadata declares
    MaxNestedJarSize = 64 << 20,  // bounds memory per nesting level (default 256 MiB)
    MaxMetadataSize = 1 << 20,    // default 4 MiB
});
```

### Extending: other metadata formats

Implement `IJarMetadataReader` and add it to `MetadataReaders`:

```csharp
sealed class MyLoaderReader : IJarMetadataReader
{
    public string EntryPath => "myloader.json";

    public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
    {
        // parse content, then report what you found:
        sink.AddMod(new ModInfo(ModLoader.Fabric, "id", "1.0", "Name"));
        sink.AddNestedJar("libs/dependency.jar", JarInJarSource.Fabric);
    }
}

var parser = new JarParser(JarParserOptions.Default with
{
    MetadataReaders = [.. JarMetadataReaders.All, new MyLoaderReader()],
});
```

## Design

### No file locking

Files are opened with `FileShare.ReadWrite | FileShare.Delete` and read with positional I/O (`RandomAccess.Read`,
no shared stream position), then closed before `Parse` returns. While a parse runs, other processes can still read,
overwrite, rename or delete the jar. Only an opener that demands exclusive access (`FileShare.None`) is refused, on
every OS, as long as any handle is open.

### Light on I/O and memory

- Only the zip **central directory** is loaded. For small archives it comes in the same read as the end record.
  Entries are found by scanning the directory without allocating, and only the metadata files and declared
  nested jars are ever decompressed.
- Metadata is parsed in place from pooled buffers: `Utf8JsonReader` for JSON, a forward-only tolerant scanner for
  TOML and the manifest. Strings are materialized only for the values that are kept.
- Nested jars are walked depth-first. A *stored* nested jar is read in place as a window of its parent, with no copy.
  A *deflated* one is inflated into an `ArrayPool` buffer, which is returned as soon as its subtree is built.
  At any time, memory holds at most one nested jar per nesting level.

Benchmark ([`benchmarks/`](benchmarks/JarInJarParser.Benchmarks)) on the 78 real mods of three instances (272 nested
jars, 61.5 MB inflated), Apple Silicon, .NET 10:

| Approach | Time | Allocated |
|---|---:|---:|
| `ZipArchive` + `JsonDocument` (conventional; reads only Fabric and JarJar) | 141 ms | 234 MB |
| `JarParser.Parse`, sequential | 113 ms | 0.69 MB |
| `JarParser.ParseManyAsync` | 25 ms | 0.70 MB |

Nearly all of the remaining sequential time goes to zlib inflating the nested jars. A deflated zip keeps its
directory at the end, so it has to be inflated in full. Parsing all 78 mods costs less than inflating their nested
jars with `System.IO.Compression` alone.

### Architecture

Interface-oriented and layered. Each layer depends only on the abstractions of the layer beneath it.

```
JarInJarParser            Public API: IJarParser / JarParser (composition root), JarParserOptions,
                          JarNode, ModInfo, MavenArtifact, JarProblem, IJarMetadataReader / IJarMetadataSink
   │
   ├─ Resolution          JarTreeResolver: depth-first walk, limits, error isolation
   │                      JarMetadataCollector: IJarMetadataSink, merging and placeholder resolution
   │        │ depends on IJarArchive + IJarMetadataReader
   ├─ Metadata            one IJarMetadataReader per format: Fabric, Quilt, JarJar, mods.toml, MANIFEST.MF
   │                      Json (Utf8JsonReader helpers), TomlScanner
   └─ Archive             IJarArchive ← ZipJarArchive (central directory, ZIP64, stored/deflated)
                          IByteSource ← File (RandomAccess) / Memory (pooled) / Slice (zero-copy) / Stream
```

## Building and testing

```bash
dotnet test --project tests/JarInJarParser.Tests
dotnet run -c Release --project benchmarks/JarInJarParser.Benchmarks -- --filter '*'
```

`RealModsTests` parse every jar in the `mods` folders under `JARINJAR_SAMPLES` (default
`~/Documents/minecraft/versions`) and check each node against an independent `ZipArchive` + `JsonDocument`
reading. They are skipped when no samples exist.

## License

[Apache License 2.0](LICENSE)
