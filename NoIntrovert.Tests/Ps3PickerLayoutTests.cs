using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using LibPs3Kit.Tests;
using NoIntrovert.Core.Formats;
using NoIntrovert.ViewModels;
using NoIntrovert.Views;

namespace NoIntrovert.Tests;

/// <summary>The PS3 picker in the real window: the side panel offers it for a disc, and what's chosen in it lands on the row.</summary>
internal static class Ps3PickerLayoutTests
{
    public static void Run(Action<string, Func<string?>> test, LayoutTests.Fixture f, Func<Func<string?>, string?> dispatch, string folder, string? screenshots) =>
        test("PS3 picker: the panel offers it for a disc, it fits its window, and what's chosen is what the row makes", () => dispatch(() =>
        {
            var game = Path.Combine(folder, "Test Game - The Very Long Subtitle of the Game (USA) (En,Fr,De,Es,It).ps3");
            Directory.CreateDirectory(Path.Combine(game, "PS3_GAME", "USRDIR"));
            File.WriteAllBytes(Path.Combine(game, "PS3_GAME", "PARAM.SFO"),
                TestPkg.Sfo(("APP_VER", "01.00"), ("CATEGORY", "DG"), ("TITLE", "Test Game - The Very Long Subtitle of the Game"), ("TITLE_ID", "BLUS12345")));
            File.WriteAllBytes(Path.Combine(game, "PS3_GAME", "USRDIR", "EBOOT.BIN"), new byte[64]);
            void Package(string name, byte[] data) => File.WriteAllBytes(Path.Combine(folder, name), data);
            foreach (var v in new[] { "01.01", "01.02" })
                Package($"update {v}.pkg", TestPkg.Build("UP0001-BLUS12345_00-UPDATE0000000000",
                    [("PARAM.SFO", TestPkg.Sfo(("APP_VER", v), ("CATEGORY", "GD"), ("TITLE", "Test Game - The Very Long Subtitle of the Game"), ("TITLE_ID", "BLUS12345"))), ("USRDIR", null)], flags: 0x10));
            for (var i = 1; i <= 3; i++)
                Package($"dlc{i}.pkg", TestPkg.Build($"UP0001-BLUS12345_00-DLC000000000000{i}", [("USRDIR", null), ("USRDIR/a.edat", new byte[90])], drm: 2, installDir: "BLUS12345"));
            var mod = Directory.CreateDirectory(Path.Combine(folder, "HD Textures")).FullName;
            var foreign = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "a", "b", "c", "d")).FullName, "other.pkg");
            File.WriteAllBytes(foreign, TestPkg.Build("EP0001-BLES99999_00-DLC0000000000009", [("USRDIR", null)], installDir: "BLES99999"));

            var page = f.Vm.Convert;
            f.Resize(1180, 1000);
            f.Show("convert");
            page.AddPaths([game]);
            if (!f.Pump(() => page.Items.Any(i => i.Path == game))) return "the disc wasn't added";
            var row = page.Items.First(i => i.Path == game);
            page.FocusedItem = page.Items.First(i => i != row);
            f.Layout();
            if (page.Panel.ShowsPs3AddOns) return "the panel offers it for a file that isn't a PS3 disc";
            page.FocusedItem = row;
            if (!f.Pump(() => page.Panel.ShowsPs3AddOns)) return "the panel doesn't offer it";
            f.Layout();
            if (f.Find<Button>(b => ReferenceEquals(b.Command, page.Panel.ChoosePs3AddOnsCommand) && b.IsEffectivelyVisible) is null) return "its button isn't shown";
            if (screenshots is not null) f.Save(Path.Combine(screenshots, "ps3-panel.png"));

            // The button opens the dialog; the test adds to it, accepts, and waits for the row.
            var opened = page.Panel.ChoosePs3AddOnsCommand.ExecuteAsync(null);
            if (!f.Pump(() => f.Window.OwnedWindows.OfType<Ps3AddOnsDialog>().Any(d => d.DataContext is Ps3AddOnsViewModel { IsLoading: false }))) return "the picker didn't open and load";
            var dialog = f.Window.OwnedWindows.OfType<Ps3AddOnsDialog>().First();
            var picker = (Ps3AddOnsViewModel)dialog.DataContext!;
            var adding = picker.AddFilesAsync([foreign]);
            if (!f.Pump(() => adding.IsCompleted)) return "adding a package didn't finish";
            picker.AddModFolder(mod);
            f.Layout();
            dialog.UpdateLayout();
            var shown = DateTime.UtcNow.AddMilliseconds(600); // the buttons' fade from disabled to enabled
            f.Pump(() => { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); return DateTime.UtcNow > shown; });
            if (screenshots is not null)
            {
                using var bitmap = new RenderTargetBitmap(new PixelSize((int)dialog.ClientSize.Width, (int)dialog.ClientSize.Height));
                bitmap.Render(dialog);
                bitmap.Save(Path.Combine(screenshots, "ps3-picker.png"), PngBitmapEncoderOptions.Default);
            }
            if (dialog.ClientSize.Height > 720) return $"the picker is {dialog.ClientSize.Height} tall";
            var accept = dialog.GetVisualDescendants().OfType<Button>().First(b => b.Name == "AcceptButton");
            if (accept.TranslatePoint(new Point(accept.Bounds.Width, accept.Bounds.Height), dialog) is not { } end || end.X > dialog.ClientSize.Width || end.Y > dialog.ClientSize.Height) return "the buttons don't fit";
            var boxes = dialog.GetVisualDescendants().OfType<CheckBox>().Count();
            if (boxes != 7) return $"it lists {boxes} add-ons, not 7";
            if (!accept.IsEffectivelyEnabled) return "\"Use these\" is disabled with add-ons ticked";
            picker.Rows.First(r => r.Path == foreign).IsChecked = false;
            picker.AcceptCommand.Execute(null);
            if (!f.Pump(() => opened.IsCompleted)) return "accepting didn't close it";
            if (row.AddOns is not { Packages.Count: 5, Mods.Count: 1 } || row.Target?.Kind != TargetKind.Ps3FullIso) return $"the row has {row.AddOns?.Packages.Count} packages and makes {row.Target}";
            if (!f.Pump(() => page.Panel.Ps3AddOnsText.StartsWith("5 packages and 1 mod chosen"))) return page.Panel.Ps3AddOnsText;
            f.Layout();
            if (screenshots is not null) f.Save(Path.Combine(screenshots, "ps3-panel-chosen.png"));
            page.Items.Remove(row);
            f.Resize(1180, 820);
            return null;
        }));
}
