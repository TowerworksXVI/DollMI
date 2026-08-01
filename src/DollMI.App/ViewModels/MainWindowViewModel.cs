using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using DollMI.Core;
using DollMI.Core.Apply;
using DollMI.Core.Library;
using DollMI.Core.Migoto;

namespace DollMI.App.ViewModels;

/// <summary>
/// The single-window orchestrator. Resolves the game location (auto-detect + a remembered manual pick), shows
/// the library the bundled host's <c>Mods\</c> folder holds, and drives import/toggle/delete through
/// <see cref="ModImporter"/> / <see cref="ModLibrary"/> on a background thread (one job at a time, the window
/// never freezes). A thin front-end: all policy lives in <c>DollMI.Core</c>.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private LoaderPaths _paths;
    private readonly List<ModCardVm> _allCards = new();

    /// <summary>Startup notice shown when another operation held the lock so crash-recovery couldn't run here.
    /// Names a real way to re-check, and is cleared as soon as a locked op successfully starts (that op runs
    /// recovery itself and reconciles after).</summary>
    private const string RecoveryPendingNotice =
        "Another operation is in progress, so a just-added mod may not appear yet. Reopen DollMI once it " +
        "finishes, or activate/deactivate a mod to re-check.";

    /// <summary>The startup <see cref="RecoveryPendingNotice"/> is showing and hasn't been superseded yet.</summary>
    private bool _recoveryPending;

    /// <summary>What an unavailable lock means when the app's own data folder can't be written: the lock file
    /// itself has nowhere to live, so nothing is going to finish and release it. Names the move that fixes it
    /// rather than a retry that never will.</summary>
    private const string DataDirUnwritable =
        "DollMI can't save its settings here. Move the DollMI folder somewhere it can write, not Program Files.";

    /// <summary>Window shutdown: release the last cards' preview bitmaps (the view calls this on close). A
    /// reconcile disposes its own replaced cards inline, AFTER unbinding them from the view; this is only the
    /// final release when the window closes.</summary>
    public void Dispose()
    {
        foreach (var c in _allCards) c.Dispose();
    }

    public MainWindowViewModel()
    {
        _paths = ResolvePaths();
        RefreshGameStatus();
        RefreshHostHealth();
        RecoverInterruptedLibrarySwap();
        ReconcileAndRefresh();
    }

    /// <summary>Startup prelude: discard whatever a crash-interrupted import left staged, BEFORE the first
    /// read-only card build. An import that never finished has no card to lose — the copy is thrown away and
    /// the library reads as it did before. Runs under the loader lock — recovery is a mutation. On lock
    /// contention we can't recover here, so rather than silently skip we surface a recovery-pending note: the
    /// active operation that holds the lock runs recovery itself, and a later refresh/toggle re-runs this
    /// prelude. Best-effort — a failure never blocks the window from opening.</summary>
    private void RecoverInterruptedLibrarySwap()
    {
        try
        {
            using var mutex = LoaderLock.TryAcquire(_paths);
            if (mutex is null)
            {
                // An unwritable data folder fails the lock file itself, which reads as contention but no
                // waiting resolves it — so that case is told apart here and gets the remedy instead.
                if (!WritabilityPreflight.IsDirWritable(_paths.DataDir, out _))
                {
                    Notice = DataDirUnwritable;
                    return;
                }
                // Another operation holds the lock; it owns recovery. Tell the user a card may be missing until
                // it finishes, and name a real way to re-check. Cleared the moment a locked op successfully
                // starts here — that op runs recovery itself.
                Notice = RecoveryPendingNotice;
                _recoveryPending = true;
                return;
            }
            new ModLibrary(MigotoHost.ModsDir).RecoverInterruptedSwaps();
        }
        catch { /* best-effort; the next locked mutation recovers too */ }
    }

    // ---- game location -----------------------------------------------------

    /// <summary>Resolve paths, preferring a remembered manual pick over auto-detect.</summary>
    private static LoaderPaths ResolvePaths() => GameSettings.ResolveRemembered();

    [ObservableProperty] private bool _isGameFound;
    [ObservableProperty] private string _gamePath = "";
    [ObservableProperty] private string _gameStatusText = "";

    private void RefreshGameStatus()
    {
        IsGameFound = !string.IsNullOrEmpty(_paths.GameDir);
        GamePath = _paths.GameDir;
        GameStatusText = IsGameFound ? _paths.GameDir : "No game folder found";
        RaiseLaunchGate();
    }

    /// <summary>Accept a manually-picked folder only if it's a real GF2 install; remember it and re-render.</summary>
    public void SetGameDir(string path)
    {
        var (valid, problem) = GameLocator.ValidateDetailed(path);
        if (valid is null)
        {
            ShowToast($"Not a GF2 install. {problem}");
            return;
        }
        _paths = new LoaderPaths { GameDir = valid, DataDir = _paths.DataDir };
        var save = new GameSettings { GameDir = valid }.Save(_paths.DataDir);
        Notice = null;
        RefreshGameStatus();
        ReconcileAndRefresh();
        // The in-memory pick is live either way; only warn when it won't survive a relaunch (don't promise
        // durable state the next launch would forget).
        if (!save.Persisted) ReportError($"Game folder set for this session. {save.Error}");
    }

    // ---- library -----------------------------------------------------------

    /// <summary>The visible cards (the search-filtered view of the library).</summary>
    public ObservableCollection<ModCardVm> Cards { get; } = new();

    public bool HasCards => _allCards.Count > 0;

    /// <summary>The last operation failure. Nothing binds it — the failure itself is reported on the toast as
    /// it happens; this keeps the text for the diagnostics snapshot, which is where a user pastes it from.</summary>
    public string? LastError { get; private set; }

    /// <summary>Report an operation failure: keep it for diagnostics and put it on the toast, the app's one
    /// transient message surface.</summary>
    private void ReportError(string message)
    {
        LastError = message;
        ShowToast(message);
    }

    /// <summary>"Add mod…" is offered only when no job is running.</summary>
    public bool CanAddMod => !IsBusy;

    /// <summary>Show the empty-library hint only when the library is genuinely empty.</summary>
    public bool ShowEmptyHint => !HasCards;

    [ObservableProperty] private bool _isBusy;

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanAddMod));
        // A library job stages files the host reads, so Launch is off for its duration too.
        RaiseLaunchGate();
    }
    [ObservableProperty] private string? _notice;
    [ObservableProperty] private string _statusLine = "";

    /// <summary>The card whose details drawer is open, or null. Bound directly by the drawer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailsOpen))]
    private ModCardVm? _detailsCard;

    public bool IsDetailsOpen => DetailsCard is not null;

    public void ShowDetails(ModCardVm card) => DetailsCard = card;
    public void CloseDetails() => DetailsCard = null;

    /// <summary>Remove a mod from the library (deletes its folder). Runs off-thread under the loader
    /// lock, and reports the real outcome: a delete that fails is surfaced (the card legitimately reappears on
    /// the refresh), never announced as success.</summary>
    public async Task RemoveFromLibraryAsync(ModCardVm card)
    {
        if (IsBusy || !card.CanRemove) return;
        LastError = null;
        if (TryLockOrReport() is not { } mutex) return;
        IsBusy = true;
        ModLibrary.RemoveResult result = default;
        Exception? error = null;
        try { result = await Task.Run(() => new ModLibrary(MigotoHost.ModsDir).Remove(card.Key)); }
        catch (Exception e) { error = e; }
        finally
        {
            mutex.Dispose();
            CloseDetails();
            ReconcileAndRefresh();
            IsBusy = false;
        }

        if (error is not null)
            ReportError($"Couldn't delete {card.Name}. {error.Message}");
        else if (result.Ok)
            ShowToast($"Deleted {card.Name} from the library.");
        else if (result.Outcome == ModLibrary.RemoveOutcome.DeleteFailed)
            ReportError($"Couldn't delete {card.Name}. Its folder could not be deleted. {result.Detail}");
        else if (result.Outcome == ModLibrary.RemoveOutcome.Duplicate)
            ReportError($"Couldn't delete {card.Name}. {result.Detail}");
        else
            ShowToast($"{card.Name} was already gone from the library.");
    }

    private CancellationTokenSource? _toastCts;

    /// <summary>Show a transient toast: set the message, then auto-clear it after a few seconds (a newer
    /// toast cancels the pending clear). Runs on the UI thread — callers are already there (the import/toggle
    /// continuations resume on it), so no marshaling is needed.</summary>
    private async void ShowToast(string message)
    {
        Notice = message;
        _toastCts?.Cancel();
        var cts = _toastCts = new CancellationTokenSource();
        try { await Task.Delay(TimeSpan.FromSeconds(4), cts.Token); }
        catch (TaskCanceledException) { return; }
        if (Notice == message) Notice = null;
    }

    private string _searchText = "";
    public string SearchText
    {
        get => _searchText;
        set { if (SetProperty(ref _searchText, value)) Refilter(); }
    }

    /// <summary>Rebuild the card list from the library (the single read the UI renders).</summary>
    private void ReconcileAndRefresh()
    {
        IReadOnlyList<LibraryEntry> entries = new ModLibrary(MigotoHost.ModsDir).Cards();
        string? openKey = DetailsCard?.Key;
        // Unbind the old cards from the view BEFORE disposing their native bitmaps: drop the open drawer,
        // rebuild _allCards, and republish Cards (via Refilter) so nothing on screen still references a card
        // we're about to dispose — Avalonia could otherwise render a freed bitmap in that window. The new cards
        // are freshly constructed, disjoint from the snapshot, so disposing the snapshot after is safe.
        var oldCards = _allCards.ToList();
        DetailsCard = null;
        _allCards.Clear();
        _allCards.AddRange(entries.Select(e => new ModCardVm(e, this)));
        Refilter();
        // keep an open drawer pointing at the rebuilt card (or leave it closed if the mod is gone)
        if (openKey is not null) DetailsCard = _allCards.FirstOrDefault(c => c.Key == openKey);
        foreach (var c in oldCards) c.Dispose();

        int active = _allCards.Count(c => c.IsOn);
        StatusLine = _allCards.Count == 0
            ? "No mods yet"
            : $"{_allCards.Count} mod{(_allCards.Count == 1 ? "" : "s")} · {active} active";
        OnPropertyChanged(nameof(HasCards));
        OnPropertyChanged(nameof(ShowEmptyHint));
    }

    private void Refilter()
    {
        string q = _searchText.Trim();
        IEnumerable<ModCardVm> shown = _allCards;
        if (q.Length > 0)
            shown = _allCards.Where(c =>
                c.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                c.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase));
        Cards.Clear();
        foreach (var c in shown) Cards.Add(c);
    }

    // ---- import ------------------------------------------------------------

    /// <summary>Import one dropped/browsed path (off-thread); a convenience over <see cref="ImportFilesAsync"/>.</summary>
    public Task ImportDroppedAsync(string path) => ImportFilesAsync(new[] { path });

    /// <summary>Import a batch of mods (a folder or a zip each), then re-render. Each lands OFF; rejects are
    /// summarized in the notice.</summary>
    public async Task ImportFilesAsync(IEnumerable<string> paths)
    {
        if (IsBusy) return;
        var files = paths.ToList();
        if (files.Count == 0) return;
        LastError = null;
        if (TryLockOrReport() is not { } mutex) return;

        IsBusy = true;
        var accepted = new List<string>();
        var rejected = new List<string>();
        var notes = new List<string>();
        try
        {
            await Task.Run(() =>
            {
                var importer = new ModImporter(MigotoHost.ModsDir);
                foreach (var f in files)
                {
                    ModImporter.ImportOutcome o;
                    try { o = importer.Import(f); }
                    catch (Exception e) { rejected.Add($"{System.IO.Path.GetFileName(f)}: {e.Message}"); continue; }
                    if (o.Accepted)
                    {
                        accepted.Add(o.Name ?? o.Key);
                        // Benign but worth surfacing: files the extractor skipped for a disallowed extension.
                        if (o.Skipped.Count > 0)
                            notes.Add($"{o.Name ?? o.Key}: skipped {o.Skipped.Count} unexpected file(s).");
                    }
                    else rejected.Add($"Can't add {o.Name ?? System.IO.Path.GetFileName(f)}. {string.Join("; ", o.Issues)}");
                }
            });
        }
        finally
        {
            mutex.Dispose();
            ReconcileAndRefresh();
            IsBusy = false;
        }

        if (rejected.Count > 0) LastError = string.Join("\n", rejected);
        if (SummarizeImport(accepted, rejected, notes) is { } toast) ShowToast(toast);
    }

    /// <summary>Take the cross-process lock for a mutating op, or surface a busy message and return null.
    /// <see cref="IsBusy"/> serialises jobs within this app; the lock additionally excludes a second process
    /// from racing the same library.</summary>
    private LoaderLock? TryLockOrReport()
    {
        var mutex = LoaderLock.TryAcquire(_paths);
        if (mutex is null)
            // An unwritable data folder fails the lock file itself. That is not contention, and "try again"
            // would be advice that never comes good, so the writability read decides which message this is.
            ReportError(WritabilityPreflight.IsDirWritable(_paths.DataDir, out _)
                ? "Another operation is in progress. Try again in a moment."
                : DataDirUnwritable);
        else if (_recoveryPending)
        {
            // The lock is free now — the startup "recovery pending" contention is over. This op runs recovery
            // itself and reconciles after, so clear that stale notice.
            _recoveryPending = false;
            if (Notice == RecoveryPendingNotice) Notice = null;
        }
        return mutex;
    }

    private static string? SummarizeImport(List<string> accepted, List<string> rejected, List<string> notes)
    {
        // slim on the happy path: one clean add is just its name; rejections + skip notes carry their detail
        if (accepted.Count == 1 && rejected.Count == 0 && notes.Count == 0) return $"Added {accepted[0]}.";
        var parts = new List<string>();
        if (accepted.Count > 0) parts.Add($"Added {accepted.Count} mods.");
        parts.AddRange(rejected);
        parts.AddRange(notes);
        return parts.Count == 0 ? null : string.Join("\n", parts);
    }

    // ---- toggle ------------------------------------------------------------

    /// <summary>Turn a card's mod ON or OFF off-thread, one job at a time, then re-reconcile so the badge
    /// follows real on-disk state. A mod is OFF while its folder carries the host's <c>DISABLED_</c> prefix, so
    /// the toggle is a rename — Core owns the prefix, this only names the direction.</summary>
    public async Task ToggleAsync(ModCardVm card)
    {
        if (IsBusy || !card.CanToggle) return;
        LastError = null;
        if (TryLockOrReport() is not { } mutex) return;

        IsBusy = true;
        card.IsBusy = true;
        bool deactivating = card.IsOn;
        string failed = $"Couldn't {(deactivating ? "deactivate" : "activate")} {card.Name}.";
        string? error = null;
        try
        {
            var result = await Task.Run(() => new ModLibrary(MigotoHost.ModsDir).SetEnabled(card.Key, !deactivating));
            // A refused rename comes back as a result, not an exception, and its detail already carries the
            // "close the game" steer for the folder the host is holding open. Reading only the exception
            // would let the badge snap back with nothing said.
            if (!result.Ok) error = $"{failed} {result.Detail}";
        }
        catch (Exception e)
        {
            error = $"{failed} {e.Message}";
        }
        finally
        {
            mutex.Dispose();
            ReconcileAndRefresh();
            IsBusy = false;
        }
        if (error is not null) ReportError(error);
    }

    // ---- diagnostics snapshot (one-click copy) ------------------------------------------------------------

    /// <summary>Build the redacted, paste-ready diagnostics snapshot — app version, install kind, the mod list
    /// with states, the last error, and the environment facts that explain most failures. Redaction of
    /// usernames/profile paths lives in Core (<see cref="Diagnostics"/>). Cheap reads only.</summary>
    public string BuildDiagnostics()
    {
        string installKind = "not located";
        if (IsGameFound)
        {
            // A null Resolve means the exe wasn't found at all — report that, don't let `?.ViaSteam == true`
            // swallow null into a misleading "Direct".
            installKind = GameLauncher.Resolve(_paths.GameDir) is { } launch
                ? (launch.ViaSteam ? "Steam" : "Direct")
                : "not found";
        }
        return Diagnostics.BuildSnapshot(new Diagnostics.Input
        {
            AppVersion = AppVersion.Current,
            InstallKind = installKind,
            Elevated = WritabilityPreflight.IsElevated(),
            // The app's own data folder is where every write it makes lands, and it is readable whether or
            // not the game was located.
            DataDirWritable = WritabilityPreflight.IsDirWritable(_paths.DataDir, out _),
            Host = MigotoHost.Check(),
            Mods = _allCards.Select(c => new Diagnostics.ModLine(c.Key, c.StatusText)).ToList(),
            LastError = LastError,
        });
    }
}
