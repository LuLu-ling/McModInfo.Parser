# McModInfo.Parser

Fast, allocation-conscious, non-locking parser for Minecraft mod files. It reads:

- **Mod information**: id, name, version, description, authors, homepage and the dependency list of
  **Fabric**, **Legacy Fabric**, **Quilt**, **Forge** (including `mcmod.info`), **NeoForge** and **LiteLoader** mods.
  A single file can declare several loaders at once.
- **Jar-in-Jar (JiJ)** dependencies, recursively, and the **dependency links** between the mods of a file and the jars
  embedded in it.

Targets .NET 10; runs on Windows, Linux and macOS; trimming/AOT compatible; no dependencies.

```csharp
using McModInfo.Parser;

JarNode file = JarParser.Default.Parse("mods/InstaRestock-Mod-3.0.0.jar");

foreach (ModInfo mod in file.Mods)
    Console.WriteLine($"{mod.Loader}: {mod.Name} ({mod.Id}) {mod.Version} by {string.Join(", ", mod.Authors)}");
```

```
Fabric: InstaRestock (instarestock) 3.0.0 by StarRinth
LegacyFabric: InstaRestock (instarestock) 3.0.0 by StarRinth
NeoForge: InstaRestock (instarestock) 3.0.0 by StarRinth
Forge: InstaRestock (instarestock) 3.0.0 by StarRinth
```

The tree of embedded jars:

```csharp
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

Which dependencies the file satisfies itself, and which must come from elsewhere:

```csharp
foreach (DependencyLink link in JarParser.Default.Parse("mods/sodium-fabric-0.8.14-beta.2+mc1.21.1.jar").GetDependencyLinks())
    Console.WriteLine(link);
```

```
Fabric:sodium 0.8.14-beta.2+mc1.21.1 -> Required minecraft 1.21 || 1.21.1
Fabric:sodium 0.8.14-beta.2+mc1.21.1 -> Required fabricloader >=0.16.0
Fabric:sodium 0.8.14-beta.2+mc1.21.1 -> Required fabric-block-view-api-v2 * (provided by Fabric:fabric-block-view-api-v2 1.0.11+ebb2264e19 in META-INF/jars/fabric-block-view-api-v2-1.0.11+ebb2264e19.jar)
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

### Mods

| Loader | Metadata | Notes |
|---|---|---|
| `Fabric` | `fabric.mod.json` | `depends` / `recommends` / `suggests` / `conflicts` / `breaks`, `provides` |
| `LegacyFabric` | `fabric.mod.json` | see below |
| `Quilt` | `quilt.mod.json` | `depends` / `breaks` (with `optional`), `provides`, `contributors` |
| `Forge` | `META-INF/mods.toml`, `mcmod.info` (1.12.2 and earlier) | `mandatory`; `requiredMods` / `dependencies` |
| `NeoForge` | `META-INF/neoforge.mods.toml`, or a `mods.toml` depending on `neoforge` | `type`: required / optional / incompatible / discouraged |
| `LiteLoader` | `litemod.json` | `name` is the id; `dependsOn`, `requiredAPIs` |

Each `ModInfo` carries `Loader`, `Id`, `Version`, `Name`, `Description`, `Authors`, `Url`, `Dependencies` and `Provides`.
Each `ModDependency` has a `ModId`, a `VersionRange` in the loader's own syntax (reported, not evaluated) and a
`Kind`: `Required`, `Recommended`, `Optional`, `Discouraged` or `Incompatible`. Some details:

- **Multi-loader files** report one `ModInfo` per loader. When two files describe the same mod for the same loader,
  the first wins: `neoforge.mods.toml` over `mods.toml` over `mcmod.info`.
- **Legacy Fabric** uses the same `fabric.mod.json` as Fabric, so the declarations decide. A mod is Legacy Fabric when
  it or a dependency has a `legacy-fabric-*` id, or when its `minecraft` dependency admits 1.13.2 or earlier
  (`~1.13.2`, `1.8.x`, `>=1.9 <=1.12.2`, a list of 1.12 versions, ...). A range spanning both eras (`>=1.8`) yields
  both a `LegacyFabric` and a `Fabric` mod. Without a usable `minecraft` dependency, a mod counts as Fabric.
- **`mcversion`** of `litemod.json` and `mcmod.info` becomes a required `minecraft` dependency, as on newer loaders.
- **`mcmod.info` in a LiteLoader mod** (common in masa's mods) only describes it. It completes the LiteLoader mod's
  description, homepage and authors instead of defining a Forge mod.
- **`${file.jarVersion}`** in Forge/NeoForge versions is resolved from the manifest's `Implementation-Version`.

### Dependency links

`JarNode.GetDependencyLinks()` links every dependency of every mod in a file, including its embedded jars, to the mod
in the same file that provides it, by id or `provides`. A provider must belong to the same loader family (Fabric,
Legacy Fabric and Quilt; Forge and NeoForge; LiteLoader). When several qualify, the same loader wins, then the copy
nested closest inside the dependent's own jar. `IsResolved` is false for what the file does not bundle: the game, the
loader, or other mods.

### Jar-in-Jar

| Mechanism | Declared in | Reported as |
|---|---|---|
| Fabric / Legacy Fabric JiJ | `fabric.mod.json` → `jars[].file` | `JarInJarSource.Fabric` |
| Quilt JiJ | `quilt.mod.json` → `quilt_loader.jars[]` | `JarInJarSource.Quilt` |
| Forge (1.18.2+) / NeoForge JarJar | `META-INF/jarjar/metadata.json` (with Maven coordinates) | `JarInJarSource.JarJar` + `MavenArtifact` |
| Legacy Forge (≤ 1.12.2), Sinytra Connector | `MANIFEST.MF` → `ContainedDeps`, `Embedded-Dependencies-Mod` | `JarInJarSource.Manifest` |

Every jar, root or nested, reports the mods it defines. Nesting is followed recursively; a jar declared by several
mechanisms appears once, with combined `Source` flags.

Broken input never aborts the walk: missing, corrupt, oversized or encrypted nested jars and malformed metadata are
recorded as `JarProblem`s on the affected node. Only an unreadable *root* file throws (`InvalidDataException`,
`FileNotFoundException`, ...).

## Options

```csharp
var parser = new JarParser(JarParserOptions.Default with
{
    ScanNestedJars = true,        // false: read only the file's own mods; no nested jar is listed, opened or inflated
    MaxDepth = 1,                 // open the root and its direct nested jars; list deeper ones without opening them
    IncludeUndeclaredJars = true, // also list *.jar entries no metadata declares
    MaxNestedJarSize = 64 << 20,  // bounds memory per nesting level (default 256 MiB)
    MaxMetadataSize = 1 << 20,    // default 4 MiB
});
```

`MaxDepth`, `MaxNestedJarSize` and `MaxMetadataSize` must be at least 1. Options are validated as they are set, so a
zero or negative value throws `ArgumentOutOfRangeException` from the `with` expression itself. To skip Jar-in-Jar
entirely, set `ScanNestedJars = false` rather than a depth of 0. Parsing a whole mods folder then needs no
decompression beyond each file's metadata.

### Extending: other metadata formats

Implement `IJarMetadataReader` and add it to `MetadataReaders`:

```csharp
sealed class MyLoaderReader : IJarMetadataReader
{
    public string EntryPath => "myloader.json";

    public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
    {
        // parse content, then report what you found:
        sink.AddMod(new ModInfo { Loader = ModLoader.Fabric, Id = "id", Version = "1.0", Name = "Name" });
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

Benchmark ([`benchmarks/`](benchmarks/McModInfo.Parser.Benchmarks)) on the 78 real mods of three instances (272 nested
jars, 61.5 MB inflated, every mod's full information and dependencies), Apple Silicon, .NET 10:

| Approach | Time | Allocated |
|---|---:|---:|
| `ZipArchive` + `JsonDocument` (conventional; reads only Fabric and JarJar declarations) | 139 ms | 229 MB |
| `JarParser.Parse`, sequential | 112 ms | 2.5 MB |
| `JarParser.ParseManyAsync` | 25 ms | 2.5 MB |

Nearly all of the remaining sequential time goes to zlib inflating the nested jars. A deflated zip keeps its
directory at the end, so it has to be inflated in full. Parsing all 78 mods costs less than inflating their nested
jars with `System.IO.Compression` alone.

### Architecture

Interface-oriented and layered. Each layer depends only on the abstractions of the layer beneath it.

```
McModInfo.Parser          Public API: IJarParser / JarParser (composition root), JarParserOptions, JarNode,
                          ModInfo, ModDependency, DependencyLink, MavenArtifact, JarProblem,
                          IJarMetadataReader / IJarMetadataSink (extension point)
   │
   ├─ Resolution          JarTreeResolver: depth-first walk, limits, error isolation
   │                      JarMetadataCollector: IJarMetadataSink, merging and placeholder resolution
   │                      DependencyLinker: dependency → providing mod within a jar tree
   │        │ depends on IJarArchive + IJarMetadataReader
   ├─ Metadata            one IJarMetadataReader per format: fabric.mod.json (+ FabricEra), quilt.mod.json,
   │                      jarjar/metadata.json, (neoforge.)mods.toml, mcmod.info, litemod.json, MANIFEST.MF
   │                      Json (Utf8JsonReader helpers), TomlScanner
   └─ Archive             IJarArchive ← ZipJarArchive (central directory, ZIP64, stored/deflated)
                          IByteSource ← File (RandomAccess) / Memory (pooled) / Slice (zero-copy) / Stream
```

## Building and testing

```bash
dotnet test --project tests/McModInfo.Parser.Tests
dotnet run -c Release --project benchmarks/McModInfo.Parser.Benchmarks -- --filter '*'
```

`RealModsTests` parse every mod file in the folders listed in `MCMODINFO_SAMPLES` (separated by `:` on Unix, `;` on
Windows; default: the `mods` folders under `~/Documents/minecraft/versions`, plus `~/Downloads/legacy-fabric` and
`~/Downloads/liteloader`). They check each node's nested jars and mods against an independent `ZipArchive` +
`JsonDocument` reading, and are skipped when no samples exist.

## License

[Apache License 2.0](LICENSE)
