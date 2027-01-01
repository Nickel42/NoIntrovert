using System.IO.Compression;
using LibPs3Kit;
using LibPs3Kit.Tests;
using NoIntrovert.Core;
using NoIntrovert.Core.Archives;
using NoIntrovert.Core.Formats;
using NoIntrovert.Core.Jobs;
using NoIntrovert.Core.Ps3;
using NoIntrovert.Services;
using NoIntrovert.ViewModels;

namespace NoIntrovert.Tests;

/// <summary>
/// PS3 packages, archives and add-ons: synthetic .pkg files (a PSN game, updates, DLC) unpacked or put on an install
/// disc; PS3 games found in zip and 7z files, as folders, images and packages; updates, DLC and mods put into a disc's ISO.
/// </summary>
internal static class Ps3PackageTests
{
    private const string GameId = "UP0001-NPUB30000_00-TESTGAME00000000", DiscId = "UP0001-BLUS12345_00-";
    private static readonly byte[] Eboot = [.. "SCE\0"u8, .. TestPkg.Bytes(5000, 1)];

    private static byte[] Game(uint drm = 3) => TestPkg.Build(GameId,
    [
        ("PARAM.SFO", TestPkg.Sfo(("APP_VER", "01.00"), ("CATEGORY", "HG"), ("TITLE", "Test: PSN Game"), ("TITLE_ID", "NPUB30000"))),
        ("USRDIR", null), ("USRDIR/EBOOT.BIN", Eboot),
    ], drm: drm, contentType: 5);

    private static byte[] Update(string id, string version, int seed) => TestPkg.Build(id,
        [("PARAM.SFO", TestPkg.Sfo(("APP_VER", version), ("CATEGORY", "GD"), ("TITLE", "Test Game"), ("TITLE_ID", id[7..16]))), ("USRDIR", null), ("USRDIR/patch.bin", TestPkg.Bytes(700, seed))], flags: 0x10);

    private static byte[] Dlc(string name, string titleId = "BLUS12345", uint drm = 2) =>
        TestPkg.Build($"UP0001-{titleId}_00-{name.PadRight(16, '0')}", [("USRDIR", null), ("USRDIR/dlc.edat", TestPkg.Bytes(900, 5))], drm: drm, installDir: titleId);

    /// <param name="plain">A decrypted disc image (BLUS12345), and <paramref name="encrypted"/> the same one encrypted with <paramref name="keyHex"/>.</param>
    public static void Run(Action<string, Func<string?>> test, Func<string, string> dir, ILog log,
        Func<JobWork, Action<AppSettings>?, JobOutcome> runJob, byte[] plain, byte[] encrypted, string keyHex)
    {
        static string Put(string folder, string name, byte[] data)
        {
            var path = Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, data);
            return path;
        }
        static string Listing(string folder) => string.Join(", ", Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        JobOutcome RunDefault(string path, Action<AppSettings>? settings = null, TargetKind? kind = null)
        {
            var set = FormatRegistry.Default.Identify(path)!;
            var s = new AppSettings();
            settings?.Invoke(s);
            var plan = ConvertPlanner.Plan([new PlanInput(path, kind ?? ConvertTargets.For(set, s).Default.Kind, 1)], s, log);
            return plan.Jobs.Count == 0 ? JobOutcome.Skipped("left as is") : runJob(plan.Jobs[0].Work, settings);
        }
        // An archive (zip, or 7z: solid, as 7-Zip makes them) of these files.
        string Pack(string folder, string archive, params (string Name, byte[] Data)[] files)
        {
            var staging = Path.Combine(dir("ps3-staging"), Guid.NewGuid().ToString("N"));
            foreach (var (name, data) in files) Put(staging, name, data);
            var path = Path.Combine(folder, archive);
            if (archive.EndsWith(".zip")) ZipFile.CreateFromDirectory(staging, path);
            else
            {
                var r = runJob(c => ArchiveJobs.CompressOne(c, Directory.EnumerateFileSystemEntries(staging).ToList(), Path.GetFileNameWithoutExtension(archive), folder),
                    s => { s.Archives.Format = ArchiveFormat.SevenZip; s.Archives.Solid = true; });
                if (!File.Exists(path)) throw new InvalidOperationException($"packing {archive}: {r.Summary}");
            }
            return path;
        }
        (string Name, byte[] Data)[] DiscFiles(string prefix)
        {
            var image = Put(dir("ps3-src"), $"{Guid.NewGuid():N}.iso", plain);
            var jb = Ps3Converter.ToJbFolder(image, image + ".jb", null).Output;
            return Directory.EnumerateFiles(jb, "*", SearchOption.AllDirectories)
                .Select(f => (prefix + Path.GetRelativePath(jb, f).Replace('\\', '/'), File.ReadAllBytes(f))).ToArray();
        }

        test("PS3 .pkg: a game becomes its folder (or an install disc); an update or DLC is left for its game's ISO", () =>
        {
            var d = dir("ps3pkg-plan/Downloads"); // the folder's name says nothing: the package does
            var game = ConvertTargets.For(FormatRegistry.Default.Identify(Put(d, "game.pkg", Game()))!, new AppSettings());
            if (game.Plan.System != "playstation-3" || game.Plan.Text != "Convert → game folder (unpacked)") return $"game: {game.Plan.System}, {game.Plan.Text}";
            if (!game.Choices.SequenceEqual([TargetChoice.Ps3PkgFolder, TargetChoice.Ps3PkgIso, TargetChoice.Leave])) return string.Join(", ", game.Choices);
            var update = ConvertTargets.For(FormatRegistry.Default.Identify(Put(d, "update.pkg", Update(DiscId + "UPDATE0000000000", "01.05", 1)))!, new AppSettings());
            if (update.Plan.Text != "Left as is (an update for BLUS12345; add it to its game's ISO)" || !update.Choices.Contains(TargetChoice.Ps3PkgFolder)) return $"update: {update.Plan.Text}";
            var s = new AppSettings();
            s.TargetFormats.Overrides.Add(new TargetOverride("playstation-3", null, "folder"));
            if (ConvertTargets.For(FormatRegistry.Default.Identify(Path.Combine(d, "game.pkg"))!, s).Default != TargetChoice.Ps3PkgFolder) return "the folder setting isn't followed";
            var psp = Game();
            psp[7] = 2;
            return FormatRegistry.Default.Identify(Put(d, "psp.pkg", psp))?.Format == KnownFormats.Ps3Pkg ? "a PSP package was taken for a PS3 one" : null;
        });

        test("PS3 .pkg: a game is unpacked to a folder named as it installs, its license copied, then seen as finished", () =>
        {
            var d = dir("ps3pkg-folder");
            var pkg = Put(d, "in/game.pkg", Game(drm: 2));
            Put(d, "in/" + GameId + ".rap", new byte[16]);
            var outDir = Path.Combine(d, "out");
            var r = RunDefault(pkg, s => s.Output.Folder = outDir);
            if (r.Status != JobStatus.Succeeded) return $"{r.Status}: {r.Summary}";
            if (Listing(outDir) != $"NPUB30000, {GameId}.rap") return Listing(outDir);
            if (!File.ReadAllBytes(Path.Combine(outDir, "NPUB30000", "USRDIR", "EBOOT.BIN")).AsSpan().SequenceEqual(Eboot)) return "EBOOT.BIN differs";
            var again = FormatRegistry.Default.Scan(outDir, true).Where(f => f.Format != KnownFormats.Ps3Installed).ToList();
            if (again.Count > 0) return $"a rescan also finds {string.Join(", ", again.Select(f => f.Primary))}";
            var o = ConvertTargets.For(FormatRegistry.Default.Identify(Path.Combine(outDir, "NPUB30000"))!, new AppSettings());
            return o.Plan.Status == TargetStatus.Optimal ? null : o.Plan.Text;
        });

        test("PS3 .pkg: a game goes on an install disc; an update can't; Replace removes the .pkg only when it worked", () =>
        {
            var d = dir("ps3pkg-iso");
            var pkg = Put(d, "game.pkg", Game());
            void Replace(AppSettings s) { s.Output.SaveTo = SaveTo.ReplaceOriginals; s.Output.UseRecycleBin = false; }
            var r = RunDefault(pkg, Replace, TargetKind.Ps3PkgIso);
            if (r.Status != JobStatus.Succeeded || Listing(d) != "Test PSN Game (NPUB30000).iso") return $"{r.Status}: {r.Summary}; {Listing(d)}";
            using (var disc = Ps3Disc.Open(Path.Combine(d, "Test PSN Game (NPUB30000).iso")))
                if (disc.FileSystem.Find("PS3_GAME/PKGDIR/PKG01/INSTALL.PKG")?.Size != Game().Length) return "the package isn't on the disc";
            var update = Put(d, "update.pkg", Update(DiscId + "UPDATE0000000000", "01.05", 1));
            r = RunDefault(update, Replace, TargetKind.Ps3PkgIso);
            if (r.Status != JobStatus.Skipped || !File.Exists(update)) return $"update: {r.Status}: {r.Summary}";
            var cut = Put(d, "cut.pkg", Game()[..3000]);
            r = RunDefault(cut, Replace, TargetKind.Ps3PkgFolder);
            return r.Status == JobStatus.Failed && File.Exists(cut) ? null : $"a cut-off package: {r.Status}: {r.Summary}";
        });

        foreach (var ext in new[] { ".zip", ".7z" })
        {
            test($"PS3 in a {ext}: found as a disc's folder, an image, or packages, by names or by their first bytes", () =>
            {
                var d = dir("ps3arc" + ext[1..] + "/Downloads");
                string? Check(string name, FormatInfo expected, string text, params (string, byte[])[] files)
                {
                    var set = FormatRegistry.Default.Identify(Pack(d, name + ext, files))!;
                    if (!set.Holds([expected])) return $"{name}: holds {string.Join(", ", set.Inside?.Select(f => f.Id) ?? ["(unread)"])}";
                    var plan = ConvertTargets.For(set, new AppSettings()).Plan;
                    return plan.System == "playstation-3" && plan.Text == text ? null : $"{name}: {plan.System}, {plan.Text}";
                }
                return Check("folder", KnownFormats.Ps3Folder, "Convert → decrypted ISO (unpacked)", DiscFiles("My Game/"))
                    ?? Check("root", KnownFormats.Ps3Folder, "Convert → decrypted ISO (unpacked)", DiscFiles(""))
                    ?? Check("image", KnownFormats.Ps3Disc, "Convert → decrypted ISO (unpacked)", ("a readme.txt", [1]), ("game.iso", plain))
                    ?? Check("rap", KnownFormats.Ps3Pkg, "Convert → game folder (from its .pkg)", ("game.pkg", Game()), ("x.rap", new byte[16]))
                    ?? Check("bare", KnownFormats.Ps3Pkg, "Convert → game folder (from its .pkg)", ("a.txt", TestPkg.Bytes(9000, 3)), ("game.pkg", Game()));
            });

            test($"PS3 in a {ext}: what only shares the extension isn't taken for a PS3 game", () =>
            {
                var d = dir("ps3arc-not" + ext[1..]);
                var vita = Game();
                vita[7] = 2;
                var set = FormatRegistry.Default.Identify(Pack(d, "other" + ext, ("game.pkg", vita), ("disc.iso", new byte[40000])))!;
                return set.Holds(KnownFormats.Ps3Contents) || SystemDetector.SystemOf(set) == "playstation-3" ? "taken for a PS3 game" : null;
            });

            test($"PS3 in a {ext}: a disc becomes a decrypted ISO under the archive's name, with the .dkey inside or beside it", () =>
            {
                var d = dir("ps3arc-disc" + ext[1..]);
                Pack(d, "Inside (USA)" + ext, ("dump.iso", encrypted), ("dump.dkey", System.Text.Encoding.ASCII.GetBytes(keyHex)));
                Pack(d, "Beside (USA)" + ext, ("dump.iso", encrypted));
                File.WriteAllText(Path.Combine(d, "Beside (USA).dkey"), keyHex);
                Pack(d, "Plain (USA)" + ext, ("dump.iso", plain));
                Pack(d, "Folder (USA)" + ext, DiscFiles("whatever/"));
                Pack(d, "No key (USA)" + ext, ("dump.iso", encrypted));
                foreach (var name in new[] { "Inside", "Beside", "Plain", "Folder" })
                {
                    var r = RunDefault(Path.Combine(d, $"{name} (USA){ext}"), s => { s.Output.SaveTo = SaveTo.ReplaceOriginals; s.Output.UseRecycleBin = false; });
                    if (r.Status != JobStatus.Succeeded) return $"{name}: {r.Status}: {r.Summary}";
                    var made = Path.Combine(d, $"{name} (USA).iso");
                    if (!File.Exists(made)) return $"{name}: {Listing(d)}";
                    if (name != "Folder" && !File.ReadAllBytes(made).AsSpan().SequenceEqual(plain)) return $"{name}: not the plain image";
                    if (File.Exists(Path.Combine(d, $"{name} (USA){ext}"))) return $"{name}: the archive wasn't removed";
                }
                var none = RunDefault(Path.Combine(d, "No key (USA)" + ext), s => { s.Output.SaveTo = SaveTo.ReplaceOriginals; s.Output.UseRecycleBin = false; });
                if (none.Status != JobStatus.Failed || !none.Summary.Contains(".dkey") || !File.Exists(Path.Combine(d, "No key (USA)" + ext))) return $"no key: {none.Status}: {none.Summary}";
                var jb = RunDefault(Pack(d, "Kept (USA)" + ext, DiscFiles("")), kind: TargetKind.Ps3Folder);
                return jb.Status == JobStatus.Succeeded && File.Exists(Path.Combine(d, "Kept (USA)", "PS3_GAME", "PARAM.SFO")) ? null : $"to a folder: {jb.Status}: {jb.Summary}; {Listing(d)}";
            });

            test($"PS3 in a {ext}: a game's .pkg, its update and .rap become one folder, or one install disc", () =>
            {
                var d = dir("ps3arc-pkg" + ext[1..]);
                var archive = Pack(d, "My PSN Game" + ext, ("b.pkg", Game(drm: 2)), ("a.pkg", Update(GameId, "01.02", 7)), (GameId + ".rap", new byte[16]));
                var r = RunDefault(archive);
                if (r.Status != JobStatus.Succeeded) return $"{r.Status}: {r.Summary}";
                if (Listing(d) != string.Join(", ", new[] { "My PSN Game" + ext, "NPUB30000", GameId + ".rap" }.Order(StringComparer.Ordinal))) return Listing(d);
                if (!File.Exists(Path.Combine(d, "NPUB30000", "USRDIR", "patch.bin")) || !File.Exists(Path.Combine(d, "NPUB30000", "USRDIR", "EBOOT.BIN"))) return "the game or its update is missing";
                r = RunDefault(archive, kind: TargetKind.Ps3PkgIso);
                if (r.Status != JobStatus.Succeeded) return $"install disc: {r.Status}: {r.Summary}";
                using var disc = Ps3Disc.Open(Path.Combine(d, "My PSN Game.iso"));
                return disc.FileSystem.Find("PS3_GAME/PKGDIR/PKG01/INSTALL.PKG")?.Size == Game(drm: 2).Length && disc.FileSystem.Find("PS3_GAME/PKGDIR/PKG02/INSTALL.PKG") is not null
                    ? null : "the install disc doesn't hold the game, then its update";
            });

            test($"PS3 in a {ext}: a disc with packages keeps the archive, or becomes one ISO with them in it", () =>
            {
                var d = dir("ps3arc-both" + ext[1..]);
                var archive = Pack(d, "Both (USA)" + ext, [.. DiscFiles("game/"), ("extras/dlc.pkg", Dlc("DLC1")), ("extras/update.pkg", Update(DiscId + "UPDATE0000000000", "01.05", 1))]);
                var o = ConvertTargets.For(FormatRegistry.Default.Identify(archive)!, new AppSettings());
                if (!o.Choices.Contains(TargetChoice.Ps3FullIso)) return $"offers {string.Join(", ", o.Choices)}";
                var r = RunDefault(archive, s => { s.Output.SaveTo = SaveTo.ReplaceOriginals; s.Output.UseRecycleBin = false; });
                if (r.Status != JobStatus.Succeeded || !File.Exists(archive)) return $"{r.Status}: {r.Summary}; {Listing(d)}";
                r = RunDefault(archive, kind: TargetKind.Ps3FullIso);
                if (r.Status != JobStatus.Succeeded) return $"in one ISO: {r.Status}: {r.Summary}";
                var on = Ps3Converter.PackagesOn(Path.Combine(d, "Both (USA) [v01.05] [1 DLC].iso"));
                return on.Select(p => p.Kind).SequenceEqual([Ps3PkgKind.Update, Ps3PkgKind.Dlc]) ? null : $"holds {on.Count} packages";
            });
        }

        // A disc with its updates and DLC beside it, one of them for another game.
        var addDir = dir("ps3-addons");
        var iso = Put(addDir, "Game (USA).iso", plain);
        Put(addDir, "Updates/u10.pkg", Update(DiscId + "UPDATE0000000000", "01.10", 2));
        Put(addDir, "Updates/u02.pkg", Update(DiscId + "UPDATE0000000000", "01.02", 1));
        Put(addDir, "Updates/copy of u02.pkg", Update(DiscId + "UPDATE0000000000", "01.02", 1));
        var dlc = Put(addDir, "dlc.pkg", Dlc("DLC1"));
        Put(addDir, DiscId + "DLC1000000000000.rap", new byte[16]);
        var foreign = Put(addDir, "foreign.pkg", Dlc("DLC2", "BLES99999", drm: 3));

        test("PS3 add-ons: with none chosen, the game's own updates (oldest first) and DLC go in; the disc always stays", () =>
        {
            var o = ConvertTargets.For(FormatRegistry.Default.Identify(iso)!, new AppSettings());
            if (!o.Choices.Contains(TargetChoice.Ps3FullIso)) return $"offers {string.Join(", ", o.Choices)}";
            var r = RunDefault(iso, s => { s.Output.SaveTo = SaveTo.ReplaceOriginals; s.Output.UseRecycleBin = false; }, TargetKind.Ps3FullIso);
            if (r.Status != JobStatus.Succeeded) return $"{r.Status}: {r.Summary}";
            if (!File.Exists(iso)) return "the disc was removed";
            var made = Path.Combine(addDir, "Game (USA) [v01.10] [1 DLC].iso");
            if (!File.Exists(made)) return Listing(addDir);
            var on = Ps3Converter.PackagesOn(made).Select(p => p.Kind == Ps3PkgKind.Update ? p.Version : p.Kind.ToString());
            if (string.Join(", ", on) != "01.02, 01.10, Dlc") return string.Join(", ", on);
            if (r.Details?.Contains("＄locks/BLUS12345_v") != true || !r.Details.Contains(".rap")) return $"notes: {r.Details}";
            var again = runJob(c => Ps3AddOnJobs.Build(c, made, null), null);
            return again.Status == JobStatus.Skipped ? null : $"adding them again: {again.Status}: {again.Summary}";
        });

        test("PS3 add-ons: an encrypted disc with a mod; damaged packages and missing folders make nothing", () =>
        {
            var d = dir("ps3-addons-mod");
            var source = Put(d, "Game (USA).iso", encrypted);
            File.WriteAllText(Path.Combine(d, "Game (USA).dkey"), keyHex);
            Put(d, "Mod/eboot.bin", Eboot);
            var r = runJob(c => Ps3AddOnJobs.Build(c, source, new([], [Path.Combine(d, "Mod")])), null);
            if (r.Status != JobStatus.Succeeded || r.Details?.Contains("1 file replaced") != true) return $"{r.Status}: {r.Summary}; {r.Details}";
            var back = Ps3Converter.ToJbFolder(Path.Combine(d, "Game (USA) [Mod].iso"), Path.Combine(d, "back"), null).Output;
            if (!File.ReadAllBytes(Path.Combine(back, "PS3_GAME", "USRDIR", "EBOOT.BIN")).AsSpan().SequenceEqual(Eboot)) return "the mod's file isn't in the ISO";
            var before = Listing(d);
            var bad = runJob(c => Ps3AddOnJobs.Build(c, source, new([Put(dir("ps3-bad"), "bad.pkg", Dlc("DLC1")[..500])], [])), null);
            var gone = runJob(c => Ps3AddOnJobs.Build(c, source, new([], [Path.Combine(d, "gone")])), null);
            var game = runJob(c => Ps3AddOnJobs.Build(c, source, new([Put(dir("ps3-bad"), "game.pkg", Game())], [])), null);
            if (bad.Status != JobStatus.Failed || gone.Status != JobStatus.Failed || game.Status != JobStatus.Failed) return $"{bad.Summary}; {gone.Summary}; {game.Summary}";
            return Listing(d) == before ? null : Listing(d);
        });

        test("PS3 picker: lists what's beside the disc, warns about another game's DLC, and gives back what's ticked", () =>
        {
            var vm = new Ps3AddOnsViewModel(iso, new AppSettings(), new NoDialogs(), null);
            vm.LoadAsync().GetAwaiter().GetResult();
            string Rows() => string.Join(", ", vm.Rows.Select(r => (r.IsChecked ? "+" : "-") + r.Kind));
            if (Rows() != "+Update 01.02, +Update 01.10, +DLC") return Rows();
            if (!vm.LockNote.Contains("＄locks/BLUS12345_v") || !vm.ShowsLicenseNote || !vm.CanAccept) return $"{vm.LockNote}; {vm.ShowsLicenseNote}; {vm.CanAccept}";
            vm.AddFilesAsync([foreign, Path.Combine(addDir, "Game (USA).iso")]).GetAwaiter().GetResult();
            if (!vm.Problem.Contains("Game (USA).iso")) return $"problem: {vm.Problem}";
            if (vm.Rows.Single(r => r.Path == foreign) is not { IsChecked: true, HasWarning: true }) return "the other game's DLC has no warning";
            var mod = dir("ps3-addons-picked/Mod");
            vm.AddModFolder(mod);
            vm.Rows[0].IsChecked = false;
            vm.Rows.Single(r => r.Path == foreign).IsChecked = false;
            if (!vm.Summary.StartsWith("1 update, 1 DLC, 1 mod")) return vm.Summary;
            vm.AcceptCommand.Execute(null);
            if (vm.Result is not { Packages.Count: 2, Mods.Count: 1 } chosen || chosen.Packages[1] != dlc) return $"gave {string.Join(", ", vm.Result?.Packages ?? [])}";
            // Opened again: the same choice, with what was unticked still unticked.
            var second = new Ps3AddOnsViewModel(iso, new AppSettings(), new NoDialogs(), chosen);
            second.LoadAsync().GetAwaiter().GetResult();
            var again = string.Join(", ", second.Rows.Select(r => (r.IsChecked ? "+" : "-") + r.Kind));
            if (again != "-Update 01.02, +Update 01.10, +DLC, +Mod") return $"again: {again}";
            foreach (var r in second.Rows) r.IsChecked = false;
            return second.CanAccept ? "it can be accepted with nothing ticked" : null;
        });
    }

    private sealed class NoDialogs : IDialogs
    {
        public Task<IReadOnlyList<string>> PickFilesAsync(string title, string filterName, IReadOnlyList<string> patterns) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> PickFileAsync(string title, string filterName, IReadOnlyList<string> patterns) => Task.FromResult<string?>(null);
        public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);
        public Task<string?> SaveFileAsync(string title, string suggestedName, string filterName, string pattern) => Task.FromResult<string?>(null);
        public Task SetClipboardAsync(string text) => Task.CompletedTask;
        public Task OpenFolderAsync(string folder) => Task.CompletedTask;
    }
}
