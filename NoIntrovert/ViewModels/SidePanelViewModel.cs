using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NoIntrovert.Core.Dats;
using NoIntrovert.Core.Formats;
using NoIntrovert.Core.Presets;

namespace NoIntrovert.ViewModels;

/// <summary>
/// The Convert page's side panel (docs/requirements/ui-redesign.md): File,
/// Preset and Preset settings for the focused row. Preset edits that row only;
/// Apply to N selected copies its preset to the other selected rows.
/// </summary>
public sealed partial class SidePanelViewModel : ViewModelBase
{
    private readonly BatchTabViewModel _page;
    private readonly DefaultPresetsViewModel _presets;
    private JobItemViewModel? _watched;

    public SidePanelViewModel(BatchTabViewModel page, DefaultPresetsViewModel presets)
    {
        _page = page;
        _presets = presets;
    }

    public FileFactsViewModel File { get; } = new();
    public WorksWithViewModel WorksWith { get; } = new();

    /// <summary>The settings, for the Wii U keys block.</summary>
    public SettingsViewModel Settings => _page.Settings;

    /// <summary>"Focused: row 3 of 9 · 3 selected".</summary>
    [ObservableProperty] public partial string Header { get; private set; } = "";

    /// <summary>The row the Preset section shows: the focused one, or with none, a row of the most common preset in the list.</summary>
    [ObservableProperty] public partial JobItemViewModel? Row { get; private set; }

    /// <summary>Whether <see cref="Row"/> is the focused row (otherwise the dropdown only shows the list's most common presets).</summary>
    [ObservableProperty] public partial bool CanChoose { get; private set; }

    [ObservableProperty] public partial bool HasRow { get; private set; }

    /// <summary>"7 presets for PlayStation discs".</summary>
    [ObservableProperty] public partial string PresetCount { get; private set; } = "";

    /// <summary>With no row focused: "29 files · 3 systems".</summary>
    [ObservableProperty] public partial string ListSummary { get; private set; } = "";

    /// <summary>With no row focused: the presets in use, most used first ("CHD · Standard ★ — 2").</summary>
    [ObservableProperty] public partial IReadOnlyList<string> PresetsInUse { get; private set; } = [];

    /// <summary>"29 files · 3 systems", "1 file · 1 system".</summary>
    public static string ListSummaryText(int files, int systems)
    {
        var text = files == 1 ? "1 file" : $"{files} files";
        return systems == 0 ? text : $"{text} · {(systems == 1 ? "1 system" : $"{systems} systems")}";
    }

    /// <summary>One line per preset in use, most used first: "7z · Standard ★ — 25".</summary>
    public static IReadOnlyList<string> PresetsInUseText(IEnumerable<string> labels) =>
        labels.Where(l => l.Length > 0)
            .GroupBy(l => l)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.CurrentCulture)
            .Select(g => $"{g.Key} — {g.Count()}")
            .ToList();

    public IReadOnlyList<PresetListItem> Options => Row?.PresetOptions ?? [];

    /// <summary>The list the dropdown was last given (see <see cref="RefreshPreset"/>).</summary>
    private IReadOnlyList<PresetListItem>? _shownOptions;

    /// <summary>True while the dropdown's list is swapped: <see cref="Selected"/> reads null meanwhile.</summary>
    private bool _swappingOptions;

    public PresetListItem? Selected
    {
        get => _swappingOptions ? null : Row?.PresetChoice;
        set
        {
            if (CanChoose && Row is not null && value is not null) Row.PresetChoice = value;
        }
    }

    // ---- Apply to N selected ----

    [ObservableProperty] public partial bool ShowsApply { get; private set; }
    [ObservableProperty] public partial string ApplyLabel { get; private set; } = "";
    [ObservableProperty] public partial string ApplyHint { get; private set; } = "";

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ApplyToSelectedCommand))]
    public partial bool CanApply { get; private set; }

    /// <summary>Copies the focused row's preset (and its Custom values) to every other selected row that can use it.</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private void ApplyToSelected()
    {
        if (_page.FocusedItem is not { Preset: { } preset } focused) return;
        foreach (var other in Others(focused))
        {
            if (other.OptionFor(preset.Id) is not { } option) continue;
            if (preset.IsCustom)
            {
                if (focused.CustomValues is not { } values || !other.Offers(values.Target)) continue;
                other.PresetChoice = option;
                other.CustomValues = values.Copy();
            }
            else other.PresetChoice = option;
        }
        RefreshApply();
    }

    // ---- Preset settings (Custom only) ----

    [ObservableProperty] public partial PresetSettingsViewModel? Custom { get; private set; }

    [ObservableProperty] public partial bool ShowsWiiUKeys { get; private set; }

    /// <summary>A selected (or the shown) row is a 3DS file that can't be converted without the user's keys.</summary>
    [ObservableProperty] public partial bool ShowsThreeDsKeys { get; private set; }

    /// <summary>A selected (or the shown) row is a Switch file: every Switch conversion needs prod.keys.</summary>
    [ObservableProperty] public partial bool ShowsSwitchKeys { get; private set; }

    /// <summary>A selected (or the shown) row is a PS Vita .pkg: games and DLC need a zRIF.</summary>
    [ObservableProperty] public partial bool ShowsVitaZrif { get; private set; }

    /// <summary>Which 3DS files need keys, read once per file (it opens the file's headers).</summary>
    private readonly Dictionary<string, bool> _threeDsNeedsKeys = new(Core.PathNames.Comparer);

    private bool ThreeDsNeedsKeys(JobItemViewModel row)
    {
        if (row.SystemId != KeysLink.ThreeDsSystem) return false;
        if (!_threeDsNeedsKeys.TryGetValue(row.Path, out var needs))
            _threeDsNeedsKeys[row.Path] = needs = KeysLink.ThreeDsFileNeedsKeys(row.Path);
        return needs;
    }

    /// <summary>A selected (or the shown) row is an encrypted PS3 image: converting it needs its disc key (.dkey).</summary>
    [ObservableProperty] public partial bool ShowsPs3Keys { get; private set; }

    /// <summary>Which PS3 images are still encrypted, read once per file (it opens the image's filesystem).</summary>
    private readonly Dictionary<string, bool> _ps3NeedsKeys = new(Core.PathNames.Comparer);

    private bool Ps3NeedsKeys(JobItemViewModel row)
    {
        if (row.SystemId != KeysLink.Ps3System || !System.IO.File.Exists(row.Path)) return false;
        if (!_ps3NeedsKeys.TryGetValue(row.Path, out var needs))
            _ps3NeedsKeys[row.Path] = needs = Core.Ps3.Ps3Jobs.StateOf(row.Path) is LibPs3Kit.EncryptionState.Encrypted or LibPs3Kit.EncryptionState.Unknown;
        return needs;
    }

    /// <summary>The focused row is a PS3 disc (not one in an archive): its updates, DLC and mods can be chosen.</summary>
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ChoosePs3AddOnsCommand))]
    public partial bool ShowsPs3AddOns { get; private set; }

    [ObservableProperty] public partial string Ps3AddOnsText { get; private set; } = "";

    [RelayCommand(CanExecute = nameof(ShowsPs3AddOns))]
    private Task ChoosePs3AddOns() =>
        _page is ConvertViewModel page && page.FocusedItem is { } row ? page.ChoosePs3AddOnsAsync(row) : Task.CompletedTask;

    private void RefreshPs3AddOns()
    {
        var row = _page.FocusedItem;
        ShowsPs3AddOns = row is not null && row.Offers(TargetKind.Ps3FullIso) && !KnownFormats.Archives.Any(f => f.HasExtension(row.Path));
        Ps3AddOnsText = row switch
        {
            { Target.Kind: TargetKind.Ps3FullIso, AddOns: { } a } =>
                $"{Words.Count(a.Packages.Count, "package")}{(a.Mods.Count > 0 ? $" and {Words.Count(a.Mods.Count, "mod")}" : "")} chosen. Convert puts them in a new ISO; the disc stays.",
            { Target.Kind: TargetKind.Ps3FullIso } => "Convert adds the updates and DLC found beside the disc. Choose them to change that, or to add mods.",
            _ => "Put this game's updates, DLC and mods in one ISO with it, for RPCS3.",
        };
    }

    private void RefreshKeys(JobItemViewModel? row)
    {
        RefreshPs3AddOns();
        ShowsWiiUKeys = row is not null && (row.SystemId == "wii-u" || row.Target?.Kind == TargetKind.Wua);
        var rows = _page.Selected.Append(row).OfType<JobItemViewModel>().Distinct().ToList();
        ShowsThreeDsKeys = rows.Any(ThreeDsNeedsKeys);
        ShowsSwitchKeys = rows.Any(r => r.SystemId == KeysLink.SwitchSystem);
        ShowsPs3Keys = rows.Any(Ps3NeedsKeys);
        ShowsVitaZrif = rows.Any(r => r.SystemId == KeysLink.VitaSystem && Core.Formats.KnownFormats.VitaPkg.HasExtension(r.Path));
    }

    /// <summary>Follows the page's focus and selection; called whenever either changes.</summary>
    public void Refresh()
    {
        var focused = _page.FocusedItem;
        var selected = _page.Selected;
        var items = _page.Items;

        Header = BatchTabViewModel.SelectionHeader(focused, selected, items);

        // File: the focused file, or one line per system when the selection spans several.
        File.Follow(focused?.Path, focused?.SystemId, selected.Select(r => r.SystemId).ToList());

        // Preset: the focused row, or the list's most common preset, read-only.
        var row = focused ?? items.Where(i => i.HasPresets)
            .GroupBy(i => (i.SystemId, i.Preset?.Id))
            .OrderByDescending(g => g.Count())
            .FirstOrDefault()?.First();
        Watch(row);
        Row = row;
        HasRow = row is not null && row.HasPresets;
        CanChoose = focused is not null && focused.HasPresets;
        var count = row?.PresetOptions.Count(i => i.IsPreset && !i.Preset!.IsLeave) ?? 0;
        PresetCount = row is null ? "" : PresetCountText(count, row.SystemId);
        if (focused is null)
        {
            ListSummary = ListSummaryText(items.Count, items.Select(i => i.SystemId).OfType<string>().Distinct().Count());
            PresetsInUse = PresetsInUseText(items.Where(i => i.HasPresets).Select(i => i.PresetLabel));
        }
        RefreshPreset();
    }

    /// <summary>"6 presets for PlayStation discs", "4 presets for Game Boy cartridges", "3 presets for this file".</summary>
    public static string PresetCountText(int count, string? systemId)
    {
        var what = count == 1 ? "1 preset" : $"{count} presets";
        if (systemId is null) return $"{what} for this file";
        var facts = Core.Systems.SystemFacts.ForOrFallback(systemId);
        return $"{what} for {facts.Short}{MediaNoun(facts.Media)}";
    }

    /// <summary>" discs" for CD, DVD, GD-ROM, UMD and Blu-ray systems, " cartridges" for cartridges, otherwise nothing.</summary>
    private static string MediaNoun(string? media) => media switch
    {
        null => "",
        _ when media.Contains("Cartridge", StringComparison.OrdinalIgnoreCase) => " cartridges",
        _ when media.Contains("disc", StringComparison.OrdinalIgnoreCase) && !media.Contains("Floppy", StringComparison.OrdinalIgnoreCase)
               || media is "CD-ROM" or "DVD" or "Mini DVD" or "GD-ROM" or "UMD" or "Blu-ray" => " discs",
        _ => "",
    };

    private void Watch(JobItemViewModel? row)
    {
        if (_watched == row) return;
        if (_watched is not null) _watched.PropertyChanged -= OnRowChanged;
        _watched = row;
        if (row is not null) row.PropertyChanged += OnRowChanged;
        Custom = null;
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(JobItemViewModel.PresetChoice) or nameof(JobItemViewModel.PresetOptions))
        {
            Custom = null; // a new choice: Preset settings start again from the row's values
            RefreshPreset();
        }
        else if (e.PropertyName == nameof(JobItemViewModel.CustomValues))
        {
            RefreshWorksWith();
            RefreshApply();
        }
    }

    private void RefreshPreset()
    {
        // A new list (another row, or the row's list rebuilt): clear the
        // dropdown's selection first, then swap the list, then select. Swapping
        // the list under a selected item makes the ComboBox clear its selection
        // and write null back; the binding then caches the row's choice from
        // re-reading Selected mid-swap, so the later "Selected changed" looked
        // like no change and the box stayed blank.
        var options = Options;
        if (!ReferenceEquals(options, _shownOptions))
        {
            _swappingOptions = true;
            try
            {
                OnPropertyChanged(nameof(Selected));
                _shownOptions = options;
                OnPropertyChanged(nameof(Options));
            }
            finally { _swappingOptions = false; }
        }
        OnPropertyChanged(nameof(Selected));
        var row = Row;
        if (row is { IsCustom: true } && CanChoose)
            Custom ??= new PresetSettingsViewModel(row, _presets);
        else Custom = null;
        RefreshKeys(row);
        RefreshWorksWith();
        RefreshApply();
    }

    private void RefreshWorksWith()
    {
        var row = Row;
        if (row is null)
        {
            WorksWith.Set(null, null, null);
            return;
        }
        var values = row.Values;
        var extension = row.Preset is { IsLeave: true } || values is null
            ? (row.IsFolder ? null : System.IO.Path.GetExtension(row.Path))
            : row.IsCustom ? values.OutputExtension(row.SystemId) : row.Preset!.OutputExtension(row.SystemId);
        WorksWith.Set(row.SystemId, extension, values?.Codecs ?? []);
    }

    private IEnumerable<JobItemViewModel> Others(JobItemViewModel focused) => _page.Selected.Where(r => r != focused);

    private void RefreshApply()
    {
        var focused = _page.FocusedItem;
        var others = focused is null ? [] : Others(focused).ToList();
        ShowsApply = focused?.Preset is not null && others.Count > 0;
        if (!ShowsApply)
        {
            CanApply = false;
            ApplyLabel = ApplyHint = "";
            Custom?.SetApplyLabel(null);
            return;
        }
        var preset = focused!.Preset!;
        bool Uses(JobItemViewModel r) => r.Preset?.Id == preset.Id && (!preset.IsCustom || Equals(r.CustomValues, focused.CustomValues));
        var different = others.Count(r => !Uses(r));
        ApplyLabel = $"Apply to {others.Count + 1} selected";
        ApplyHint = different == 0
            ? (others.Count == 1 ? "The other selected row already uses this preset." : $"The other {others.Count} selected rows already use this preset.")
            : others.Count == 1 ? "The other selected row uses a different preset."
            : different == others.Count ? $"The other {others.Count} selected rows use a different preset."
            : $"{different} of the other {others.Count} selected rows use a different preset.";
        CanApply = different > 0;
        Custom?.SetApplyLabel(ApplyLabel);
    }
}
