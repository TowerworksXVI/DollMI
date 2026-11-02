using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DollMI.App.ViewModels;

namespace DollMI.App.Views;

/// <summary>
/// The question asked when mods need GPU skinning and it is off: turn it on, not now, or don't ask again.
/// Code-built like <see cref="ConfirmWindow"/>. Enter turns it on; Esc and the title-bar X are "Not now".
/// </summary>
public sealed class GpuSkinningPrompt : Window
{
    private GpuSkinningPrompt(IReadOnlyList<string> names)
    {
        Title = Strings.GpuPromptTitle;
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        if (Application.Current?.TryFindResource("HudBgBrush", out var bg) == true && bg is IBrush b)
            Background = b;

        string who = names.Count == 1
            ? Strings.GpuPromptOne(names[0])
            : Strings.GpuPromptMany(names.Count, MainWindow.Quoted(names));
        string body = Strings.GpuPromptQuestion(who);

        var turnOn = new Button { Content = Strings.GpuTurnOn, IsDefault = true, Padding = new Thickness(16, 6) };
        var notNow = new Button { Content = Strings.GpuNotNow, IsCancel = true, Padding = new Thickness(16, 6) };
        var never = new Button { Content = Strings.GpuDontAskAgain, Padding = new Thickness(16, 6) };
        turnOn.Classes.Add("primary");
        turnOn.Click += (_, _) => Close(GpuSkinningChoice.TurnOn);
        notNow.Click += (_, _) => Close(GpuSkinningChoice.NotNow);
        never.Click += (_, _) => Close(GpuSkinningChoice.DontAskAgain);

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap },
                new DockPanel
                {
                    LastChildFill = false,
                    Children = { never, Right(notNow, turnOn) },
                },
            },
        };
    }

    private static StackPanel Right(params Control[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        DockPanel.SetDock(row, Dock.Right);
        foreach (var b in buttons) row.Children.Add(b);
        return row;
    }

    /// <summary>Ask modally over <paramref name="owner"/> about the mods named. Closing the window any other
    /// way answers "Not now".</summary>
    public static async Task<GpuSkinningChoice> Show(Window owner, IReadOnlyList<string> names)
    {
        var answer = await new GpuSkinningPrompt(names).ShowDialog<GpuSkinningChoice?>(owner);
        return answer ?? GpuSkinningChoice.NotNow;
    }
}
