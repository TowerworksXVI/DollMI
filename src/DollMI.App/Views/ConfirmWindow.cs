using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace DollMI.App.Views;

/// <summary>
/// A small modal yes/no confirmation (e.g. before deleting a mod). Code-built so it needs no extra XAML file;
/// it inherits the app theme. Returns true if confirmed, false if cancelled. Enter = confirm, Esc = cancel.
/// The confirm button can be tinted danger-red for a destructive action.
/// </summary>
public sealed class ConfirmWindow : Window
{
    private ConfirmWindow(string title, string message, string confirmLabel, string cancelLabel, bool danger)
    {
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        if (Application.Current?.TryFindResource("HudBgBrush", out var bg) == true && bg is IBrush b)
            Background = b;

        var ok = new Button { Content = confirmLabel, IsDefault = true, Padding = new Thickness(16, 6) };
        var cancel = new Button { Content = cancelLabel, IsCancel = true, Padding = new Thickness(16, 6) };
        if (danger) ok.Foreground = Brush.Parse("#E5484D");
        ok.Click += (_, _) => Close(true);
        cancel.Click += (_, _) => Close(false);

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { cancel, ok },
                },
            },
        };
    }

    /// <summary>Show the confirmation modally over <paramref name="owner"/>; resolves to true if confirmed.</summary>
    public static Task<bool> Show(Window owner, string title, string message,
        string? confirmLabel = null, string? cancelLabel = null, bool danger = false) =>
        new ConfirmWindow(title, message, confirmLabel ?? Strings.ConfirmOk, cancelLabel ?? Strings.CancelButton, danger)
            .ShowDialog<bool>(owner);
}
