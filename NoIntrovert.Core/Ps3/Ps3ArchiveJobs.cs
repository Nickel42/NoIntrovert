using LibPs3Kit;
using NoIntrovert.Core.Archives;
using NoIntrovert.Core.Formats;
using NoIntrovert.Core.Jobs;

namespace NoIntrovert.Core.Ps3;

/// <summary>
/// A PS3 game in a zip or 7z: unpacked into the temp folder, then converted like one outside it (a disc image or JB
/// folder through <see cref="Ps3Jobs"/>, packages through <see cref="Ps3PackageJobs"/>), under the archive's name.
/// </summary>
public static class Ps3ArchiveJobs
{
    public static JobOutcome Convert(JobContext c, string archive, TargetKind kind)
    {
        var s = c.Settings;
        var folder = OutputPaths.FolderFor(s, archive);
        var name = Path.GetFileNameWithoutExtension(archive);
        if (name.EndsWith(".tar", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        Directory.CreateDirectory(s.Performance.EffectiveTempFolder);
        using var work = new WorkDirectory(s.Performance.EffectiveTempFolder);
        var unpacked = Path.Combine(work.Path, "x");
        try
        {
            c.Report.SetStage("Unpacking");
            ArchiveExtractor.Extract(archive, unpacked, new InlineProgress<double>(p => c.Report.SetProgress(p * 0.4)), c.Token, s.Performance.EffectiveThreadsPerJob);
        }
        catch (Exception ex) when (ex is ArchiveException or IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            return JobOutcome.Failed(ex.Message);
        }

        // The results are the archive's, not the temp files': nothing in the temp folder is an original to replace.
        var inner = s.Clone();
        if (inner.Output.ReplacesOriginals) inner.Output.SaveTo = SaveTo.NextToOriginals;
        var sub = new JobContext(c.ChdmanSource, inner, c.Log, new ArchiveJobs.SubReport(c.Report, 0.4, 0.6, ""), c.Token, c.RvzSource);

        var discs = Discs(unpacked);
        var packages = Packages(unpacked, discs);
        JobOutcome outcome;
        var whole = true; // everything of the game in the archive went into the result
        try
        {
            if (discs.Count > 1) return JobOutcome.Skipped("it holds several PS3 discs; unpack it first");
            if (discs.Count == 1)
            {
                if (kind is TargetKind.Ps3PkgFolder) kind = TargetKind.Ps3Folder;
                if (kind is TargetKind.Ps3PkgIso) kind = TargetKind.Ps3Iso;
                var disc = Named(discs[0], work.Path, name, KeyFor(discs[0], archive, unpacked, s));
                if (kind == TargetKind.Ps3FullIso)
                    return Ps3AddOnJobs.Build(sub, disc, new(packages.Where(p => p.Kind != Ps3PkgKind.Game).Select(p => p.Path).ToList(), []), folder);
                outcome = AlreadyMade(disc, kind) ? Take(sub, disc, folder) : Ps3Jobs.Convert(sub, disc, kind, folder);
                if (packages.Count > 0)
                {
                    whole = false;
                    c.Log.Warn($"  {Path.GetFileName(archive)} also holds {Words.Count(packages.Count, "package")} ({Ps3AddOnJobs.Describe(packages, 0)}), left in it: choose \"ISO with updates & DLC\" to have them in the ISO");
                }
            }
            else if (packages.Count > 0)
            {
                if (kind == TargetKind.Ps3FullIso) return JobOutcome.Skipped("it holds no disc to add to");
                outcome = Ps3PackageJobs.Make(sub, packages, kind is TargetKind.Ps3PkgIso or TargetKind.Ps3Iso ? TargetKind.Ps3PkgIso : TargetKind.Ps3PkgFolder, folder, name);
            }
            else return JobOutcome.Skipped("no PS3 game was found in it");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return JobOutcome.Failed(ex.Message); }

        if (outcome.Status == JobStatus.Succeeded && s.Output.ReplacesOriginals)
        {
            if (whole)
            {
                c.Report.SetStage("Removing the original");
                FileRemover.Remove([archive], s.Output.UseRecycleBin, c.Log);
            }
            else c.Log.Info($"  {Path.GetFileName(archive)} stays, for the packages in it");
        }
        return outcome;
    }

    /// <summary>The disc folders and images under <paramref name="root"/>; what's inside a disc's folder is its own.</summary>
    private static List<string> Discs(string root)
    {
        if (Ps3Handler.IsGameFolder(root)) return [root];
        var found = Directory.EnumerateFiles(root).Where(f => Path.GetExtension(f).Equals(".iso", StringComparison.OrdinalIgnoreCase) && Ps3Jobs.StateOf(f) is not null).ToList();
        foreach (var d in Directory.EnumerateDirectories(root)) found.AddRange(Discs(d));
        return found;
    }

    private static List<Ps3PackageFacts> Packages(string root, List<string> discs)
    {
        var found = new List<Ps3PackageFacts>();
        foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            if (Path.GetExtension(f).Equals(".pkg", StringComparison.OrdinalIgnoreCase)
                && !discs.Any(d => f.StartsWith(d + Path.DirectorySeparatorChar, PathNames.Comparison))
                && Ps3PackageFacts.Of(f) is { } p && !found.Any(p.SameAs)) found.Add(p);
        return found;
    }

    /// <summary>An image's .dkey: by the image's name, by the archive's, or the only one in the archive.</summary>
    private static string? KeyFor(string disc, string archive, string unpacked, AppSettings s)
    {
        if (Directory.Exists(disc)) return null;
        if ((Ps3Jobs.KeyFileFor(disc, s) ?? Ps3Jobs.KeyFileFor(archive, s)) is { } found) return found;
        var keys = Directory.EnumerateFiles(unpacked, "*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f).Equals(".dkey", StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        return keys.Count == 1 ? keys[0] : null;
    }

    /// <summary>The disc moved up in the temp folder under the archive's name, which its result takes, with its key beside it.</summary>
    private static string Named(string disc, string work, string name, string? key)
    {
        var to = Path.Combine(Directory.CreateDirectory(Path.Combine(work, "disc")).FullName, Directory.Exists(disc) ? name : name + ".iso");
        if (Directory.Exists(disc)) Directory.Move(disc, to);
        else File.Move(disc, to);
        if (key is not null) File.Copy(key, Path.Combine(work, "disc", name + ".dkey"));
        return to;
    }

    private static bool AlreadyMade(string disc, TargetKind kind) =>
        kind == TargetKind.Ps3Folder ? Directory.Exists(disc)
        : File.Exists(disc) && Ps3Jobs.StateOf(disc) is EncryptionState.Decrypted or EncryptionState.NoEncryptedRegions;

    /// <summary>A disc that only had to be unpacked, moved from the temp folder to where it goes.</summary>
    private static JobOutcome Take(JobContext c, string disc, string folder)
    {
        var isFolder = Directory.Exists(disc);
        var output = OutputPaths.Available(Path.Combine(folder, Path.GetFileName(disc)), c.Settings.Output.Overwrite, isFolder);
        c.Report.SetStage("Moving into place");
        if (!isFolder)
        {
            if (SameDrive(disc, output)) File.Move(disc, output, overwrite: true);
            else
            {
                long size = Math.Max(1, new FileInfo(disc).Length), done = 0;
                FileCopy.Copy(disc, output, c.Token, n => c.Report.SetProgress((double)(done += n) / size));
            }
        }
        else
        {
            var partial = output + ".partial";
            if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
            try
            {
                if (SameDrive(disc, output)) Directory.Move(disc, partial);
                else CopyFolder(c, disc, partial);
                if (Directory.Exists(output)) Directory.Delete(output, recursive: true);
                Directory.Move(partial, output);
            }
            catch
            {
                try { if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                throw;
            }
        }
        c.Log.Success($"Unpacked {Path.GetFileName(output)}");
        return new JobOutcome(JobStatus.Succeeded, Path.GetFileName(output));
    }

    private static void CopyFolder(JobContext c, string from, string to)
    {
        var files = Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).ToList();
        long size = Math.Max(1, files.Sum(f => new FileInfo(f).Length)), done = 0;
        Directory.CreateDirectory(to);
        foreach (var d in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
        foreach (var f in files) FileCopy.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f)), c.Token, n => c.Report.SetProgress((double)(done += n) / size));
    }

    private static bool SameDrive(string a, string b) =>
        string.Equals(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase) && OperatingSystem.IsWindows();
}
