using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DollMI.Core.Library;

namespace DollMI.App.ViewModels;

/// <summary>
/// One library card. A thin view over a <see cref="LibraryEntry"/>: name/subtitle/badge for display, and a
/// toggle that drives the mod folder in or out of the host's disabled-name convention through the parent
/// (which owns the single-job guard and the post-op re-reconcile). Operation failures surface on the
/// window-level toast, not on the card.
///
/// <para>Owns a native-backed preview <see cref="Bitmap"/>, so it is <see cref="IDisposable"/>: the parent
/// disposes each card before it rebuilds the collection on a reconcile, and on window shutdown.</para>
/// </summary>
public sealed partial class ModCardVm : ObservableObject, IDisposable
{
    private readonly MainWindowViewModel _parent;

    public ModCardVm(LibraryEntry entry, MainWindowViewModel parent)
    {
        _parent = parent;
        Entry = entry;
        Preview = LoadPreview(entry.Preview);
    }

    /// <summary>The underlying library entry (its key drives the toggle).</summary>
    public LibraryEntry Entry { get; }

    public string Key => Entry.Key;
    public string Name => Entry.Name;
    public string Version => Entry.Version;
    public string Author => Entry.Author;
    public string ModDir => Entry.ModDir;

    // ---- details drawer ----------------------------------------------------

    public bool HasAuthor => !string.IsNullOrWhiteSpace(Entry.Author);
    public string AuthorLine => Strings.DetailsAuthor(Entry.Author);

    /// <summary>A mod with no sidecar metadata has no version, and the drawer's version run is hidden rather
    /// than printing a bare "v".</summary>
    public bool HasVersion => !string.IsNullOrWhiteSpace(Entry.Version);
    public bool HasDescription => !string.IsNullOrWhiteSpace(Entry.Description);
    public string Description => Entry.Description;

    /// <summary>The mod's optional README.txt, or null. Read on demand for the drawer.</summary>
    public string? Readme
    {
        get
        {
            try
            {
                string p = Path.Combine(Entry.ModDir, "README.txt");
                return File.Exists(p) ? File.ReadAllText(p).Trim() : null;
            }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
        }
    }

    public bool HasReadme => !string.IsNullOrWhiteSpace(Readme);

    /// <summary>The drawer's GPU skinning line for a mod that needs it: when the setting is off, or when it
    /// can't be read. Null when the mod doesn't need it or it is on. Shown whatever the user chose about being
    /// asked: this is the one place that keeps saying it.</summary>
    public string? GpuSkinningLine => !Entry.RequiresGpuSkinning ? null : _parent.GpuSkinning switch
    {
        { State: Core.GpuSkinningState.Off } => Strings.GpuLineOff,
        { State: Core.GpuSkinningState.Unknown, Problem: var p } => Strings.GpuLineUnknown(p),
        _ => null,
    };

    public bool HasGpuSkinningLine => GpuSkinningLine is not null;

    /// <summary>The setting was re-read; the drawer line may change.</summary>
    internal void RaiseGpuSkinning()
    {
        OnPropertyChanged(nameof(GpuSkinningLine));
        OnPropertyChanged(nameof(HasGpuSkinningLine));
    }

    /// <summary>Delete is offered for any card the app can point at one folder for. A DUPLICATE card is the
    /// exception: several folders carry the mod, so there is no single one to remove.</summary>
    public bool CanRemove => Entry.Status != LibraryStatus.Duplicate;

    /// <summary><c>Character · Outfit</c>, falling back gracefully when one or both are unknown.</summary>
    public string Subtitle
    {
        get
        {
            var parts = new[] { Entry.Character, Entry.Outfit }.Where(s => !string.IsNullOrWhiteSpace(s));
            string s = string.Join(" · ", parts);
            return string.IsNullOrEmpty(s) ? Strings.SubtitleUnknown : s;
        }
    }

    public LibraryStatus Status => Entry.Status;

    /// <summary>The badge text. The colour (via <see cref="BadgeBrush"/>) carries severity, so the word is
    /// just the state — no glyph to restate it.</summary>
    public string StatusText => Entry.Status switch
    {
        LibraryStatus.Active => Strings.StatusActive,
        LibraryStatus.Off => Strings.StatusInactive,
        LibraryStatus.Duplicate => Strings.StatusDuplicate,
        _ => DiagnosticsStatus,
    };

    /// <summary>The state as the diagnostics snapshot records it: the English badge word in every UI language,
    /// since the snapshot is pasted into help threads.</summary>
    public string DiagnosticsStatus => Entry.Status switch
    {
        LibraryStatus.Active => "ACTIVE",
        LibraryStatus.Off => "INACTIVE",
        LibraryStatus.Duplicate => "DUPLICATE",
        _ => Entry.Status.ToString().ToUpperInvariant(),
    };

    /// <summary>The badge colour from the HUD palette (self-contained, so no XAML converter is needed).</summary>
    public IBrush BadgeBrush
    {
        get
        {
            string key = Entry.Status switch
            {
                LibraryStatus.Active => "HudAccentBrush",
                LibraryStatus.Duplicate => "HudErrorBrush",
                _ => "HudSubtextBrush",
            };
            return Application.Current?.TryFindResource(key, out var b) == true && b is IBrush brush ? brush : Brushes.Gray;
        }
    }

    /// <summary>Active: the mod folder is one the host loads (no disabled prefix on its name).</summary>
    public bool IsOn => Entry.Status == LibraryStatus.Active;

    public bool ShowActivate => Entry.Status == LibraryStatus.Off;

    public bool ShowDeactivate => IsOn;

    /// <summary>A card toggles when it is plainly ACTIVE or OFF. A DUPLICATE card is blocked (resolve the
    /// folders first). The library lives beside the app rather than in the game folder, so a toggle needs no
    /// game. The global "one job at a time" lock is enforced by the parent disabling the whole card area while
    /// busy (a card is rebuilt each op, so a per-card parent-busy binding would go stale).</summary>
    public bool CanToggle =>
        !IsBusy && Entry.Status is LibraryStatus.Active or LibraryStatus.Off;

    public bool IsDuplicate => Entry.Status == LibraryStatus.Duplicate;

    /// <summary>An always-visible one-liner on a DUPLICATE card; the tooltip names the colliding folders.</summary>
    public string DuplicateLine => Entry.Status == LibraryStatus.Duplicate
        ? Strings.DuplicateLine(Entry.DuplicateFolders.Count)
        : "";

    /// <summary>For a DUPLICATE card: the colliding library folders to resolve.</summary>
    public string? DuplicateTooltip => Entry.DuplicateFolders.Count > 0
        ? Strings.DuplicateTooltip(Entry.DuplicateFolders.Count, string.Join("\n", Entry.DuplicateFolders))
        : null;

    public Bitmap? Preview { get; }
    public bool HasPreview => Preview is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggle))]
    private bool _isBusy;

    [RelayCommand]
    private Task Toggle() => _parent.ToggleAsync(this);

    private static Bitmap? LoadPreview(string path)
    {
        try { return string.IsNullOrEmpty(path) || !File.Exists(path) ? null : new Bitmap(path); }
        catch (Exception e) when (e is IOException or ArgumentException) { return null; }
    }

    private bool _disposed;

    /// <summary>Release the preview bitmap's native image resource. Idempotent — the parent unbinds the old
    /// cards from the view and then disposes them on every reconcile (startup, import, toggle, delete, game
    /// change) and on window shutdown, so a card can be handed here more than once; the guard makes that
    /// safe.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Preview?.Dispose();
    }
}
