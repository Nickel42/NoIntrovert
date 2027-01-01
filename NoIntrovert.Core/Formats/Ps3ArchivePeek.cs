using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using LibPs3Kit;
using SharpCompress.Archives;

namespace NoIntrovert.Core.Formats;

/// <summary>
/// Tells whether a zip or 7z holds a PS3 game: a disc's folder (PS3_GAME/PARAM.SFO), a disc image, or packages (.pkg,
/// often with their .rap licenses). Names settle most of it; a .pkg or .iso whose name says nothing has the start of
/// it unpacked and looked at, since PSP and PS Vita packages and other systems' discs share those extensions.
/// </summary>
internal static partial class Ps3ArchivePeek
{
    /// <summary>In a solid 7z, everything before a file is unpacked to reach it: no further than this.</summary>
    private const long MostToUnpack = 256L << 20;

    private static readonly ConcurrentDictionary<string, (long Size, long Ticks, IReadOnlyList<FormatInfo> Found)> Probed = new(PathNames.Comparer);

    /// <summary>What the names alone say.</summary>
    public static IEnumerable<FormatInfo> ByNames(IReadOnlyList<string> names)
    {
        var roots = DiscRoots(names);
        if (roots.Count > 0) yield return KnownFormats.Ps3Folder;
        var loose = names.Where(n => !roots.Any(r => n.StartsWith(r, StringComparison.OrdinalIgnoreCase))).ToList();
        // Beside a PS3 disc's folder or a .rap, any package is a PS3 one.
        if (loose.Any(IsPackage) && (roots.Count > 0 || loose.Any(n => HasExtension(n, ".rap")) || loose.Any(n => IsPackage(n) && Ps3Id().IsMatch(n))))
            yield return KnownFormats.Ps3Pkg;
    }

    /// <summary>What the first bytes of the archive's .pkg and .iso files say, where their names didn't.</summary>
    public static IReadOnlyList<FormatInfo> ByContent(string archive, IReadOnlyList<ArchiveMember> members)
    {
        if (Path.GetExtension(archive).ToLowerInvariant() is not (".zip" or ".7z")) return [];
        if (!members.Any(m => IsPackage(m.Name) || HasExtension(m.Name, ".iso"))) return [];
        try
        {
            var info = new FileInfo(archive);
            var (size, ticks) = (info.Length, info.LastWriteTimeUtc.Ticks);
            if (Probed.TryGetValue(archive, out var known) && known.Size == size && known.Ticks == ticks) return known.Found;
            var found = Probe(archive);
            Probed[archive] = (size, ticks, found);
            return found;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            return []; // damaged, locked with a password, or a method SharpCompress can't read: the names are all there is
        }
    }

    private static List<FormatInfo> Probe(string archive)
    {
        var found = new List<FormatInfo>();
        using var opened = ArchiveFactory.OpenArchive(archive);
        long before = 0;
        // The first of each kind is enough: an archive is one game's.
        var (pkg, iso) = (false, false);
        foreach (var e in opened.Entries.Where(e => !e.IsDirectory && e.Key is not null))
        {
            var reach = opened.IsSolid ? before : 0;
            before += e.Size;
            if (reach > MostToUnpack || e.IsEncrypted) continue;
            if (!pkg && IsPackage(e.Key!))
            {
                pkg = true;
                if (Ps3Pkg.IsPs3Package(Start(e, Ps3Pkg.ProbeSize))) found.Add(KnownFormats.Ps3Pkg);
            }
            else if (!iso && HasExtension(e.Key!, ".iso"))
            {
                iso = true;
                var start = Start(e, 2048 + 12);
                if (start.Length == 2048 + 12 && start.AsSpan(2048).SequenceEqual("PlayStation3"u8)) found.Add(KnownFormats.Ps3Disc);
            }
            if (pkg && iso) break;
        }
        return found;
    }

    private static byte[] Start(IArchiveEntry entry, int length)
    {
        using var s = entry.OpenEntryStream();
        var data = new byte[length];
        return data[..s.ReadAtLeast(data, length, throwOnEndOfStream: false)];
    }

    /// <summary>The folders in the archive that are a disc's, as prefixes ("" when it's the archive's own root).</summary>
    private static List<string> DiscRoots(IReadOnlyList<string> names)
    {
        var roots = new List<string>();
        foreach (var n in names)
            foreach (var mark in (string[])["PS3_GAME/PARAM.SFO", "PS3_DISC.SFB"])
                if (n.EndsWith(mark, StringComparison.OrdinalIgnoreCase) && n[..^mark.Length] is var root && (root.Length == 0 || root[^1] == '/')
                    && !roots.Contains(root, StringComparer.OrdinalIgnoreCase)) roots.Add(root);
        return roots;
    }

    private static bool IsPackage(string name) => HasExtension(name, ".pkg");
    private static bool HasExtension(string name, string ext) => name.EndsWith(ext, StringComparison.OrdinalIgnoreCase);

    /// <summary>A PS3 title ID in a name: a disc's (BLUS30443, BCES00001) or a PSN one (NPUB30000, NPEA00001).</summary>
    [GeneratedRegex(@"(?<![A-Z])(?:B[CL][A-Z]{2}|NP[A-Z][AB])\d{5}(?!\d)", RegexOptions.IgnoreCase)]
    private static partial Regex Ps3Id();
}
