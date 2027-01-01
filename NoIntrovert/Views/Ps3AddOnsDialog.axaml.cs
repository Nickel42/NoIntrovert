using Avalonia.Controls;
using NoIntrovert.ViewModels;

namespace NoIntrovert.Views;

/// <summary>The PS3 picker: which updates, DLC and mods go into a disc's ISO.</summary>
public partial class Ps3AddOnsDialog : Window
{
    public Ps3AddOnsDialog()
    {
        InitializeComponent();
        ConfirmDialog.UseThemeLook(this);
    }

    public Ps3AddOnsDialog(Ps3AddOnsViewModel vm) : this()
    {
        DataContext = vm;
        vm.Closing += Close;
        Opened += async (_, _) => await vm.LoadAsync();
    }
}
