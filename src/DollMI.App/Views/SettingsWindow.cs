using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DollMI.Core;

namespace DollMI.App.Views;

/// <summary>
/// Settings, code-built so it needs no extra XAML (inherits the app theme, like the rest of the dialogs).
/// The cards: the game folder (an editable path — paste it, or Browse — validated against a real GF2 install
/// before it's accepted) and Support (one-click Copy diagnostics). Returns the new game folder if changed,
/// else null.
/// </summary>
public sealed class SettingsWindow : Window
{
    // Fallback pointer for the rare case the validator returns no specific reason; normally the real problem
    // (a non-GF2 layout, a missing exe) is shown instead so the message never just repeats the folder the
    // user picked.
    private const string WrongFolderHint = "Select the folder that contains GF2_Exilium.exe.";

    private readonly string _currentGameDir;
    private string? _result;
    // Set by the Close button just before Close(); the ONLY thing that makes the Closing handler validate and
    // commit. Every other close reason (X, Esc, Alt+F4, owner/OS shutdown) leaves it false = discard-and-close.
    private bool _commitRequested;
    private readonly TextBox _gameBox;
    private readonly TextBlock _pickError;
    private readonly Func<string> _buildDiagnostics;

    private SettingsWindow(string gameDir, Func<string> buildDiagnostics)
    {
        _currentGameDir = gameDir;
        _buildDiagnostics = buildDiagnostics;

        Title = "Settings";
        Width = 540;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 780;            // cap tall content on small screens; the body scrolls past the cap
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        // The popup background IS the panel colour (no nested card) — the window chrome is the separation.
        Background = Res("HudPanelBrush") ?? Brushes.Transparent;

        // ── Game folder ───────────────────────────────────────────────────────
        // Editable path: paste a folder in, or Browse fills it. Validated on close (and on Browse).
        // The game path is the root (the folder holding GF2_Exilium.exe) — the one canonical value everywhere.
        _gameBox = new TextBox { Text = gameDir, Watermark = "Paste or Browse to the game folder", VerticalAlignment = VerticalAlignment.Center };
        _pickError = new TextBlock { Foreground = Res("HudErrorBrush") ?? Brush.Parse("#E5484D"), FontSize = 12, IsVisible = false, TextWrapping = TextWrapping.Wrap };
        // Clear a stale "wrong folder" error the moment the path is edited — the next close/validate re-checks it.
        _gameBox.TextChanged += (_, _) => _pickError.IsVisible = false;
        var browse = Secondary("Browse…");
        browse.Click += async (_, _) => await PickGameFolder();
        var gameRow = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        browse.Margin = new Thickness(8, 0, 0, 0);
        gameRow.Children.Add(browse);
        gameRow.Children.Add(_gameBox);   // fills the remaining width
        var gameCard = Card("Game folder", gameRow, _pickError);

        // ── Support ───────────────────────────────────────────────────────────
        var copyDiag = Secondary("Copy diagnostics");
        copyDiag.Click += async (_, _) => await CopyDiagnostics();
        var supportCard = Card("Support",
            Sub("Copies a redacted summary to paste into a help thread. No account name or personal paths."),
            LeftRow(copyDiag));

        var close = Primary("Close");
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
            if (commit) { if (!TryAcceptGame()) e.Cancel = true; }
            else _result = null;
        };

        var stack = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 14,
            Children =
            {
                gameCard, supportCard,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { close },
                },
                // A quiet name + version line at the very bottom (dim, secondary) — no update link, no data row.
                new TextBlock
                {
                    Text = $"DollMI {AppVersion.Current}",
                    FontSize = 11,
                    Foreground = Res("HudSubtextBrush") ?? Brushes.Gray,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 0),
                },
            },
        };

        Content = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = stack,
        };
    }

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
            Title = "Locate the GIRLS' FRONTLINE 2 install folder",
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
            _pickError.Text = $"{problem ?? WrongFolderHint}\nPicked: {path}";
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

    private static Button Primary(string content)
    {
        var b = new Button { Content = content, Padding = new Thickness(16, 6) };
        b.Classes.Add("primary");
        return b;
    }

    private static Button Secondary(string content) => new() { Content = content, Padding = new Thickness(12, 6) };

    /// <summary>Show Settings modally; resolves to the new (validated) game folder if changed, else null.</summary>
    public static async Task<string?> Show(Window owner, string gameDir, Func<string> buildDiagnostics)
    {
        // Result is carried on the instance (set by the Closing commit), not by the Close() argument, so the
        // title-bar X and the Close button return the SAME thing.
        var window = new SettingsWindow(gameDir, buildDiagnostics);
        await window.ShowDialog(owner);
        return window._result;
    }
}
