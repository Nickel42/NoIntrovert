using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LibPs3Kit;
using NoIntrovert.Core;
using NoIntrovert.Core.Jobs;
using NoIntrovert.Core.Ps3;
using NoIntrovert.Services;

namespace NoIntrovert.ViewModels;

/// <summary>One update, DLC or mod in the PS3 picker's list.</summary>
public sealed partial class Ps3AddOnRow : ViewModelBase
{
    private readonly Action _changed;

    /// <summary>A package. <paramref name="onDisc"/>: it's in the ISO already, so it's shown but not a choice.</summary>
    public Ps3AddOnRow(Ps3PackageFacts package, string? discId, bool onDisc, bool isChecked, Action changed)
    {
        _changed = changed;
        Package = package;
        Path = package.Path;
        CanChoose = !onDisc;
        IsChecked = isChecked || onDisc;
        Kind = package.Kind switch
        {
            Ps3PkgKind.Update => $"Update {package.Version ?? "?"}",
            Ps3PkgKind.Dlc => "DLC",
            _ => "Other",
        };
        Title = package.Title;
        var parts = new List<string> { ChdJobs.Size(package.Size) };
        if (onDisc) parts.Add("in the ISO already");
        else
        {
            parts.Add(System.IO.Path.GetFileName(package.Path));
            if (package.NeedsLicense) parts.Add(package.RapFile is null ? "needs a license; no .rap found beside it" : "license found (.rap)");
        }
        Detail = string.Join(" · ", parts);
        if (!onDisc && discId is not null && !string.Equals(package.TitleId, discId, StringComparison.OrdinalIgnoreCase))
            Warning = $"For {package.TitleId ?? "another game"}, not this disc ({discId}): the game may not see it.";
    }

    /// <summary>A mod's folder.</summary>
    public Ps3AddOnRow(string modFolder, bool isChecked, Action changed)
    {
        _changed = changed;
        Path = modFolder;
        CanChoose = true;
        IsChecked = isChecked;
        Kind = "Mod";
        Title = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(modFolder));
        Detail = Ps3Converter.ModTarget(modFolder) switch
        {
            null => "the folder is gone",
            "" => "its files go over the disc's, from the top (it holds PS3_GAME)",
            "PS3_GAME/" => "its files go over the disc's PS3_GAME (it holds USRDIR)",
            var at => $"its files go over the disc's {at.TrimEnd('/')}",
        };
    }

    public Ps3PackageFacts? Package { get; }
    public string Path { get; }
    public string Kind { get; }
    public string Title { get; }
    public string Detail { get; }
    public string? Warning { get; }
    public bool HasWarning => Warning is not null;
    public bool CanChoose { get; }
    public bool IsMod => Package is null;

    /// <summary>Read by screen readers for the row's checkbox.</summary>
    public string Spoken => $"{Kind}, {Title}, {Detail}";

    [ObservableProperty] public partial bool IsChecked { get; set; }

    partial void OnIsCheckedChanged(bool value) => _changed();
}

/// <summary>
/// The picker for a PS3 disc: which updates, DLC and mods go into its ISO. It lists what's already in it and what was
/// found beside it; more can be added from anywhere. Nothing is made here: the row's conversion does that.
/// </summary>
public sealed partial class Ps3AddOnsViewModel(string source, AppSettings settings, IDialogs dialogs, Ps3AddOnSet? current) : ViewModelBase
{
    private Ps3DiscFacts? _disc;

    public ObservableCollection<Ps3AddOnRow> Rows { get; } = [];

    [ObservableProperty] public partial string Game { get; private set; } = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(source));
    [ObservableProperty] public partial bool IsLoading { get; private set; } = true;
    [ObservableProperty] public partial bool IsEmpty { get; private set; }
    [ObservableProperty] public partial string Problem { get; private set; } = "";
    [ObservableProperty] public partial string Summary { get; private set; } = "";

    /// <summary>What to do in RPCS3 when the game was started before, with the file's exact name.</summary>
    [ObservableProperty] public partial string LockNote { get; private set; } = "";
    [ObservableProperty] public partial bool ShowsLicenseNote { get; private set; }

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(AcceptCommand))]
    public partial bool CanAccept { get; private set; }

    /// <summary>What was chosen; null until the dialog is accepted.</summary>
    public Ps3AddOnSet? Result { get; private set; }

    /// <summary>Asks the window to close.</summary>
    public event Action? Closing;

    /// <summary>Reads the disc and what's beside it (off the UI thread), then fills the list.</summary>
    public async Task LoadAsync()
    {
        var (disc, found, chosen) = await Task.Run(() =>
        {
            var d = Ps3AddOnJobs.DiscOf(source, settings);
            return (d, d is null ? [] : Ps3AddOnJobs.FindFor(source, d.TitleId), (current?.Packages ?? []).Select(Ps3PackageFacts.Of).OfType<Ps3PackageFacts>().ToList());
        });
        _disc = disc;
        if (disc is null) Problem = "This disc can't be read. If it's encrypted, put its .dkey beside it first.";
        else
        {
            var name = disc.Title is { Length: > 0 } t ? t : Game;
            Game = string.Join(" · ", new[] { name, disc.TitleId, disc.AppVersion is { } v ? $"version {v}" : null }.OfType<string>());
            LockNote = $"RPCS3 installs what's in the ISO the first time the game starts from it. If you've already started this game in RPCS3, delete dev_hdd0/game/{disc.LockFile} from its folder first, or it won't look.";
            foreach (var p in disc.Packages) Rows.Add(new Ps3AddOnRow(p, disc.TitleId, onDisc: true, isChecked: true, Refresh));
            foreach (var p in found) Add(p, current is null);
            foreach (var p in chosen) Add(p, true);
            foreach (var m in current?.Mods ?? []) Rows.Add(new Ps3AddOnRow(m, true, Refresh));
        }
        IsLoading = false;
        Refresh();
    }

    /// <summary>Adds a package in its place in the installing order; one that's listed already is ticked when asked for.</summary>
    private void Add(Ps3PackageFacts package, bool isChecked)
    {
        if (Rows.FirstOrDefault(r => r.Package?.SameAs(package) == true) is { } listed)
        {
            if (isChecked && listed.CanChoose) listed.IsChecked = true;
            return;
        }
        var row = new Ps3AddOnRow(package, _disc?.TitleId, onDisc: false, isChecked, Refresh);
        var first = Rows.TakeWhile(r => !r.CanChoose).Count(); // after what the disc has already, which installs first
        var order = Ps3PackageFacts.InOrder(Rows.Skip(first).Select(r => r.Package).OfType<Ps3PackageFacts>().Append(package));
        Rows.Insert(first + order.IndexOf(package), row);
    }

    [RelayCommand]
    private async Task AddPackages()
    {
        var files = await dialogs.PickFilesAsync("Add updates and DLC", "PS3 packages", ["*.pkg", "*.PKG"]);
        if (files.Count > 0) await AddFilesAsync(files);
    }

    /// <summary>Lists the packages among <paramref name="files"/>, ticked, and says which can't be used.</summary>
    public async Task AddFilesAsync(IReadOnlyList<string> files)
    {
        var read = await Task.Run(() => files.Select(f => (File: f, Facts: Ps3PackageFacts.Of(f))).ToList());
        var problems = new List<string>();
        foreach (var (file, facts) in read)
        {
            var name = System.IO.Path.GetFileName(file);
            if (facts is null) problems.Add($"{name} isn't a PS3 package that can be read{(Core.Archives.ArchiveJobs.IsConvertible(file) ? "; unpack it first" : "")}.");
            else if (facts.Kind == Ps3PkgKind.Game) problems.Add($"{name} is a game of its own, not an update or DLC.");
            else Add(facts, true);
        }
        Problem = string.Join("\n", problems);
        Refresh();
    }

    [RelayCommand]
    private async Task AddMod()
    {
        if (await dialogs.PickFolderAsync("Choose a mod's folder") is { } folder) AddModFolder(folder);
    }

    public void AddModFolder(string folder)
    {
        Problem = "";
        if (PathNames.Same(folder, source) || Rows.Any(r => r.IsMod && PathNames.Same(r.Path, folder))) return;
        Rows.Add(new Ps3AddOnRow(folder, true, Refresh));
        Refresh();
    }

    private void Refresh()
    {
        if (IsLoading) return;
        var chosen = Rows.Where(r => r.CanChoose && r.IsChecked).ToList();
        var packages = chosen.Select(r => r.Package).OfType<Ps3PackageFacts>().ToList();
        CanAccept = _disc is not null && chosen.Count > 0;
        IsEmpty = _disc is not null && Rows.Count == 0;
        ShowsLicenseNote = packages.Any(p => p.NeedsLicense);
        Summary = chosen.Count == 0 ? "Nothing chosen" : $"{Ps3AddOnJobs.Describe(packages, chosen.Count - packages.Count)} · adds {ChdJobs.Size(packages.Sum(p => p.Size))}";
        if (packages.Count == 0 && chosen.Count > 0) Summary = Ps3AddOnJobs.Describe(packages, chosen.Count);
    }

    [RelayCommand(CanExecute = nameof(CanAccept))]
    private void Accept()
    {
        var chosen = Rows.Where(r => r.CanChoose && r.IsChecked).ToList();
        Result = new(chosen.Where(r => !r.IsMod).Select(r => r.Path).ToList(), chosen.Where(r => r.IsMod).Select(r => r.Path).ToList());
        Closing?.Invoke();
    }

    [RelayCommand]
    private void Cancel() => Closing?.Invoke();
}
