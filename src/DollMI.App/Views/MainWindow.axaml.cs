using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using DollMI.App.ViewModels;

namespace DollMI.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);

        // The whole window accepts a dropped mod (the headline install loop). Handlers go on the root
        // grid (which carries the fill Background, so every point hit-tests), with handledEventsToo so a
        // child control the cursor is over — the card scroller, the search box — can't swallow the drop.
        var root = this.FindControl<Grid>("Root");
        if (root is not null)
        {
            root.AddHandler(DragDrop.DragOverEvent, OnDragOver, RoutingStrategies.Bubble, handledEventsToo: true);
            root.AddHandler(DragDrop.DropEvent, OnDrop, RoutingStrategies.Bubble, handledEventsToo: true);
        }

        // Shift-click on a card's Delete button skips the confirmation. A Button swallows PointerPressed
        // before instance handlers see it, so the modifier is read in a window-level TUNNEL handler, which
        // also swallows the press so the button's normal (confirming) Click never fires for that press.
        AddHandler(PointerPressedEvent, OnShiftRemoveTunnel, RoutingStrategies.Tunnel);
    }

    /// <summary>Release the view-model's card preview bitmaps (native image resources) when the window closes.</summary>
    protected override void OnClosed(System.EventArgs e)
    {
        (DataContext as MainWindowViewModel)?.Dispose();
        base.OnClosed(e);
    }

    private static void OnDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None;

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var files = e.Data.GetFiles();
        if (files is null) return;
        var paths = files.Select(f => f.TryGetLocalPath()).Where(p => p is not null).Select(p => p!).ToList();
        if (paths.Count > 0) await vm.ImportFilesAsync(paths);
    }

    /// <summary>Add mod… — pick one or more zipped mods to import. A mod folder is added by dropping it on
    /// the window; the file picker can't select folders.</summary>
    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add a mod",
            AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Zipped mod") { Patterns = new[] { "*.zip" } },
            },
        });
        var paths = picked.Select(f => f.TryGetLocalPath()).Where(p => p is not null).Select(p => p!).ToList();
        if (paths.Count > 0) await vm.ImportFilesAsync(paths);
    }

    /// <summary>Settings — game folder (re-pick, validated) and diagnostics. Applies a changed game folder
    /// through the VM (which persists it and re-renders).</summary>
    private async void OnSettings(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var newGame = await SettingsWindow.Show(this, vm.GamePath, vm.BuildDiagnostics);
        if (!string.IsNullOrEmpty(newGame)) vm.SetGameDir(newGame);
    }

    // ---- details drawer (ⓘ) ------------------------------------------------

    private void OnShowDetails(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && (sender as Control)?.DataContext is ModCardVm card)
            vm.ShowDetails(card);
    }

    private void OnCloseDetails(object? sender, RoutedEventArgs e)
    {
        (DataContext as MainWindowViewModel)?.CloseDetails();
    }

    private void OnCloseDetails(object? sender, PointerPressedEventArgs e)
    {
        (DataContext as MainWindowViewModel)?.CloseDetails();
    }

    /// <summary>Drawer "Delete": the same confirm-then-remove as the card button — the drawer offers no
    /// shift-click bypass, so every drawer delete confirms.</summary>
    private async void OnRemoveFromLibrary(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || vm.DetailsCard is not { } card) return;
        if (!card.CanRemove) return;
        bool ok = await ConfirmWindow.Show(this, "Delete mod", DeleteConfirmBody(card),
            confirmLabel: "Delete", danger: true);
        if (ok) await vm.RemoveFromLibraryAsync(card);
    }

    // ---- card Delete (confirming click + shift-click bypass) ----------------

    /// <summary>An active mod is one the game would load right now, so the confirm says so before it goes.</summary>
    private static string DeleteConfirmBody(ModCardVm card) => card.IsOn
        ? $"\"{card.Name}\" is active. Delete it from the library? Its folder is removed from disk."
        : $"Delete \"{card.Name}\" from the library? Its folder is removed from disk.";

    /// <summary>Card "Delete" click: confirm, then run the same removal the details drawer uses.
    /// (A shift-click never reaches here — the tunnel handler below swallows the press.)</summary>
    private async void OnRemoveCard(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || (sender as Control)?.DataContext is not ModCardVm card) return;
        if (!card.CanRemove) return;
        bool ok = await ConfirmWindow.Show(this, "Delete mod", DeleteConfirmBody(card), confirmLabel: "Delete", danger: true);
        if (ok) await vm.RemoveFromLibraryAsync(card);
    }

    /// <summary>Window-level tunnel: a shift-left-press on a card's Delete button deletes immediately,
    /// no confirmation. Tunnel because Button handles (and swallows) PointerPressed before instance
    /// handlers; marking it handled here keeps the button's confirming Click from firing too.</summary>
    private async void OnShiftRemoveTunnel(object? sender, PointerPressedEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Shift)) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var btn = (e.Source as Avalonia.Visual)?.FindAncestorOfType<Button>(includeSelf: true);
        if (btn is null || !btn.Classes.Contains("deleteCard")) return;
        if (DataContext is not MainWindowViewModel vm || btn.DataContext is not ModCardVm card) return;
        e.Handled = true;
        if (card.CanRemove) await vm.RemoveFromLibraryAsync(card);
    }

    /// <summary>Reveal folder — open the mod's folder in the file explorer.</summary>
    private void OnRevealFolder(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || vm.DetailsCard is not { } card) return;
        if (string.IsNullOrEmpty(card.ModDir) || !System.IO.Directory.Exists(card.ModDir)) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(card.ModDir) { UseShellExecute = true }); }
        catch (System.Exception) { /* best effort */ }
    }

    /// <summary>Locate game… — the manual fallback when auto-detect misses. The VM accepts it only if it's a
    /// real GF2 install, remembers it, and re-renders.</summary>
    private async void OnLocateGame(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Locate the GIRLS' FRONTLINE 2 install folder",
            AllowMultiple = false,
        });
        var path = picked.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path)) vm.SetGameDir(path!);
    }
}
