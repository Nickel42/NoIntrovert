using LibPs3Kit;
using NoIntrovert.Core.Formats;
using NoIntrovert.Core.Jobs;

namespace NoIntrovert.Core.Ps3;

/// <summary>What to add to a PS3 disc: packages (updates, DLC) and mod folders, whose files replace the disc's own (a later one wins).</summary>
public sealed record Ps3AddOnSet(IReadOnlyList<string> Packages, IReadOnlyList<string> Mods)
{
    public bool IsEmpty => Packages.Count == 0 && Mods.Count == 0;
}

/// <summary>A disc's own facts: which game it is, its version, and the packages already on it.</summary>
public sealed record Ps3DiscFacts(string? TitleId, string? Title, string? AppVersion, IReadOnlyList<Ps3PackageFacts> Packages)
{
    /// <summary>
    /// The empty file RPCS3 makes when it first starts a disc: while it's there, RPCS3 doesn't install what's on the
    /// disc, so a disc already played needs it deleted (in dev_hdd0/game).
    /// </summary>
    public string LockFile => $"＄locks/{TitleId ?? "<title ID>"}_v{AppVersion ?? "01.00"}";
}

/// <summary>
/// A PS3 disc and its game's updates, DLC and mods as one decrypted ISO, made by lib-ps3-kit. The packages go in whole,
/// in PS3_EXTRA, and RPCS3 installs them when the ISO is first booted; nothing is unwrapped or signed again. The disc
/// it's made from is never removed: the new ISO can't be turned back into it.
/// </summary>
public static class Ps3AddOnJobs
{
    /// <summary>Reads a disc's facts; null when it isn't a PS3 disc that can be opened.</summary>
    public static Ps3DiscFacts? DiscOf(string source, AppSettings settings)
    {
        try
        {
            ParamSfo? sfo;
            string? id = null;
            DiscKey? key = null;
            if (Directory.Exists(source))
            {
                using var s = File.OpenRead(Path.Combine(source, "PS3_GAME", "PARAM.SFO"));
                sfo = ParamSfo.TryRead(s);
            }
            else
            {
                key = KeyFor(source, settings);
                using var disc = Ps3Disc.Open(source);
                sfo = disc.ReadParamSfo(key);
                id = disc.DiscTitleId?.Replace("-", "");
            }
            var on = Ps3Converter.PackagesOn(source, key).Select(p => Ps3PackageFacts.From(p, "")).ToList();
            return new(sfo?.TitleId ?? id, sfo?.Title, sfo?.AppVersion, on);
        }
        catch (Exception ex) when (ex is Ps3Exception or IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    /// <summary>
    /// The updates and DLC for <paramref name="titleId"/> in the disc's folder and two levels of folders under it, in
    /// the order they install, each release once.
    /// </summary>
    public static IReadOnlyList<Ps3PackageFacts> FindFor(string source, string? titleId)
    {
        var folder = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(source)));
        return titleId is null || folder is null ? [] : FindIn(folder, titleId);
    }

    internal static IReadOnlyList<Ps3PackageFacts> FindIn(string folder, string? titleId)
    {
        var found = new List<Ps3PackageFacts>();
        try
        {
            var how = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive };
            foreach (var path in Directory.EnumerateFiles(folder, "*.pkg", how))
                if (Ps3PackageFacts.Of(path) is { Kind: Ps3PkgKind.Update or Ps3PkgKind.Dlc } p
                    && string.Equals(p.TitleId, titleId, StringComparison.OrdinalIgnoreCase) && !found.Any(p.SameAs)) found.Add(p);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return Ps3PackageFacts.InOrder(found);
    }

    /// <summary>
    /// The ISO. <paramref name="chosen"/> is what goes in; null takes the updates and DLC found beside the disc.
    /// <paramref name="outputFolder"/> is where it goes when the disc isn't in its own place (unpacked from an archive).
    /// </summary>
    public static JobOutcome Build(JobContext c, string source, Ps3AddOnSet? chosen, string? outputFolder = null)
    {
        var s = c.Settings;
        c.Report.SetStage("Reading");
        if (DiscOf(source, s) is not { } disc) return JobOutcome.Failed("it isn't a PS3 disc NoIntrovert can open");
        chosen ??= new(FindFor(source, disc.TitleId).Select(p => p.Path).ToList(), []);
        if (chosen.IsEmpty) return JobOutcome.Skipped("no updates or DLC for it were found beside it; choose them first");

        var packages = new List<Ps3PackageFacts>();
        foreach (var path in chosen.Packages)
        {
            if (Ps3PackageFacts.Of(path) is not { } p) return JobOutcome.Failed($"{Path.GetFileName(path)} is missing, or isn't a PS3 package NoIntrovert can read");
            if (p.Kind == Ps3PkgKind.Game) return JobOutcome.Failed($"{Path.GetFileName(path)} is a game of its own, not an update or DLC");
            if (disc.Packages.Concat(packages).Any(p.SameAs))
            {
                c.Log.Info($"  {Path.GetFileName(path)} is on the disc already");
                continue;
            }
            if (disc.TitleId is not null && !string.Equals(p.TitleId, disc.TitleId, StringComparison.OrdinalIgnoreCase))
                c.Log.Warn($"  {Path.GetFileName(path)} is for {p.TitleId}, not this disc's {disc.TitleId}: the game may not see it");
            packages.Add(p);
        }
        packages = Ps3PackageFacts.InOrder(packages);
        if (chosen.Mods.FirstOrDefault(m => !Directory.Exists(m)) is { } gone) return JobOutcome.Failed($"the mod folder {gone} doesn't exist");
        if (packages.Count == 0 && chosen.Mods.Count == 0) return JobOutcome.Skipped("everything chosen is on the disc already");

        var folder = outputFolder ?? OutputPaths.FolderFor(s, source);
        var output = OutputPaths.Available(Path.Combine(folder, NameFor(source, packages, chosen.Mods.Count) + ".iso"), s.Output.Overwrite);
        if (PathNames.Same(output, source)) return JobOutcome.Failed("the new ISO would replace the one it's made from");
        c.Log.Info($"Converting {Path.GetFileName(source)} + {Describe(packages, chosen.Mods.Count)} → {Path.GetFileName(output)}");
        Ps3AddOnResult r;
        try
        {
            r = Ps3Converter.AddToIso(source, output, KeyFor(source, s), new(packages.Select(p => p.Path).ToList(), chosen.Mods), new Ps3Options
            {
                Verify = true,
                Overwrite = s.Output.Overwrite,
                MaxParallelFiles = !Drives.IsSpinning(source) && !Drives.IsSpinning(folder) ? 4 : 1,
            }, Ps3Jobs.ProgressFor(c, "Making the ISO"), c.Token);
        }
        catch (Ps3Exception ex) { return JobOutcome.Failed(ex.Error == Ps3Error.KeyMissing ? Ps3Jobs.NoKeyMessage : ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return JobOutcome.Failed(ex.Message);
        }

        var notes = new List<string>();
        if (packages.Count > 0)
            notes.Add($"RPCS3 installs the {Describe(packages, 0)} when the ISO is first booted. If it has started this game before, first delete dev_hdd0/game/{disc.LockFile} in RPCS3's folder.");
        if (chosen.Mods.Count > 0) notes.Add($"Mods: {Words.Count(r.FilesReplaced, "file")} replaced, {r.FilesAdded:N0} added.");
        foreach (var n in notes) c.Log.Info("  " + n);
        if (Ps3PackageJobs.CopyLicenses(c, packages, folder) is { } licenses) notes.Add(licenses);
        if (s.Output.ReplacesOriginals) c.Log.Info($"  {Path.GetFileName(source)} stays: an ISO with add-ons can't be turned back into it");
        c.Log.Success($"{Path.GetFileName(source)} → {Path.GetFileName(r.Image.Output)}");
        return new JobOutcome(JobStatus.Succeeded, Path.GetFileName(r.Image.Output), Details: string.Join("\n", notes));
    }

    /// <summary>"Game (USA) [v01.05] [2 DLC] [Mod]": the disc's name and what was added.</summary>
    internal static string NameFor(string source, IReadOnlyList<Ps3PackageFacts> packages, int mods)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(source));
        if (Directory.Exists(source)) { if (name.EndsWith(".ps3", StringComparison.OrdinalIgnoreCase)) name = name[..^4]; }
        else name = Path.GetFileNameWithoutExtension(name);
        if (packages.LastOrDefault(p => p.Kind == Ps3PkgKind.Update) is { } update) name += $" [v{update.Version ?? "?"}]";
        if (packages.Count(p => p.Kind != Ps3PkgKind.Update) is > 0 and var dlc) name += $" [{dlc} DLC]";
        return mods == 0 ? name : name + (mods == 1 ? " [Mod]" : $" [{mods} Mods]");
    }

    /// <summary>"2 updates, 1 DLC, 1 mod".</summary>
    public static string Describe(IReadOnlyCollection<Ps3PackageFacts> packages, int mods)
    {
        var updates = packages.Count(p => p.Kind == Ps3PkgKind.Update);
        var parts = new List<string>();
        if (updates > 0) parts.Add(Words.Count(updates, "update"));
        if (packages.Count > updates) parts.Add($"{packages.Count - updates} DLC");
        if (mods > 0) parts.Add(Words.Count(mods, "mod"));
        return string.Join(", ", parts);
    }

    /// <summary>An image's disc key, or null when it has none (a decrypted image or a folder needs none).</summary>
    private static DiscKey? KeyFor(string source, AppSettings settings) =>
        !Directory.Exists(source) && Ps3Jobs.KeyFileFor(source, settings) is { } file ? DiscKey.Load(file) : null;
}
