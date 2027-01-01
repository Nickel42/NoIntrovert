using System.Collections.Concurrent;
using LibPs3Kit;
using NoIntrovert.Core.Formats;
using NoIntrovert.Core.Jobs;

namespace NoIntrovert.Core.Ps3;

/// <summary>What a PS3 .pkg says about itself: enough to list it, sort it and match it to its game.</summary>
public sealed record Ps3PackageFacts(string Path, Ps3PkgKind Kind, string Title, string? TitleId, string? Version, string ContentId,
    string InstallDirectory, long Size, bool NeedsLicense)
{
    /// <summary>Facts already read, by file (and its size and time, so a changed file is read again).</summary>
    private static readonly ConcurrentDictionary<string, (long Size, long Ticks, Ps3PackageFacts? Facts)> Known = new(PathNames.Comparer);

    /// <summary>The facts of <paramref name="path"/>, or null when it isn't a PS3 package that can be read whole.</summary>
    public static Ps3PackageFacts? Of(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;
            var full = info.FullName;
            if (Known.TryGetValue(full, out var known) && known.Size == info.Length && known.Ticks == info.LastWriteTimeUtc.Ticks) return known.Facts;
            Ps3PackageFacts? facts;
            try { facts = From(Ps3Pkg.Open(full), full); }
            catch (Ps3Exception) { facts = null; }
            Known[full] = (info.Length, info.LastWriteTimeUtc.Ticks, facts);
            return facts;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public static Ps3PackageFacts From(Ps3Pkg p, string path) =>
        new(path, p.Kind, p.Title, p.TitleId, p.Version, p.ContentId, p.InstallDirectory, p.Size, p.NeedsLicense);

    /// <summary>The license a package may need, named after its content ID, when it's in the package's folder.</summary>
    public string? RapFile
    {
        get
        {
            try
            {
                return System.IO.Path.GetDirectoryName(Path) is { } folder && Directory.Exists(folder)
                    ? Directory.EnumerateFiles(folder).FirstOrDefault(f => System.IO.Path.GetFileName(f).Equals(RapName, StringComparison.OrdinalIgnoreCase)) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    public string RapName => ContentId + ".rap";

    /// <summary>Whether both are the same release of the same content (a copy under another name, say).</summary>
    public bool SameAs(Ps3PackageFacts other) => ContentId == other.ContentId && Version == other.Version && Size == other.Size;

    /// <summary>In the order they must install: a game, its updates from the oldest on, then DLC and the rest.</summary>
    public static List<Ps3PackageFacts> InOrder(IEnumerable<Ps3PackageFacts> packages) =>
        packages.OrderBy(p => p.Kind switch { Ps3PkgKind.Game => 0, Ps3PkgKind.Update => 1, Ps3PkgKind.Dlc => 2, _ => 3 })
            .ThenBy(p => p.Kind == Ps3PkgKind.Update && System.Version.TryParse(p.Version, out var v) ? v : new Version(0, 0))
            .ThenBy(p => p.ContentId, StringComparer.Ordinal).ToList();
}

/// <summary>
/// PS3 packages (.pkg), done by lib-ps3-kit: unpacked to the folder they'd install to, which RPCS3 runs, or a game's
/// put on an install disc (.iso), which RPCS3 installs from. Files under a license stay locked until RPCS3 has the
/// .rap, so any that's beside the package is copied along.
/// </summary>
public static class Ps3PackageJobs
{
    public static JobOutcome Convert(JobContext c, string source, TargetKind kind)
    {
        if (Ps3PackageFacts.Of(source) is not { } facts) return JobOutcome.Failed("it isn't a PS3 package NoIntrovert can read (or it's incomplete)");
        var outcome = Make(c, [facts], kind, OutputPaths.FolderFor(c.Settings, source));
        if (outcome.Status == JobStatus.Succeeded && c.Settings.Output.ReplacesOriginals)
        {
            c.Report.SetStage("Removing the original");
            FileRemover.Remove([source], c.Settings.Output.UseRecycleBin, c.Log);
        }
        return outcome;
    }

    /// <summary>
    /// The packages made into folders (those that install to one folder share it, updates over the game) or into one
    /// install disc. <paramref name="isoName"/> names the disc; without it, the game's title does.
    /// </summary>
    internal static JobOutcome Make(JobContext c, IReadOnlyList<Ps3PackageFacts> packages, TargetKind kind, string folder, string? isoName = null)
    {
        var s = c.Settings;
        var ordered = Ps3PackageFacts.InOrder(packages);
        var made = new List<string>();
        try
        {
            if (kind == TargetKind.Ps3PkgIso)
            {
                if (ordered[0].Kind != Ps3PkgKind.Game)
                    return JobOutcome.Skipped("there's no game in it, only updates or DLC: add those to their game's ISO instead");
                if (ordered.Skip(1).Any(p => p.Kind == Ps3PkgKind.Game)) return JobOutcome.Skipped("it holds several games; convert them one at a time");
                var output = OutputPaths.Available(Path.Combine(folder, (isoName ?? NameOf(ordered[0])) + ".iso"), s.Output.Overwrite);
                Started(c, ordered, output);
                var r = Ps3Converter.PkgToInstallIso(ordered.Select(p => p.Path).ToList(), output, Options(s), Ps3Jobs.ProgressFor(c, "Making the ISO"), c.Token);
                made.Add(Path.GetFileName(r.Output));
            }
            else
            {
                var groups = ordered.GroupBy(p => p.InstallDirectory, StringComparer.OrdinalIgnoreCase).ToList();
                for (var i = 0; i < groups.Count; i++)
                {
                    c.Token.ThrowIfCancellationRequested();
                    var group = groups[i].ToList();
                    // RPCS3 goes by the folder's name for a game started from it, so a game keeps its own ("NPUB30000").
                    var name = group[0].Kind == Ps3PkgKind.Game ? group[0].InstallDirectory : NameOf(group[^1]);
                    var output = OutputPaths.Available(Path.Combine(folder, name), s.Output.Overwrite, isFolder: true);
                    Started(c, group, output);
                    var sub = new Archives.ArchiveJobs.SubReport(c.Report, (double)i / groups.Count, 1.0 / groups.Count, "");
                    var r = Ps3Converter.PkgToFolder(group.Select(p => p.Path).ToList(), output, Options(s), Ps3Jobs.ProgressFor(c, "Unpacking", sub), c.Token);
                    made.Add(Path.GetFileName(r.Output));
                }
            }
        }
        catch (Ps3Exception ex) { return JobOutcome.Failed(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return JobOutcome.Failed(ex.Message);
        }
        var licenses = CopyLicenses(c, ordered, folder);
        var summary = made.Count == 1 ? made[0] : $"{made[0]} (+{made.Count - 1})";
        c.Log.Success($"{string.Join(", ", ordered.Select(p => Path.GetFileName(p.Path)))} → {string.Join(", ", made)}");
        return new JobOutcome(JobStatus.Succeeded, summary, Details: licenses);
    }

    private static Ps3Options Options(AppSettings s) => new() { Verify = true, Overwrite = s.Output.Overwrite };

    private static void Started(JobContext c, IReadOnlyList<Ps3PackageFacts> from, string output) =>
        c.Log.Info($"Converting {string.Join(" + ", from.Select(p => Path.GetFileName(p.Path)))} → {Path.GetFileName(output)}");

    /// <summary>"Title (BLUS12345)", with " [Update v01.05]" or " [DLC]" for those.</summary>
    internal static string NameOf(Ps3PackageFacts p) =>
        VitaGame.ZipName(p.Title, p.TitleId ?? p.InstallDirectory) + p.Kind switch
        {
            Ps3PkgKind.Update => $" [Update v{p.Version ?? "?"}]",
            Ps3PkgKind.Dlc => " [DLC]",
            _ => "",
        };

    /// <summary>
    /// Copies the packages' licenses next to the result, and says which weren't found. RPCS3 reads none from a disc or
    /// folder: they're imported with its File menu.
    /// </summary>
    internal static string? CopyLicenses(JobContext c, IEnumerable<Ps3PackageFacts> packages, string folder)
    {
        var (copied, missing) = (0, new List<string>());
        foreach (var p in packages.Where(p => p.NeedsLicense).DistinctBy(p => p.ContentId))
        {
            if (p.RapFile is not { } rap)
            {
                missing.Add(p.RapName);
                continue;
            }
            copied++;
            var to = Path.Combine(folder, p.RapName);
            try
            {
                if (!PathNames.Same(rap, to) && !File.Exists(to)) File.Copy(rap, to);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { c.Log.Warn($"  {p.RapName} couldn't be copied: {ex.Message}"); }
        }
        var notes = new List<string>();
        if (copied > 0) notes.Add($"RPCS3 needs {Words.Count(copied, "license")} (the .rap beside the result): import with File › Install Packages/Raps/Edats.");
        if (missing.Count > 0) notes.Add($"No license was found for: {string.Join(", ", missing)}. Without it, RPCS3 can't open that content.");
        foreach (var n in notes) c.Log.Warn("  " + n);
        return notes.Count == 0 ? null : string.Join("\n", notes);
    }
}
