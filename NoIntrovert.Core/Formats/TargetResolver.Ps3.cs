using LibPs3Kit;
using NoIntrovert.Core.Ps3;

namespace NoIntrovert.Core.Formats;

/// <summary>The rules for PS3 discs, packages and archives of either.</summary>
public static partial class TargetResolver
{
    /// <summary>
    /// A PS3 disc that isn't in an archive. A Redump image (.iso, encrypted) becomes a decrypted ISO, the target,
    /// which RPCS3 loads, or a JB folder (the disc's files); both need the disc's .dkey. A decrypted ISO is
    /// optimal, or becomes a JB folder without a key. A JB folder is optimal when that's your target, and is made
    /// into a decrypted ISO otherwise (no key needed: its files are decrypted already). Any of them can also be made
    /// into one ISO with the game's updates, DLC and mods.
    /// </summary>
    private static TargetPlan PlayStation3(SystemInfo system, FileSet set, string ext, AppSettings settings)
    {
        var id = system.Id;
        if (set.Format == KnownFormats.Ps3Installed) return Plan(id, TargetStatus.Optimal, TargetChoice.Leave, "Optimal");
        var (target, overridden) = TargetOverrides.Resolve(system, set, settings.TargetFormats);
        if (target is null) return Plan(id, TargetStatus.LeftAsIs, TargetChoice.Leave, "Left as is (your setting)");
        var folder = target.Container == TargetContainer.Folder;

        if (set.Format == KnownFormats.Ps3Pkg) return Ps3Package(id, set.Primary, iso: overridden && !folder);
        if (set.Format == KnownFormats.Ps3Folder)
            return folder
                ? Plan(id, TargetStatus.Optimal, TargetChoice.Leave, "Optimal", [TargetChoice.Ps3Iso, TargetChoice.Ps3FullIso])
                : Plan(id, TargetStatus.Convert, TargetChoice.Ps3Iso, "Convert → decrypted ISO", [TargetChoice.Ps3FullIso]);
        if (ext != ".iso" || !File.Exists(set.Primary)) return Plan(id, TargetStatus.LeftAsIs, TargetChoice.Leave, $"Left as is ({(ext.Length > 0 ? ext : "not a disc image")})");

        var state = Ps3Jobs.StateOf(set.Primary);
        if (state is null) return Plan(id, TargetStatus.LeftAsIs, TargetChoice.Leave, "Left as is (not a PS3 disc image)");
        var decrypted = state is EncryptionState.Decrypted or EncryptionState.NoEncryptedRegions;
        var noKey = !decrypted && Ps3Jobs.KeyFileFor(set.Primary, settings) is null ? "; needs its .dkey" : "";
        if (decrypted)
            return folder
                ? Plan(id, TargetStatus.Convert, TargetChoice.Ps3Folder, "Convert → JB folder", [TargetChoice.Ps3FullIso])
                : Plan(id, TargetStatus.Optimal, TargetChoice.Leave, "Optimal", [TargetChoice.Ps3Folder, TargetChoice.Ps3FullIso]);
        return folder
            ? Plan(id, TargetStatus.Convert, TargetChoice.Ps3Folder, $"Convert → JB folder (decrypted{noKey})", [TargetChoice.Ps3Iso, TargetChoice.Ps3FullIso])
            : Plan(id, TargetStatus.Convert, TargetChoice.Ps3Iso, $"Convert → decrypted ISO{(noKey.Length > 0 ? " (needs its .dkey)" : "")}", [TargetChoice.Ps3Folder, TargetChoice.Ps3FullIso]);
    }

    /// <summary>
    /// A PS3 .pkg. A game is unpacked to the folder it would install to, which RPCS3 runs, or put on an install disc
    /// (an ISO) when you ask for one. An update or DLC belongs with its game, so it's left for "ISO with updates &amp; DLC",
    /// but can be unpacked.
    /// </summary>
    private static TargetPlan Ps3Package(string id, string path, bool iso)
    {
        var facts = Ps3PackageFacts.Of(path);
        if (facts is null) return Plan(id, TargetStatus.LeftAsIs, TargetChoice.Leave, "Left as is (not a package NoIntrovert can read)");
        if (facts.Kind == Ps3PkgKind.Game)
            return iso
                ? Plan(id, TargetStatus.Convert, TargetChoice.Ps3PkgIso, "Convert → ISO (install disc)", [TargetChoice.Ps3PkgFolder])
                : Plan(id, TargetStatus.Convert, TargetChoice.Ps3PkgFolder, "Convert → game folder (unpacked)", [TargetChoice.Ps3PkgIso]);
        var what = facts.Kind switch
        {
            Ps3PkgKind.Update => $"an update for {facts.TitleId}; add it to its game's ISO",
            Ps3PkgKind.Dlc => $"DLC for {facts.TitleId}; add it to its game's ISO",
            _ => "a package that isn't a game",
        };
        return Plan(id, TargetStatus.LeftAsIs, TargetChoice.Leave, $"Left as is ({what})", [TargetChoice.Ps3PkgFolder]);
    }

    /// <summary>
    /// An archive holding a PS3 game. A disc (an image or its folder) becomes what it would become outside it; packages
    /// are unpacked, or put on an install disc. When it holds a disc and packages, they can become one ISO.
    /// </summary>
    private static TargetPlan Ps3InArchive(SystemInfo system, FileSet set, List<string> contents, AppSettings settings)
    {
        var id = system.Id;
        var (target, overridden) = TargetOverrides.Resolve(system, set, settings.TargetFormats);
        if (target is null) return Plan(id, TargetStatus.LeftAsIs, TargetChoice.Leave, "Left as is (your setting)", [TargetChoice.Files]);
        var folder = target.Container == TargetContainer.Folder;
        var packages = set.Holds([KnownFormats.Ps3Pkg]);
        if (set.Holds([KnownFormats.Ps3Folder, KnownFormats.Ps3Disc]) || contents.Contains(".iso"))
        {
            List<TargetChoice> others = [folder ? TargetChoice.Ps3Iso : TargetChoice.Ps3Folder];
            if (packages) others.Add(TargetChoice.Ps3FullIso);
            others.Add(TargetChoice.Files);
            return folder
                ? Plan(id, TargetStatus.Convert, TargetChoice.Ps3Folder, "Convert → JB folder (unpacked)", others)
                : Plan(id, TargetStatus.Convert, TargetChoice.Ps3Iso, "Convert → decrypted ISO (unpacked)", others);
        }
        if (!packages) return Plan(id, TargetStatus.LeftAsIs, TargetChoice.Leave, "Left as is (no PS3 game found inside)", [TargetChoice.Files]);
        return overridden && !folder
            ? Plan(id, TargetStatus.Convert, TargetChoice.Ps3PkgIso, "Convert → ISO (install disc)", [TargetChoice.Ps3PkgFolder, TargetChoice.Files])
            : Plan(id, TargetStatus.Convert, TargetChoice.Ps3PkgFolder, "Convert → game folder (from its .pkg)", [TargetChoice.Ps3PkgIso, TargetChoice.Files]);
    }
}
