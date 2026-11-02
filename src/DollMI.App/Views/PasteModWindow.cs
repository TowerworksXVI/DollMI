using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DollMI.Core.Library;

namespace DollMI.App.Views;

/// <summary>
/// Paste mod… — a name, an optional character, and the mod's ini text. Code-built like
/// <see cref="ConfirmWindow"/>. Add checks the text (<see cref="PastedMod.Problem"/>) and stays open with the
/// reason when it can't make a mod; Cancel, Esc and the title-bar X close with nothing added.
/// </summary>
public sealed class PasteModWindow : Window
{
    /// <summary>What the user entered, once Add accepted it.</summary>
    public sealed record Result(string Name, string? Character, string IniText);

    private readonly TextBox _name;
    private readonly AutoCompleteBox _character;
    private readonly TextBox _ini;
    private readonly TextBlock _error;

    private PasteModWindow(IEnumerable<string> characters)
    {
        Title = Strings.PasteTitle;
        Width = 560;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        if (Application.Current?.TryFindResource("HudBgBrush", out var bg) == true && bg is IBrush b)
            Background = b;

        _name = new TextBox { Watermark = Strings.PasteNameWatermark };
        _character = new AutoCompleteBox
        {
            Watermark = Strings.PasteCharacterWatermark,
            ItemsSource = characters,
            FilterMode = AutoCompleteFilterMode.ContainsOrdinal,
        };
        _ini = new TextBox
        {
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.NoWrap,
            Height = 260,
            FontFamily = new FontFamily("Cascadia Mono,Consolas,monospace"),
            FontSize = 12,
            Watermark = "[TextureOverrideExample]\nhash = 0123abcd\nhandling = skip",
        };
        _error = new TextBlock
        {
            Foreground = Brush.Parse("#E5484D"),
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
        };
        _name.TextChanged += (_, _) => _error.IsVisible = false;
        _ini.TextChanged += (_, _) => _error.IsVisible = false;

        var add = new Button { Content = Strings.PasteAddButton, Padding = new Thickness(16, 6) };
        var cancel = new Button { Content = Strings.CancelButton, IsCancel = true, Padding = new Thickness(16, 6) };
        add.Classes.Add("primary");
        add.Click += (_, _) => TryAdd();
        cancel.Click += (_, _) => Close(null);
        // Enter belongs to the ini box (a new line), so Add is a click or Ctrl+Enter, never a bare Enter.
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { TryAdd(); e.Handled = true; }
        };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 6,
            Children =
            {
                Label(Strings.PasteNameLabel), _name,
                Label(Strings.PasteCharacterLabel), _character,
                Label(Strings.PasteIniLabel), _ini,
                new TextBlock
                {
                    Text = Strings.PasteOffNote,
                    FontSize = 11,
                    Opacity = 0.7,
                    TextWrapping = TextWrapping.Wrap,
                },
                _error,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 10, 0, 0),
                    Children = { cancel, add },
                },
            },
        };
    }

    private static TextBlock Label(string text) =>
        new() { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) };

    private void TryAdd()
    {
        string name = _name.Text ?? "", ini = _ini.Text ?? "";
        if (PastedMod.Problem(name, ini) is { } problem)
        {
            _error.Text = problem;
            _error.IsVisible = true;
            return;
        }
        Close(new Result(name.Trim(), string.IsNullOrWhiteSpace(_character.Text) ? null : _character.Text.Trim(), ini));
    }

    /// <summary>Show the window modally over <paramref name="owner"/>; resolves to what was entered, or null
    /// when it was cancelled. <paramref name="characters"/> are offered as the character field's suggestions.</summary>
    public static Task<Result?> Show(Window owner, IEnumerable<string> characters) =>
        new PasteModWindow(characters).ShowDialog<Result?>(owner);
}
