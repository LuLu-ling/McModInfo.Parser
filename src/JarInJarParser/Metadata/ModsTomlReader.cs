namespace JarInJarParser.Metadata;

/// <summary>
/// Reads the <c>[[mods]]</c> of a Forge <c>META-INF/mods.toml</c> or NeoForge <c>META-INF/neoforge.mods.toml</c>.
/// A <c>mods.toml</c> that depends on <c>neoforge</c> is attributed to NeoForge (NeoForge before 20.5).
/// </summary>
internal sealed class ModsTomlReader(string entryPath, ModLoader loader) : IJarMetadataReader
{
    public string EntryPath => entryPath;

    public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
    {
        var mods = new List<(string Id, string? Version, string? Name)>(1);
        var modLoader = loader;
        var section = Section.Other;
        string? id = null, version = null, name = null;

        var scanner = new TomlScanner(content);
        while (scanner.Read())
        {
            if (scanner.Token != TomlToken.KeyValue)
            {
                Flush();
                section = scanner.Token != TomlToken.ArrayTable ? Section.Other
                    : scanner.Name.SequenceEqual("mods"u8) ? Section.Mod
                    : scanner.Name.StartsWith("dependencies."u8) ? Section.Dependency
                    : Section.Other;
            }
            else if (section == Section.Mod)
            {
                if (scanner.Name.SequenceEqual("modId"u8))
                {
                    id = scanner.GetString();
                }
                else if (scanner.Name.SequenceEqual("version"u8))
                {
                    version = scanner.GetString();
                }
                else if (scanner.Name.SequenceEqual("displayName"u8))
                {
                    name = scanner.GetString();
                }
            }
            else if (section == Section.Dependency && scanner.Name.SequenceEqual("modId"u8) && scanner.GetString() == "neoforge")
            {
                modLoader = ModLoader.NeoForge;
            }
        }

        Flush();
        foreach (var mod in mods)
        {
            sink.AddMod(new ModInfo(modLoader, mod.Id, mod.Version, mod.Name));
        }

        void Flush()
        {
            if (id is not null)
            {
                mods.Add((id, version, name));
            }

            id = version = name = null;
        }
    }

    private enum Section
    {
        Other,
        Mod,
        Dependency,
    }
}
