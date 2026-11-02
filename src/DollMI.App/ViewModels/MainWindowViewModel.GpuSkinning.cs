using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DollMI.Core;
using DollMI.Core.Text;

namespace DollMI.App.ViewModels;

/// <summary>The answers to the question asked when a mod needs GPU skinning and it is off.</summary>
public enum GpuSkinningChoice { TurnOn, NotNow, DontAskAgain }

/// <summary>
/// The game's GPU skinning setting, which mods marked <c>requires_gpu_skinning</c> in their sidecar need on.
/// Adding such a mod while it is off asks once; while any active mod needs it and it is off, the status bar
/// says so and clicking that asks again. "Don't ask again" ends both, for players who manage the setting some
/// other way; a marked mod's details drawer keeps its own line either way.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private GpuSkinningStatus _gpuSkinning = new(GpuSkinningState.Unknown, null);

    /// <summary>The setting as last read from the game folder.</summary>
    public GpuSkinningStatus GpuSkinning
    {
        get => _gpuSkinning;
        private set
        {
            if (_gpuSkinning == value) return;
            _gpuSkinning = value;
            OnPropertyChanged();
            RaiseGpuWarning();
        }
    }

    /// <summary>Whether DollMI asks when an added mod needs GPU skinning.</summary>
    public bool AskGpuSkinning => _settings.AskGpuSkinning;

    /// <summary>What DollMI last set GPU skinning to, or null if it never has.</summary>
    public bool? GpuSkinningSetTo => _settings.GpuSkinningSetTo;

    /// <summary>Re-read the setting from the game folder (cheap: one file of about a megabyte).</summary>
    public void RefreshGpuSkinning() => GpuSkinning = Core.GpuSkinning.Read(IsGameFound ? _paths.GameDir : null);

    /// <summary>The active mods that need GPU skinning.</summary>
    private List<ModCardVm> ActiveGpuMods => _allCards.Where(c => c.IsOn && c.Entry.RequiresGpuSkinning).ToList();

    /// <summary>The status-bar warning: GPU skinning is off, an active mod needs it, and the user hasn't
    /// asked to stop hearing about it.</summary>
    public bool ShowGpuWarning =>
        GpuSkinning.State == GpuSkinningState.Off && _settings.AskGpuSkinning && ActiveGpuMods.Count > 0;

    public string GpuWarningText
    {
        get
        {
            int n = ActiveGpuMods.Count;
            return Catalog.Plural(n, Strings.GpuWarning_One, Strings.GpuWarning_Other(n));
        }
    }

    private void RaiseGpuWarning()
    {
        OnPropertyChanged(nameof(ShowGpuWarning));
        OnPropertyChanged(nameof(GpuWarningText));
        foreach (var c in _allCards) c.RaiseGpuSkinning();
    }

    /// <summary>The names to ask about when the status-bar warning is clicked.</summary>
    public IReadOnlyList<string> ActiveGpuModNames => ActiveGpuMods.Select(c => c.Name).ToList();

    /// <summary>After an add: the names of the mods just added or replaced that need GPU skinning, when it is
    /// off and the user still wants to be asked. Empty when there is nothing to ask.</summary>
    private IReadOnlyList<string> GpuModsToAskAbout(IEnumerable<Core.Library.LibraryEntry> added)
    {
        if (!_settings.AskGpuSkinning) return Array.Empty<string>();
        RefreshGpuSkinning();
        if (GpuSkinning.State != GpuSkinningState.Off) return Array.Empty<string>();
        return added.Where(e => e.RequiresGpuSkinning).Select(e => e.Name).ToList();
    }

    /// <summary>Act on the answer to the GPU skinning question.</summary>
    public async Task ApplyGpuSkinningChoiceAsync(GpuSkinningChoice choice)
    {
        switch (choice)
        {
            case GpuSkinningChoice.TurnOn:
                await SetGpuSkinningAsync(true);
                break;
            case GpuSkinningChoice.DontAskAgain:
                SetAskGpuSkinning(false);
                break;
        }
    }

    /// <summary>Remember whether to ask when an added mod needs GPU skinning.</summary>
    public void SetAskGpuSkinning(bool ask)
    {
        if (_settings.AskGpuSkinning == ask) return;
        _settings.AskGpuSkinning = ask;
        RaiseGpuWarning();
        var save = _settings.Save(_paths.DataDir);
        if (!save.Persisted) ReportError(Strings.GpuChoiceSessionOnly(save.Error));
    }

    /// <summary>Turn the game's GPU skinning on or off, backing up the file first; refuses while the game
    /// runs. The result is reported on the toast.</summary>
    public async Task SetGpuSkinningAsync(bool on)
    {
        if (!IsGameFound)
        {
            ReportError(Strings.GpuNoGameFolderToast(on ? CoreStrings.GpuVerbTurnOn : CoreStrings.GpuVerbTurnOff));
            return;
        }
        string game = _paths.GameDir, data = _paths.DataDir;
        string? process = GameLauncher.FindExe(game) is { } exe ? System.IO.Path.GetFileNameWithoutExtension(exe) : null;
        string? problem = await Task.Run(() => Core.GpuSkinning.Set(game, on, data,
            () => process is not null && PidsNamed(process).Count > 0));
        RefreshGpuSkinning();
        if (problem is not null)
        {
            ReportError(problem);
            return;
        }
        _settings.GpuSkinningSetTo = on;
        var save = _settings.Save(_paths.DataDir);
        if (!save.Persisted)
            ReportError(on ? Strings.GpuNowOnSessionOnly(save.Error) : Strings.GpuNowOffSessionOnly(save.Error));
        else ShowToast(on ? Strings.GpuNowOn : Strings.GpuNowOff);
    }
}
