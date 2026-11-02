using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DollMI.Core;
using DollMI.Core.Migoto;
using DollMI.Core.Text;

namespace DollMI.App.Views;

/// <summary>What Settings hands back: a changed game folder (null when unchanged or cancelled), the host
/// settings as they stand on close, the GPU skinning switch (null when it couldn't be changed or wasn't
/// committed), whether to ask when an added mod needs it, and the language tag to store (null when the
/// Language row was left as it opened, or on a cancel) — the caller applies each only when it differs from
/// what it gave.</summary>
public readonly record struct SettingsResult(string? GameDir, HostSettings Host, bool? GpuSkinning, bool AskGpuSkinning,
    string? Language);

/// <summary>One item of the Language row: the name shown, and the tag a Save stores for it.</summary>
internal sealed record LanguageChoice(string DisplayName, string Tag)
{
    public override string ToString() => DisplayName;
}

/// <summary>The Language row's items and what a Save stores, kept off the window so they can be exercised
/// without a UI runtime.</summary>
internal static class LanguageRow
{
    /// <summary>The offered languages in menu order, and the item the row opens on. With nothing stored the
    /// row opens on <paramref name="running"/>, the language this launch picked from Windows. A stored tag
    /// opens on the listed language it selects at startup (<see cref="Catalog.Resolve"/>): <c>zh-CN</c>,
    /// <c>zh-SG</c> and any case of <c>zh-Hans</c> open on Simplified Chinese, and <c>en</c> in any case on
    /// English. Any other stored tag, such as the pseudolocale or a tag from a newer build, gets one more item
    /// showing the raw tag, and the row opens on it.</summary>
    internal static (IReadOnlyList<LanguageChoice> Choices, LanguageChoice Opened) Choices(string? stored, string running)
    {
        var choices = Catalog.Languages.Select(l => new LanguageChoice(l.DisplayName, l.Tag)).ToList();
        if (string.IsNullOrWhiteSpace(stored))
            return (choices, choices.FirstOrDefault(c => c.Tag == running) ?? choices[0]);
        string resolved = Catalog.Resolve(stored);
        var listed = resolved == Catalog.English
            ? (string.Equals(stored, Catalog.English, StringComparison.OrdinalIgnoreCase) ? choices[0] : null)
            : choices.FirstOrDefault(c => c.Tag == resolved);
        if (listed is not null) return (choices, listed);
        var raw = new LanguageChoice(stored, stored);
        choices.Add(raw);
        return (choices, raw);
    }

    /// <summary>What a Save stores: null when the row still shows the item it opened on, so a launch that
    /// follows Windows keeps following it; otherwise the picked item's tag, English included, since a stored
    /// choice is what stops the app following Windows.</summary>
    internal static string? Stored(LanguageChoice? picked, LanguageChoice opened) =>
        picked is null || picked == opened ? null : picked.Tag;
}

/// <summary>
/// Settings, code-built so it needs no extra XAML (inherits the app theme, like the rest of the dialogs).
/// The cards: the language (applied at the next start), the game folder (an editable path — paste it, or Browse — validated against a real GF2 install
/// before it's accepted), 3DMigoto (the host ini keys a player flips without learning the ini), GPU skinning
/// (the game setting some mods need, and whether to ask about it) and Support (one-click Copy diagnostics).
/// Returns the new game folder if changed, and the other settings as closed.
/// </summary>
public sealed class SettingsWindow : Window
{
    // Fallback pointer for the rare case the validator returns no specific reason; normally the real problem
    // (a non-GF2 layout, a missing exe) is shown instead so the message never just repeats the folder the
    // user picked.
    private static string WrongFolderHint => Strings.WrongFolderHint;

    private readonly string _currentGameDir;
    private readonly HostSettings _currentHost;
    private string? _result;
    private readonly CheckBox _huntingHud, _showWarnings, _overlayInfo, _gpuSkinning, _askGpuSkinning;
    private readonly ComboBox _languageBox;
    private readonly LanguageChoice _languageOpened;
    // The language tag to store, set on a committed close; null leaves the stored choice as it is.
    private string? _committedLanguage;
    // The GPU skinning switch and the ask box as they stood on a committed close.
    private bool? _committedGpu;
    private bool? _committedAskGpu;
    // Set by the Close button just before Close(); the ONLY thing that makes the Closing handler validate and
    // commit. Every other close reason (X, Esc, Alt+F4, owner/OS shutdown) leaves it false = discard-and-close.
    private bool _commitRequested;
    // The switches as they stood on a committed close; null on a cancel, which hands back what came in.
    private HostSettings? _committedHost;
    private readonly TextBox _gameBox;
    private readonly TextBlock _pickError;
    private readonly Func<string> _buildDiagnostics;

    private SettingsWindow(string gameDir, HostSettings host, GpuSkinningStatus gpu, bool askGpu, bool? gpuSetTo,
        string? storedLanguage, Func<string> buildDiagnostics)
    {
        _currentGameDir = gameDir;
        _currentHost = host;
        _buildDiagnostics = buildDiagnostics;

        Title = Strings.SettingsTitle;
        Width = 540;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        // The popup background IS the panel colour (no nested card) — the window chrome is the separation.
        Background = Res("HudPanelBrush") ?? Brushes.Transparent;

        // ── Language ──────────────────────────────────────────────────────────
        // Read once at startup, so a change applies at the next start; the caller offers the restart.
        var (languages, opened) = LanguageRow.Choices(storedLanguage, Catalog.CurrentTag);
        _languageOpened = opened;
        _languageBox = new ComboBox { ItemsSource = languages, SelectedItem = opened, MinWidth = 200 };
        var languageCard = Card(Strings.SettingsLanguageLabel, LeftRow(_languageBox), Sub(Strings.SettingsLanguageHint));

        // ── Game folder ───────────────────────────────────────────────────────
        // Editable path: paste a folder in, or Browse fills it. Validated on close (and on Browse).
        // The game path is the root (the folder holding GF2_Exilium.exe) — the one canonical value everywhere.
        _gameBox = new TextBox { Text = gameDir, Watermark = Strings.GameFolderWatermark, VerticalAlignment = VerticalAlignment.Center };
        _pickError = new TextBlock { Foreground = Res("HudErrorBrush") ?? Brush.Parse("#E5484D"), FontSize = 12, IsVisible = false, TextWrapping = TextWrapping.Wrap };
        // Clear a stale "wrong folder" error the moment the path is edited — the next close/validate re-checks it.
        _gameBox.TextChanged += (_, _) => _pickError.IsVisible = false;
        var browse = Secondary(Strings.BrowseButton);
        browse.Click += async (_, _) => await PickGameFolder();
        var gameRow = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        browse.Margin = new Thickness(8, 0, 0, 0);
        gameRow.Children.Add(browse);
        gameRow.Children.Add(_gameBox);   // fills the remaining width
        var gameCard = Card(Strings.GameFolderCard, gameRow, _pickError);

        // ── 3DMigoto ──────────────────────────────────────────────────────────
        // Written into the host's d3dx.ini on Close; the running host picks them up on its next F10.
        _huntingHud = Check(Strings.HuntingHudLabel, host.HuntingHud, Strings.HuntingHudHint);
        _showWarnings = Check(Strings.ShowWarningsLabel, host.ShowWarnings, Strings.ShowWarningsHint);
        _overlayInfo = Check(Strings.OverlayInfoLabel, host.OverlayInfo, Strings.OverlayInfoHint);
        var hostCard = Card("3DMigoto", _huntingHud, _showWarnings, _overlayInfo, Sub(Strings.MigotoCardNote));

        // ── GPU skinning ──────────────────────────────────────────────────────
        // The one game setting DollMI changes, on Close like the rest. Off when the setting can't be read.
        _gpuSkinning = Check(Strings.UseGpuLabel, gpu.State == GpuSkinningState.On, Strings.UseGpuHint);
        _gpuSkinning.IsEnabled = gpu.State != GpuSkinningState.Unknown;
        _askGpuSkinning = Check(Strings.AskGpuLabel, askGpu, Strings.AskGpuHint);
        var gpuCard = Card(Strings.GpuCard, _gpuSkinning, _askGpuSkinning);
        string? gpuNote = gpu.State switch
        {
            GpuSkinningState.Unknown => gpu.Problem,
            GpuSkinningState.Off when gpuSetTo == true => Strings.GpuTurnedOffOutside,
            _ => null,
        };
        if (gpuNote is not null)
            ((StackPanel)gpuCard.Child!).Children.Insert(1, new TextBlock
            {
                Text = gpuNote, TextWrapping = TextWrapping.Wrap, FontSize = 12,
                Foreground = Res("HudAmberBrush") ?? Brushes.Orange,
            });
        _gpuIn = gpu.State;

        // ── Support ───────────────────────────────────────────────────────────
        var copyDiag = Secondary(Strings.CopyDiagnosticsButton);
        copyDiag.Click += async (_, _) => await CopyDiagnostics();
        var supportCard = Card(Strings.SupportCard, Sub(Strings.SupportNote), LeftRow(copyDiag));

        var close = Primary(Strings.CloseButton);
        close.IsDefault = true;
        // The Close button is the ONLY committing route: it flags the intent, then closes. A changed-but-invalid
        // path keeps the dialog open with the inline error (below). Enter (IsDefault) rides the same click.
        close.Click += (_, _) => { _commitRequested = true; Close(); };
        // Esc = Cancel, the title-bar X's twin: discard the pending edit and close, never validate — so a bad
        // path can never trap the user. Routed explicitly (not a hidden IsCancel button) to force the cancel branch.
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { _commitRequested = false; Close(); }
        };
        // The Close button COMMITS (validate; stay open on an invalid changed path). Every other close reason —
        // the X, Esc, Alt+F4, an owner/app/OS shutdown — CANCELS: discard the pending edit and close
        // unconditionally. Reset the flag first so a commit that stays open leaves a following X/Esc on cancel.
        Closing += (_, e) =>
        {
            bool commit = _commitRequested;
            _commitRequested = false;
            if (commit)
            {
                if (!TryAcceptGame()) e.Cancel = true;
                else
                {
                    _committedHost = HostFromSwitches();
                    _committedAskGpu = _askGpuSkinning.IsChecked == true;
                    _committedLanguage = LanguageRow.Stored(_languageBox.SelectedItem as LanguageChoice, _languageOpened);
                    if (_gpuIn != GpuSkinningState.Unknown) _committedGpu = _gpuSkinning.IsChecked == true;
                }
            }
            else _result = null;
        };

        // The Close row sits below the scrolling cards, so it shows however tall the cards grow past the cap.
        var footer = new StackPanel
        {
            Margin = new Thickness(20, 0, 20, 14),
            Spacing = 10,
            Children =
            {
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { close },
                },
                // A quiet name + version line at the very bottom (dim, secondary) — no update link, no data row.
                new TextBlock
                {
                    Text = Strings.VersionLine(AppVersion.Current),
                    FontSize = 11,
                    Foreground = Res("HudSubtextBrush") ?? Brushes.Gray,
                    HorizontalAlignment = HorizontalAlignment.Center,
                },
            },
        };
        DockPanel.SetDock(footer, Dock.Bottom);

        var cards = new StackPanel
        {
            Margin = new Thickness(20, 20, 20, 14),
            Spacing = 14,
            Children = { languageCard, gameCard, hostCard, gpuCard, supportCard },
        };

        Content = new DockPanel
        {
            Children =
            {
                footer,
                new ScrollViewer
                {
                    HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                    Content = cards,
                },
            },
        };
    }

    /// <summary>The tallest the window may grow on <paramref name="owner"/>'s screen: its working area less
    /// room for the title bar, so the window fits that screen and the cards scroll past it. Null when the
    /// screen can't be read, which leaves the window uncapped.</summary>
    private static double? HeightCap(Window owner) =>
        owner.Screens.ScreenFromVisual(owner) is { } screen
            ? screen.WorkingArea.Height / screen.Scaling - 80
            : null;

    /// <summary>Validate the typed game folder before closing: unchanged or empty closes with no change; a
    /// changed path must resolve to a real GF2 install (Browse already fills a resolved path; this guards a
    /// manual paste). On success <see cref="_result"/> carries the resolved root back to the caller.</summary>
    private bool TryAcceptGame()
    {
        var typed = _gameBox.Text?.Trim() ?? "";
        if (typed.Length == 0) { _result = null; return true; }
        // Unchanged path = no change to accept: close WITHOUT re-validating, so a folder that is momentarily
        // unreadable can't refuse to let the dialog close. Only a CHANGED path is validated (below).
        static string NormDir(string? p) => (p ?? "").Trim().TrimEnd('/', '\\');   // a cosmetic trailing separator isn't a change
        if (string.Equals(NormDir(typed), NormDir(_currentGameDir), StringComparison.OrdinalIgnoreCase)) { _result = null; return true; }
        var (valid, problem) = GameLocator.ValidateDetailed(typed);   // resolves any accepted path to the game root
        if (valid is null)
        {
            _pickError.Text = problem ?? WrongFolderHint;
            _pickError.IsVisible = true;
            return false;
        }
        // Return the resolved root; null when it's the same install (no change).
        _result = !string.Equals(valid, _currentGameDir, StringComparison.OrdinalIgnoreCase) ? valid : null;
        return true;
    }

    private async Task CopyDiagnostics()
    {
        if (GetTopLevel(this)?.Clipboard is { } cb)
            await cb.SetTextAsync(_buildDiagnostics());
    }

    private async Task PickGameFolder()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Strings.LocateGamePickerTitle,
            AllowMultiple = false,
        });
        var path = picked.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrEmpty(path)) return;

        var (valid, problem) = GameLocator.ValidateDetailed(path);
        if (valid is not null)
        {
            _gameBox.Text = valid;   // the resolved game root
            _pickError.IsVisible = false;
        }
        else
        {
            // The specific reason (wrong layout, missing exe), plus the folder the dialog handed back — so a
            // pick that still can't be read shows what it actually was, not a generic hint.
            _pickError.Text = Strings.PickedFolder(problem ?? WrongFolderHint, path);
            _pickError.IsVisible = true;
        }
    }

    // ── theme + layout helpers ────────────────────────────────────────────────

    private static ISolidColorBrush? Res(string key) =>
        Application.Current?.TryFindResource(key, out var r) == true && r is ISolidColorBrush b ? b : null;

    /// <summary>One HUD card: an accent header over its content, panelled to sit on the popup.</summary>
    private static Border Card(string header, params Control[] body)
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock
        {
            Text = header, FontWeight = FontWeight.SemiBold, FontSize = 13,
            Foreground = Res("HudAccentBrush") ?? Brushes.LightGreen,
        });
        foreach (var c in body) panel.Children.Add(c);
        return new Border
        {
            Background = Res("HudPanelAltBrush") ?? Brushes.Transparent,
            BorderBrush = Res("HudBorderBrush") ?? Brushes.Gray,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(16),
            Child = panel,
        };
    }

    /// <summary>A left-aligned row for a card's action button(s) (buttons default to stretch otherwise).</summary>
    private static Control LeftRow(params Control[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 0) };
        foreach (var c in children) row.Children.Add(c);
        return row;
    }

    private static TextBlock Sub(string t) => new() { Text = t, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Res("HudSubtextBrush") ?? Brushes.Gray };

    /// <summary>A labelled switch with its one-line explanation under the label.</summary>
    private static CheckBox Check(string label, bool value, string explanation) => new()
    {
        IsChecked = value,
        Content = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = label, Foreground = Res("HudTextBrush") ?? Brushes.White },
                Sub(explanation),
            },
        },
    };

    /// <summary>The host settings as the switches stand.</summary>
    private HostSettings HostFromSwitches() => new()
    {
        HuntingHud = _huntingHud.IsChecked == true,
        ShowWarnings = _showWarnings.IsChecked == true,
        OverlayInfo = _overlayInfo.IsChecked == true,
    };

    private static Button Primary(string content)
    {
        var b = new Button { Content = content, Padding = new Thickness(16, 6) };
        b.Classes.Add("primary");
        return b;
    }

    private static Button Secondary(string content) => new() { Content = content, Padding = new Thickness(12, 6) };

    /// <summary>The GPU skinning setting as Settings opened on.</summary>
    private readonly GpuSkinningState _gpuIn;

    /// <summary>Show Settings modally. The game folder comes back only when changed and validated; the other
    /// settings come back as the switches stand on a commit, and as they went in on a cancel (the GPU skinning
    /// switch as null: nothing to change).</summary>
    public static async Task<SettingsResult> Show(Window owner, string gameDir, HostSettings host,
        GpuSkinningStatus gpu, bool askGpu, bool? gpuSetTo, string? storedLanguage, Func<string> buildDiagnostics)
    {
        // Result is carried on the instance (set by the Closing commit), not by the Close() argument, so the
        // title-bar X and the Close button return the SAME thing.
        var window = new SettingsWindow(gameDir, host, gpu, askGpu, gpuSetTo, storedLanguage, buildDiagnostics);
        if (HeightCap(owner) is { } cap) window.MaxHeight = cap;
        await window.ShowDialog(owner);
        return new SettingsResult(window._result, window._committedHost ?? host, window._committedGpu,
            window._committedAskGpu ?? askGpu, window._committedLanguage);
    }
}
