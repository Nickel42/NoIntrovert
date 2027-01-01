# NoIntrovert

A desktop CHD and RVZ batch tool built with Avalonia, used as a test bench for
[lib-chd-kit](native/lib-chd-kit) and [lib-wii-gamecube-kit](native/lib-wii-gamecube-kit). Every CHD operation goes through the LibChdKit .NET
binding (`chdkit.dll`); `chdman.exe` is only run when you ask the Library tests
page to compare against it.

Workflow on every page: **pick files → choose a preset → choose where to save → run the batch.** Each action
has a recommended preset; its individual options appear only under Custom ([presets](docs/requirements/presets.md)).
The window's left rail lists Optimize, Convert, Verify and Organize, with Settings at the bottom
([information architecture](docs/information-architecture.md)). The four pages share the files loaded: add
them on any page and they're on the others too.

| Page | What it does |
|---|---|
| Optimize | Verify, Convert and Organize in one click. Each file is checked and looked up in the game databases first; then, game by game, it's converted to its best format, named as in the database and moved into its system's folder. The CHANGES column says what will happen to each file. A file the databases don't know is still converted, keeping its name. Save to: where they are or a new library, laid out for ES-DE, RomM, as they are, or with no subfolders |
| Convert | Each row has its own target and preset: disc images → CHD (GameCube/Wii discs → RVZ, or CHD if you choose), Wii U → .wua, CHD → cue/bin (one bin per track or a single bin), gdi, iso or raw img, RVZ/WIA/GCZ → iso, files and folders → .7z or .zip (Add folder as one archive…), zip ↔ 7z, and unpacking zip/7z. New files are verified (archives tested) |
| Verify | Checks each game for damage (CHDs against their stored SHA-1, 7z and zip by testing every file), then looks it up in the No-Intro and Redump databases: a good dump, a misnamed one (with the name it should have), or not in the database. The databases come from [libretro-database](https://github.com/libretro/libretro-database), only for the systems in your Library, checked for updates when the app starts ([requirement](docs/requirements/verify-match.md)) |
| Organize | For the files in the list, a dry run (the CHANGES column) of converting to the target formats, renaming to the No-Intro/Redump names, moving into ES-DE or RomM system folders (or keeping each game where it is, or all in one folder) and removing duplicates, from what Verify already found. A whole kind of step can be turned off; a run can be undone, conversions included, until its trash is emptied ([requirement](docs/requirements/cleanup-wizard.md)) |
| Library tests | Power-user mode only. Round trip (create → verify → extract → compare with the original data) and comparison with a chdman.exe (byte-for-byte output, timings); CSV export |
| Settings | One page of cards, saved as you change them: General, Output, Performance, Log, Default presets, Library and About, with Advanced below them |

The side panel on Convert describes the focused row: its system, the file, the formats for the system, the
row's preset and the emulators that can play the result ("Works with"). The emulator list comes from
[libretro-core-info](https://github.com/libretro/libretro-core-info) and [ES-DE](https://gitlab.com/es-de/emulationstation-de)
(both MIT), bundled with the app; Settings › Library › Check now downloads a newer copy
([ui-redesign](docs/requirements/ui-redesign.md)). For Wii U, 3DS and Switch files that need
your own keys, it also says which keys were found and lets you choose them; a row that fails for missing keys
has a Set up keys link to Settings › Keys.

### Save to

Where new files go is chosen in the run bar, next to the Convert button: **Next to the originals** (the
default), **Folder** (the last folder used, with Change…), or **Replace the originals ⚠**. Replace is the only
way the app removes originals, and each one goes only after its new file verifies (or its archive tests OK);
if that fails, the original stays and the row says why. It asks for confirmation the first time it's chosen.
Removed originals go to the Recycle Bin (or the Trash) unless that's turned off. Settings › Output sets the
run bar's starting choice and **Overwrite existing files**: when that's off, a name that's already taken gets
" (2)".

With **Folder**, **Layout** (beside it, and in Settings › Output) arranges what's saved there:

- **ES-DE** (the default): each system in its own folder with ES-DE's names, `roms/psx`, `roms/gc`,
  `roms/megadrive`…, the same layout Organize uses.
- **RomM**: each system in its own folder with RomM's platform names, `roms/psx`, `roms/ngc`, `roms/genesis`…
  (from RomM's list of supported platforms). MAME, FinalBurn Neo and NAOMI all go in RomM's `roms/arcade`.

  With either, a file whose system can't be told goes in the folder itself, and a folder already named `roms`
  isn't given another one.
- **Same folders**: the subfolders each original is in, below the folder it was added from (or below its
  Library folder). A file added on its own goes in the folder itself.
- **No subfolders**: everything in the folder itself.

### Progress, the queue and the log

The status bar at the bottom sums up every run: what's running and waiting, the time left and speed, the overall
progress, a red "2 failed" badge (click it to see just the failed rows) and the log's error and warning counts.
**Activity** at its right (or Ctrl+J) opens a drawer above it with two tabs: **Queue**, every job from every page,
and **Log**. It opens on the Log tab by itself when a run has errors (Settings › Log). Each session's log is also
written to a file (see "Build and run").

## Command line

Every download has **`noi`**, the command line, beside the app (`noi.exe` on Windows,
`NoIntrovert.app/Contents/MacOS/noi` on macOS, `noi` in the Linux folder). It does everything the app
does, on the same code, and shares its caches, game databases and Organize runs:

```
noi optimize D:\Roms                       Verify, convert, rename and file into roms/<system>/
noi convert D:\Roms -o E:\Library          Each file to its system's best format (CHD, RVZ, 7z, NSZ…)
noi verify D:\Roms --only damaged          Check for damage and look games up in No-Intro / Redump
noi organize D:\Roms -n --plan-out p.json  Show (and save) the plan; change nothing
noi runs undo last                         Undo the last Organize or Optimize run
```

`noi /?` (or `-h`, `--help`, `noi help <command>`) explains every command with examples. Presets come
first (`-p smallest`, `-p ps2=zso-opl`, `--to chd`); the Custom values are under `--help-all`. On a terminal
it shows live progress bars; piped or in CI it prints a line per file; `-q` prints only problems and a
summary, `-s` prints nothing (check the exit code), and `--json` / `--ndjson` are for scripts and front
ends. Windows-style options work too (`/q`, `/o:folder`). It starts from the recommended values rather than
the app's saved settings (`--use-settings` to use those), never removes an original unless `--replace`, and
asks before running an Organize plan (`--yes` to skip; a script without `--yes` gets the plan only). Exit
codes: 0 done, 1 some files failed, 2 wrong options, 3 damaged files found, 4 missing keys or databases,
5 a saved plan no longer matches, 130 cancelled. The full reference is
[docs/requirements/cli.md](docs/requirements/cli.md).

On macOS, to type `noi` anywhere: `sudo ln -s /Applications/NoIntrovert.app/Contents/MacOS/noi /usr/local/bin/noi`.

## Input formats

Read by lib-chd-kit directly: cue/bin (any number of bins), gdi, toc, nrg, iso, hard disk img.

Converted first, in the temp folder:

| Format | How |
|---|---|
| ECM (`.bin.ecm`, or a cue whose bins are `.ecm`) | Decoded, with the stored checksum verified |
| CSO / ZSO | Deflate / LZ4 blocks decoded to an ISO; a PSP or PS2 ISO can also be written as CSO (7-Zip's deflate) or ZSO (LZ4 HC) |
| ISZ (UltraISO) | zlib / bzip2 / raw / zero blocks decoded to an ISO or bin |
| PBP (PS1 EBOOT, single or multi-disc) | Each disc rebuilt as bin + cue; multi-disc sets give one CHD per disc |
| CloneCD `.ccd/.img/.sub` | Cue written that points at the `.img` (no copy) |
| Alcohol `.mds/.mdf` | DVDs used as-is; CDs get a cue, and subchannel data (2448-byte sectors) is stripped first |
| zip, 7z, tar, tar.gz | Unpacked, then every disc inside is converted |
| Split files `name.ext.001, .002, …` | Joined, then converted |
| Loose `.bin` with no cue | One-track cue written from the first sector's mode |

### GameCube and Wii

GameCube and Wii discs (iso and gcm, recognised by their disc header; gcz,
wia, rvz and tgc) go through lib-wii-gamecube-kit, which is Dolphin's own disc code
(the same as `DolphinTool convert`). By default they become **RVZ**, Dolphin's
format: Zstandard level 5 with 128 KiB blocks, as in Dolphin's convert dialog,
and adjustable on the Convert page. Wii partitions are stored decrypted, and
Nintendo's junk padding as seeds, so an RVZ is far smaller than the ISO and
still decodes to the exact original disc. Verifying an RVZ decodes it again
and compares its SHA-1 with the source. Choose CHD instead to store them as
DVD CHDs (a gcz/wia/rvz is decoded to ISO first).

WBFS and CISO images can't be converted: like Dolphin, lib-wii-gamecube-kit only
converts images whose container records the disc's exact size. NKit images
convert, but stay NKit.

ISOs in Auto mode are treated as DVDs when they hold a UDF file system, are
PSP UMD images, or are larger than an 80-minute CD; otherwise as CDs.

Known limits: password-protected or multi-part ISZ, encrypted (PSN) PBPs and
password-protected archives are refused with a message. Multi-session Alcohol
CDs are written as one session (as chdman does).

## Target formats

Each system has a recommended format and container: for example, cartridge ROMs
go in a single-file .7z; disc images become a bare CHD, RVZ or .wua; and arcade
romsets are left alone. [docs/target-formats.md](docs/target-formats.md) lists
the rules, the decisions and the target for every system. Overriding these per
system or file type in Settings → Target formats is planned; see
[docs/requirements/target-formats.md](docs/requirements/target-formats.md).

## Platforms and downloads

Releases have four zips and a tar.gz, built by `.github/workflows/release.yml`
when a `v*` tag is pushed:

| Download | For |
|---|---|
| `win-x64` | Windows 10/11, Intel or AMD (64-bit) |
| `win-arm64` | Windows 11 on ARM |
| `osx-arm64` | macOS 12+, Apple silicon |
| `osx-x64` | macOS 12+, Intel |
| `linux-x64` (tar.gz) | Linux x64 with glibc 2.35+ (Ubuntu 22.04, Debian 12, Fedora 36 or newer) |

Windows builds are one self-contained `NoIntrovert.exe`. macOS builds are a
self-contained `NoIntrovert.app`, signed ad hoc but not notarised: right-click
→ Open the first time. On macOS, removed originals go to the Trash. The Linux
build is a folder with the `NoIntrovert` executable and its `.so` libraries
beside it; removed originals go to the desktop's Trash (the freedesktop.org
one, `~/.local/share/Trash`, or the disk's own `.Trash-<uid>` for other drives).
It runs on X11 or XWayland and uses the libraries any desktop install has
(ICU, fontconfig, libX11, libICE, libSM); on a minimal system such as a fresh
WSL Ubuntu, install `libicu`, `libfontconfig1`, `libice6` and `libsm6` first.

The workflow builds lib-chd-kit, lib-wii-gamecube-kit and lib-7z-zip-kit from
source on each platform (and runs their tests on x64 Windows, macOS and Linux,
plus the app's own quick self-test on Linux). Each library comes from its own
repository, checked out as a submodule.

## Archive engine

Convert's 7z and zip targets use 7-Zip's own library (`7z.dll` / `7z.so`, built from
7-Zip 26.04's source, without RAR support) through [bit7z](https://github.com/rikyoz/bit7z) 4.1.0,
by way of lib-7z-zip-kit, its own repository
([Nickel42/lib-7z-zip-kit.](https://github.com/Nickel42/lib-7z-zip-kit.)), checked
out as a git submodule in `native/lib-7z-zip-kit`. Its small C library,
sevenzipkit, is what the C# code calls; its managed reader (SharpCompress)
unpacks and lists archives for the rest of the app. To build the native engine locally:

```
bash native/lib-7z-zip-kit/scripts/fetch-sources.sh
native\lib-7z-zip-kit\scripts\build-win.cmd x64
```

(`bash native/lib-7z-zip-kit/scripts/build-mac.sh` on a Mac,
`bash native/lib-7z-zip-kit/scripts/build-linux.sh` on Linux, which needs gcc,
make and CMake.) The results go in `native/lib-7z-zip-kit/artifacts/native/<platform>`,
which the app build copies next to the executable. `fetch-sources.sh` pins
both downloads by SHA-256. See `packaging/THIRD_PARTY_ARCHIVES.md` for their
licenses.

## Wii U (.wua)

Convert's Wii U target builds Cemu's `.wua` format: a [ZArchive](https://github.com/Exzap/ZArchive)
(zstd in 64 KiB blocks, random access) holding each title in a
`<16-hex title ID>_v<version>` folder. It writes one `.wua` per game with the
base game, its newest update and its DLC, from any mix of:

- extracted title folders (`code`, `content`, `meta`)
- NUS / installable titles (`title.tmd`, `title.tik`, `.app`)
- WUD and WUX disc images, including split `game_part1.wud` dumps
- existing `.wua` files (to merge in an update or DLC, or to repack)

Encrypted titles and discs need your own `keys.txt`, in Cemu's format (one
32-digit hex key per line, `#` comments). NoIntrovert ships no keys. It
looks in its own settings folder and Cemu's, or uses a file you choose; a
disc key can also sit next to its image as `game.key`. Every key is tried
and the one that decrypts a valid header is used, so the order doesn't
matter. Personalised (console-bound) tickets aren't supported.

Data is checked as it's decrypted (every hashed block against its H0 hash,
NUS raw contents against their TMD hash), and every new `.wua` is reopened,
its SHA-256 checked and every file compared with its source before it
replaces anything. The Wii U code, ZArchive writer and reader included, is
lib-wii-u-kit, a managed .NET library in its own repository
([Nickel42/lib-wii-u-kit](https://github.com/Nickel42/lib-wii-u-kit)),
checked out as a git submodule in `native/lib-wii-u-kit`; NoIntrovert adds
its settings and Save to on top
(`NoIntrovert.Core/WiiU/WuaJobs.cs`). It is checked in CI against Exzap's reference
`zarchive` tool in both directions. The encrypted-format tests use synthetic
images with made-up keys, so try a real dump of your own before relying on
it.

## Nintendo 3DS

Encrypted `.3ds`/`.cci` images, `.cia` games and Azahar's compressed `.zcci`
and `.zcia` all become a decrypted `.cci`, the raw file (a 3DS game in a 7z
or zip is unpacked), or a `.zcci`, which Azahar plays without unpacking
(choose it in Settings › Target formats, or per file on the Convert page). A
3DS game is never packed into a 7z or zip. An update or DLC `.cia`
can't become a cartridge image and is left alone. A `.zcci` is hashed as the
image it holds, so Verify recognizes it.

Decrypting needs your own keys, dumped from your 3DS: `boot9.bin` and
`aes_keys.txt` (plus `seeddb.bin` for some eShop titles). NoIntrovert finds
the ones Azahar and Citra use, or a folder you choose in Settings › Keys; it
ships no keys. The 3DS code is lib-3ds-kit, a managed .NET library in its own
repository ([Nickel42/lib-3ds-kit](https://github.com/Nickel42/lib-3ds-kit)),
checked out as a git submodule in `native/lib-3ds-kit`. Its `.zcci` files
were checked against Azahar itself in both directions. The tests use
synthetic images and made-up keys, so try a real dump of your own before
relying on it.

## Original Xbox

A Redump Xbox `.iso` becomes an XISO: just the game partition, without the
disc's unused video partition, which is what xemu reads. Choose CCI in
Settings › Target formats for a modded console running Cerbios: it's
compressed and split below the hard drive's 4 GiB file limit (xemu can't read
it). The conversion only trims: files keep their sectors, nothing is removed,
and no executable is patched. Every new image is re-read and checked, and the
Redump hashes are kept so Verify still recognizes the game. All of
the Xbox code is lib-xiso-kit, a managed .NET library in its own repository
([Nickel42/lib-xiso-kit](https://github.com/Nickel42/lib-xiso-kit)), checked
out as a git submodule in `native/lib-xiso-kit`. The tests use a synthetic
disc, so try a real dump of your own before relying on it.

## Xbox 360

A Redump or XISO `.iso` is already the target: Xenia plays it as it is.
Choose `.zar` in Settings › Target formats for Xenia Canary, which reads a
ZArchive without unpacking it. lib-xiso-kit reads the disc's files and
lib-wii-u-kit writes them into the archive, which is re-read and checked
(its own SHA-256 and every file's SHA-1) before it replaces anything. A
`.zar` can't become the Redump image again, so the Redump hashes are kept
and Verify still recognizes the game. XBLA games, DLC, title updates
and Games on Demand packages are recognised by their CON, LIVE or PIRS
header (they usually have no extension) and left as they are; Xenia installs
them. The tests use a synthetic disc and package headers, so try a real dump
of your own before relying on it.

## PlayStation 3

A Redump PS3 `.iso` is encrypted; it becomes a decrypted ISO, the same size
and layout, which RPCS3 loads as it is. Choose "JB folder" in Settings ›
Target formats to have the disc's files (`PS3_DISC.SFB`, `PS3_GAME/`…) in a
folder instead; a decrypted ISO can become a JB folder too, and a JB folder
becomes a decrypted ISO (no key needed, each file read back to check it). Each disc needs
its own key, the `.dkey` file Redump publishes: keep it beside the image with
the same name, or put them all in the folder set in Settings › Keys. A wrong
key is caught before anything is written, every result is re-read and
checked, and the Redump hashes are kept so Verify still recognizes the
game (a decrypted ISO re-encrypted with its key is the Redump image again).

A PS3 `.pkg` works too. A PSN game is unpacked to the folder it installs to
(`NPUB30000/`), or, with the "ISO · Install disc" preset, put on an ISO that
RPCS3 installs it from when booted: a PSN game can't run off a disc itself. An
update or DLC is left for its game's ISO (below), or unpacked if you choose
that. A `.zip` or `.7z` holding a PS3 game is recognised whether it holds a
disc's folder, a disc image (its `.dkey` inside or beside the archive), or
`.pkg` and `.rap` files, and is converted like the game outside it.

To have a disc game's updates, DLC and mods in one file, select it on Convert
and press "Choose updates, DLC and mods…": matching packages near the disc are
listed, and others can be added. The packages go into the new ISO untouched,
and RPCS3 installs them the first time it boots it; a mod's files replace the
disc's own. The disc you started from always stays. Two things to know: RPCS3
looks only on a game's first boot, so if you've played it before, delete the
file the picker names (`dev_hdd0/game/＄locks/…`) first; and `.rap` licenses
can't go in an ISO, so they're copied beside it for you to import. This is for
RPCS3; it hasn't been tried on a console.

All of the PS3 code is lib-ps3-kit, a managed .NET library in its own
repository ([Nickel42/lib-ps3-kit](https://github.com/Nickel42/lib-ps3-kit)),
checked out as a git submodule in `native/lib-ps3-kit`. The tests use a
synthetic disc and a made-up key, so try a real dump of your own before
relying on it.

## Nintendo Switch

`.nsp`, `.xci` and `.xcz` files become `.nsz` by default; choose `.xcz` in
Settings › Target formats to keep cartridge images as cartridge images, or
"uncompressed" to turn an `.nsz` back into an `.nsp` (an `.xcz` back into an
`.xci`). Every content file is checked against its metadata hash as it's
written, so a damaged dump is caught rather than copied, and an `.nsz` turns
back into the original `.nsp` byte for byte. A package holding several games
becomes one file per game.

This needs your own `prod.keys`, dumped from your Switch with Lockpick_RCM.
NoIntrovert finds the one Ryujinx or a yuzu-family emulator (yuzu, Eden,
Citron, Sudachi, Suyu) uses, or the one you choose in Settings › Keys; it ships
no keys. All of the Switch code is lib-nx-kit, a managed .NET library in its
own repository ([Nickel42/lib-nx-kit](https://github.com/Nickel42/lib-nx-kit)),
checked out as a git submodule in `native/lib-nx-kit`. The tests use its
synthetic packages and made-up keys, so try a real dump of your own before
relying on it.

## PS Vita

A NoNpDrm game folder or a PS Vita `.pkg` becomes the zip Vita3K installs
(File › Install .zip): `Title (PCSE00000).zip`, with an optional launcher file
beside it, or `… [DLC].zip` and `… [Update v01.00].zip` for DLC and updates.
A `.pkg` is decrypted and unpacked as a NoNpDrm folder first; the package keys
are built in. Games and DLC also need their zRIF license, from a `.zrif` file
next to the `.pkg` or a list of zRIFs (such as NoPayStation's TSV) chosen in
Settings › Keys. PlayStation Mobile and PSP packages are left alone.

The Vita code is lib-psvita-kit, a managed .NET library in its own repository
([Nickel42/lib-psvita-kit](https://github.com/Nickel42/lib-psvita-kit)),
checked out as a git submodule in `native/lib-psvita-kit`. The tests use
synthetic packages with made-up keys, so try a real package of your own before
relying on it.

## App icon

A pixel-art retro joystick, generated by `packaging/icon/make_icon.py`
(no image libraries needed) into the Windows `.ico`, the macOS `.icns` and a
PNG of every size. On Linux, run `./install-desktop-entry.sh` from the
unpacked folder to add NoIntrovert to the app menu with its icon
(`--uninstall` removes it).

## Build and run

Needs the .NET 10 SDK and the native libraries built:

- lib-chd-kit, the CHD library: its own repository
  ([Nickel42/lib-chd-kit](https://github.com/Nickel42/lib-chd-kit)), checked out as
  a git submodule in `native/lib-chd-kit` (see its README), with its native library in
  `native/lib-chd-kit/artifacts/native/win-x64`, `win-arm64`, `osx` or
  `linux-x64` (see `Directory.Build.props`). On Linux, copy its
  `build/libchdkit.so` (with `cp -L`, as it is a symlink) there.
- lib-wii-gamecube-kit, the GameCube/Wii library. It is its own repository
  ([Nickel42/lib-wii-gamecube-kit](https://github.com/Nickel42/lib-wii-gamecube-kit)),
  checked out as a git submodule in `native/lib-wii-gamecube-kit`: run
  `git submodule update --init` after cloning, then its build script
  (`scriptsuild-win.cmd x64`, `scripts/build-mac.sh` or
  `scripts/build-linux.sh`), which puts the native library in its
  `artifacts/native/<platform>`.
- lib-7z-zip-kit, the archive engine, also a submodule (`native/lib-7z-zip-kit`),
  with its native build in its `artifacts/native/<platform>` (see "Archive engine" above).
- lib-wii-u-kit, the Wii U library, also a submodule (`native/lib-wii-u-kit`).
  It is managed code only, so it needs no build of its own. Its ZArchive
  writer and reader handle any ZArchive, so it also writes the Xbox 360 `.zar`.
- lib-3ds-kit, the Nintendo 3DS library, also a submodule (`native/lib-3ds-kit`),
  managed code only like lib-wii-u-kit.
- lib-nx-kit, the Nintendo Switch library, also a submodule (`native/lib-nx-kit`),
  managed code only.
- lib-xiso-kit, the Xbox and Xbox 360 library, also a submodule (`native/lib-xiso-kit`),
  managed code only.

```
dotnet run --project NoIntrovert
dotnet run --project NoIntrovert.Cli -- --help
```

The file-handling code is the `NoIntrovert.Core` library; the app (`NoIntrovert`) and the command line
(`NoIntrovert.Cli`, `noi`) both run on it.

To make a release build by hand:

```
dotnet publish NoIntrovert -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

Paths given on the command line are added to the list, as if dropped on the
window; `--page optimize|convert|verify|organize|settings|tests` picks the
starting page (the older `--tab NAME` still works). Without it the app opens
on Settings › General › Start on.

Settings live in `%AppData%\NoIntrovert\settings.json` (macOS and Linux:
`~/.config/NoIntrovert`); each session's log is written to its `logs` folder
as `NoIntrovert-yyyyMMdd-HHmmss.log` and kept for 30 days (Settings › Log).

## Tests

`NoIntrovert.Tests` is a self-checking console program. It reads discs from
`..\test-roms` (never writing there), builds a sample of every input format in
a scratch folder, converts each through the app's own code and lib-chd-kit, and
checks the CHD's data SHA-1 against a CHD made from the original. It also
checks verify, extract, cancel, Overwrite (" (2)" names) and Replace the originals, and
compares output with `native\lib-chd-kit\build-x64\Release\chdman-upstream.exe` when
that exists.

```
dotnet run --project NoIntrovert.Tests -c Release -- --quick
```

Leave out `--quick` to also round-trip the full discs in test-roms (several
minutes). Without test-roms (or with `--synthetic`) the quick tests run on
generated stand-in discs and the full-disc ones are skipped; CI runs it that way
on Linux. `--keep` keeps the scratch folder; `--roms` and `--upstream` point
at other locations.

The ISZ, PBP, CloneCD and Alcohol samples are made by the test program's own
writers, which follow the same layouts the decoders read, so those tests check
the conversion logic but not compatibility with files from the original tools.
Try real files from those tools on the Convert page to confirm.

### ROM test matrix (noi against every game)

`scripts\test-roms.cmd` runs the built `noi` against each game in a test folder
(`test-src` in or beside the repo, or `-Source <folder>`), one call per game per
test: `info`, `verify`, `convert` once for each preset noi offers for the file,
`verify` on each convert's output, and `optimize --new-library`. Add
`-Tests all` for `test roundtrip` as well. The originals are never changed.
What noi makes lands in `test-dest` (beside test-src, or `-Dest <folder>`) as an
ES-DE tree with a folder per preset, e.g. `test-dest\roms\psx\chd-standard\`,
so each result can be opened in an emulator; point ES-DE's ROM directory at
`test-dest\roms`. test-dest is emptied when a run starts;
a folder that already has files and wasn't made by the script is refused.
Every call's result, time, sizes and message go to `test-results\<date-time>\results.csv`
(with `matrix.csv` for one row per game, `summary.txt`, and each call's log).
Run with `-Baseline <earlier run folder>` to list what got better or worse.

```
scripts\test-roms.cmd -Source D:\test-src
scripts\test-roms.cmd -Tests convert,verify-output -PresetIds chd-standard -Include "PS1\*"
scripts\test-roms.cmd -Baseline test-results\20261119-101500
scripts\test-roms.cmd -Help
```

## License

NoIntrovert is free software: you can redistribute it and/or modify it under
the terms of the GNU General Public License, version 3 or (at your option) any
later version, as published by the Free Software Foundation. See `LICENSE`.

The bundled libraries keep their own licenses (all GPL-compatible): lib-chd-kit
is BSD-3-Clause, lib-7z-zip-kit, lib-wii-u-kit, lib-3ds-kit, lib-nx-kit and lib-xiso-kit MIT, 7-Zip (built without RAR) LGPL-2.1+, bit7z MPL-2.0. See
`packaging/THIRD_PARTY_ARCHIVES.md` and lib-chd-kit's `THIRD_PARTY_NOTICES.md`.
The bundled emulator data is derived from libretro-core-info and ES-DE, both MIT;
their notices are in `THIRD_PARTY_NOTICES-emulator-data.txt` in every download
(`NoIntrovert.Core/Emulators/Data/THIRD_PARTY_NOTICES.txt` in the source).
RAR archives aren't supported, because 7-Zip's RAR decoder is under the unRAR
license restriction, which the GPL doesn't allow.
