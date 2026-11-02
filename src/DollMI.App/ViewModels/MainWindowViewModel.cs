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
using DollMI.Core.Text;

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
    private static string RecoveryPendingNotice => Strings.RecoveryPendingNotice;

    /// <summary>The startup <see cref="RecoveryPendingNotice"/> is showing and hasn't been superseded yet.</summary>
    private bool _recoveryPending;

    /// <summary>What an unavailable lock means when the app's own data folder can't be written: the lock file
    /// itself has nowhere to live, so nothing is going to finish and release it. Names the move that fixes it
    /// rather than a retry that never will.</summary>
    private static string DataDirUnwritable => Strings.DataDirUnwritable;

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
        _settings = GameSettings.Load(_paths.DataDir);
        HostSettings = _settings.Host;
        _dates = LibraryDates.Load(_paths.DataDir);
        RefreshGameStatus();
        RefreshHostHealth();
        RefreshGpuSkinning();
        // The host ini ships in the release zip, so an extract-over-old update resets it; writing the
        // remembered settings back at every start is what makes them survive one.
        if (MigotoHost.Apply(HostSettings) is { } problem) ReportError(problem);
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
        GameStatusText = IsGameFound ? _paths.GameDir : Strings.NoGameFolderFound;
        RaiseLaunchGate();
    }

    /// <summary>Everything remembered in <c>app_config.json</c>. One instance, changed in place, because every
    /// save writes the whole file: a fresh object per change would drop the fields it didn't set.</summary>
    private readonly GameSettings _settings;

    /// <summary>The host ini keys the player flips from Settings, as last saved.</summary>
    public HostSettings HostSettings { get; private set; }

    /// <summary>Apply changed host settings: remembered first, then written into the host ini. The ini is what
    /// the running host reads on its next F10, so a change takes effect without a relaunch.</summary>
    public void SetHostSettings(HostSettings settings)
    {
        if (settings == HostSettings) return;
        HostSettings = settings;
        _settings.GameDir = IsGameFound ? _paths.GameDir : null;
        _settings.Host = settings;
        var save = _settings.Save(_paths.DataDir);
        if (MigotoHost.Apply(settings) is { } problem) ReportError(problem);
        else if (!save.Persisted) ReportError(Strings.HostSettingsSessionOnly(save.Error));
        else ShowToast(Strings.HostSettingsApplied);
    }

    /// <summary>The language picked in Settings, or null when the app follows the Windows display language.</summary>
    public string? Language => _settings.Language;

    /// <summary>Remember the language Settings picked; it applies at the next start. True when it was saved
    /// and selects a language other than the one this launch runs in, so a restart has something to
    /// change.</summary>
    public bool SetLanguage(string tag)
    {
        if (string.Equals(tag, _settings.Language, StringComparison.Ordinal)) return false;
        _settings.Language = tag;
        var save = _settings.Save(_paths.DataDir);
        if (!save.Persisted)
        {
            ReportError(Strings.LanguageNotSaved(save.Error));
            return false;
        }
        return Catalog.Resolve(tag) != Catalog.CurrentTag;
    }

    /// <summary>Accept a manually-picked folder only if it's a real GF2 install; remember it and re-render.</summary>
    public void SetGameDir(string path)
    {
        var (valid, problem) = GameLocator.ValidateDetailed(path);
        if (valid is null)
        {
            ReportError(Strings.NotAGameInstall(problem));
            return;
        }
        _paths = new LoaderPaths { GameDir = valid, DataDir = _paths.DataDir };
        _settings.GameDir = valid;
        var save = _settings.Save(_paths.DataDir);
        Notice = null;
        RefreshGameStatus();
        RefreshGpuSkinning();
        ReconcileAndRefresh();
        // The in-memory pick is live either way; only warn when it won't survive a relaunch (don't promise
        // durable state the next launch would forget).
        if (!save.Persisted) ReportError(Strings.GameFolderSessionOnly(save.Error));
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
        ShowToast(message, sticky: true);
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
            ReportError(Strings.CouldntDeleteCause(card.Name, error.Message));
        else if (result.Ok)
            ShowToast(Strings.DeletedFromLibrary(card.Name));
        else if (result.Outcome == ModLibrary.RemoveOutcome.DeleteFailed)
            ReportError(Strings.CouldntDeleteFolder(card.Name, result.Detail));
        else if (result.Outcome == ModLibrary.RemoveOutcome.Duplicate)
            ReportError(Strings.CouldntDeleteCause(card.Name, result.Detail));
        else
            ShowToast(Strings.AlreadyGone(card.Name));
    }

    private CancellationTokenSource? _toastCts;

    /// <summary>How long a confirmation stays up. A failure is <paramref name="sticky"/>: it stays until the
    /// user dismisses it or something newer replaces it — a failure is the text they most need to finish
    /// reading, and the game-folder one runs to three lines.</summary>
    private static readonly TimeSpan ToastDwell = TimeSpan.FromSeconds(4);

    /// <summary>Show a toast: set the message, then auto-clear it after <see cref="ToastDwell"/> unless
    /// <paramref name="sticky"/> (a newer toast cancels the pending clear either way). Runs on the UI thread —
    /// callers are already there (the import/toggle continuations resume on it), so no marshaling is
    /// needed.</summary>
    private async void ShowToast(string message, bool sticky = false)
    {
        Notice = message;
        _toastCts?.Cancel();
        var cts = _toastCts = new CancellationTokenSource();
        if (sticky) return;
        try { await Task.Delay(ToastDwell, cts.Token); }
        catch (TaskCanceledException) { return; }
        if (Notice == message) Notice = null;
    }

    /// <summary>The toast was clicked: it has been read.</summary>
    public void DismissNotice()
    {
        _toastCts?.Cancel();
        Notice = null;
    }

    private string _searchText = "";
    public string SearchText
    {
        get => _searchText;
        set { if (SetProperty(ref _searchText, value)) Refilter(); }
    }

    // ---- sort and character filter ------------------------------------------

    /// <summary>The sort menu, in <see cref="LibrarySort"/> order.</summary>
    public IReadOnlyList<string> SortOptions { get; } =
        new[] { Strings.SortActiveFirst, Strings.SortName, Strings.SortRecentlyAdded, Strings.SortCharacter };

    /// <summary>The chosen sort, as an index into <see cref="SortOptions"/>. Remembered across launches.</summary>
    public int SortIndex
    {
        get => (int)_settings.Sort;
        set
        {
            var sort = Enum.IsDefined(typeof(LibrarySort), value) ? (LibrarySort)value : LibrarySort.ActiveFirst;
            if (sort == _settings.Sort) return;
            _settings.Sort = sort;
            OnPropertyChanged();
            Refilter();
            var save = _settings.Save(_paths.DataDir);
            if (!save.Persisted) ReportError(Strings.SortSessionOnly(save.Error));
        }
    }

    /// <summary>One entry in the character filter: every mod, the mods naming one character, or the mods
    /// naming none.</summary>
    public sealed record CharacterFilter(string Label, string? Character, bool NoCharacter = false)
    {
        public bool Admits(LibraryEntry e) =>
            NoCharacter ? e.Character.Length == 0
            : Character is null || string.Equals(e.Character, Character, StringComparison.OrdinalIgnoreCase);
        public override string ToString() => Label;
    }

    private static readonly CharacterFilter AllCharacters = new(Strings.AllCharacters, null);

    /// <summary>The character filter's choices, rebuilt from the library on every refresh.</summary>
    public ObservableCollection<CharacterFilter> CharacterFilters { get; } = new() { AllCharacters };

    private CharacterFilter _characterFilter = AllCharacters;
    /// <summary>The chosen character filter. Not remembered: a filter left on would hide mods at the next
    /// launch with nothing saying why.</summary>
    public CharacterFilter? SelectedCharacterFilter
    {
        get => _characterFilter;
        set { if (SetProperty(ref _characterFilter, value ?? AllCharacters)) Refilter(); }
    }

    /// <summary>Rebuild the filter's choices from the library, keeping the chosen one while a mod still names
    /// it.</summary>
    private void RebuildCharacterFilters()
    {
        var keep = _characterFilter;
        var options = new List<CharacterFilter> { AllCharacters };
        options.AddRange(LibraryOrder.Characters(_allCards.Select(c => c.Entry)).Select(ch => new CharacterFilter(ch, ch)));
        if (_allCards.Any(c => c.Entry.Character.Length == 0))
            options.Add(new CharacterFilter(Strings.NoCharacter, null, NoCharacter: true));

        CharacterFilters.Clear();
        foreach (var o in options) CharacterFilters.Add(o);
        // Records compare by value, so the same choice rebuilt is found again.
        _characterFilter = options.FirstOrDefault(o => o == keep) ?? AllCharacters;
        OnPropertyChanged(nameof(SelectedCharacterFilter));
    }

    // ---- date added -----------------------------------------------------------

    /// <summary>When each mod was added, for the Recently added sort.</summary>
    private readonly LibraryDates _dates;

    /// <summary>A save of <see cref="_dates"/> has failed and been reported; the next failure stays quiet so
    /// every refresh doesn't repeat it, and a success re-arms the report.</summary>
    private bool _datesSaveReported;

    private void SaveDates()
    {
        if (_dates.Save(_paths.DataDir) is { } problem)
        {
            if (!_datesSaveReported) ReportError(problem);
            _datesSaveReported = true;
        }
        else _datesSaveReported = false;
    }

    /// <summary>Rebuild the card list from the library (the single read the UI renders).</summary>
    private void ReconcileAndRefresh()
    {
        IReadOnlyList<LibraryEntry> entries = new ModLibrary(MigotoHost.ModsDir).Cards();
        if (_dates.Reconcile(entries)) SaveDates();
        string? openKey = DetailsCard?.Key;
        // Unbind the old cards from the view BEFORE disposing their native bitmaps: drop the open drawer,
        // rebuild _allCards, and republish Cards (via Refilter) so nothing on screen still references a card
        // we're about to dispose — Avalonia could otherwise render a freed bitmap in that window. The new cards
        // are freshly constructed, disjoint from the snapshot, so disposing the snapshot after is safe.
        var oldCards = _allCards.ToList();
        DetailsCard = null;
        _allCards.Clear();
        _allCards.AddRange(entries.Select(e => new ModCardVm(e, this)));
        RebuildCharacterFilters();
        Refilter();
        // keep an open drawer pointing at the rebuilt card (or leave it closed if the mod is gone)
        if (openKey is not null) DetailsCard = _allCards.FirstOrDefault(c => c.Key == openKey);
        foreach (var c in oldCards) c.Dispose();

        int active = _allCards.Count(c => c.IsOn);
        StatusLine = _allCards.Count == 0
            ? Strings.StatusNoMods
            : Catalog.Plural(_allCards.Count, Strings.StatusModCount_One(_allCards.Count, active),
                Strings.StatusModCount_Other(_allCards.Count, active));
        OnPropertyChanged(nameof(HasCards));
        OnPropertyChanged(nameof(ShowEmptyHint));
        RaiseGpuWarning();
    }

    private void Refilter()
    {
        string q = _searchText.Trim();
        IEnumerable<ModCardVm> shown = _allCards.Where(c => _characterFilter.Admits(c.Entry));
        if (q.Length > 0)
            shown = shown.Where(c =>
                c.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                c.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase));
        Cards.Clear();
        foreach (var c in LibraryOrder.Sort(shown, c => c.Entry, _settings.Sort, _dates.AddedOf)) Cards.Add(c);
    }

    // ---- import ------------------------------------------------------------

    /// <summary>The tally of one batch import, filled across its passes and summarized in one toast.</summary>
    private sealed class ImportTally
    {
        public readonly List<string> Added = new(), Replaced = new(), Rejected = new(), Notes = new();
        /// <summary>Every mod this batch added or replaced, for the GPU skinning question.</summary>
        public readonly List<LibraryEntry> Landed = new();
        /// <summary>The keys of the mods replaced in the pass that just ran, to date as added now.</summary>
        public readonly List<string> ReplacedKeys = new();
        /// <summary>The paths refused only because their name is taken, with the names they would replace.</summary>
        public readonly List<(string Path, string Key)> Taken = new();
    }

    /// <summary>Import a batch of mods (a folder or a zip each), then re-render. A new mod lands OFF. When some
    /// names are already in the library, <paramref name="askReplace"/> is shown those names once, and a yes
    /// replaces each of them in its current on/off state; a no keeps them as they were. Rejects are summarized
    /// in the notice. When a mod that landed needs GPU skinning and it is off, <paramref name="askGpuSkinning"/>
    /// is shown their names once, after the summary.</summary>
    public async Task ImportFilesAsync(IEnumerable<string> paths, Func<IReadOnlyList<string>, Task<bool>> askReplace,
        Func<IReadOnlyList<string>, Task<GpuSkinningChoice>> askGpuSkinning)
    {
        if (IsBusy) return;
        var files = paths.ToList();
        if (files.Count == 0) return;
        LastError = null;

        var tally = new ImportTally();
        if (!await ImportPassAsync(files, replace: false, tally)) return;

        if (tally.Taken.Count > 0)
        {
            var names = tally.Taken.Select(x => x.Key).ToList();
            if (await askReplace(names))
                await ImportPassAsync(tally.Taken.Select(x => x.Path).ToList(), replace: true, tally);
            else
            {
                string kept = string.Join(CoreStrings.NameSeparator, names);
                tally.Notes.Add(Catalog.Plural(names.Count, Strings.KeptNames_One(kept), Strings.KeptNames_Other(kept)));
            }
        }

        if (tally.Rejected.Count > 0) LastError = string.Join("\n", tally.Rejected);
        if (SummarizeImport(tally) is { } toast) ShowToast(toast);

        if (GpuModsToAskAbout(tally.Landed) is { Count: > 0 } needGpu)
            await ApplyGpuSkinningChoiceAsync(await askGpuSkinning(needGpu));
    }

    /// <summary>The characters the library's mods name, for the paste window's suggestions.</summary>
    public IReadOnlyList<string> LibraryCharacters => LibraryOrder.Characters(_allCards.Select(c => c.Entry));

    /// <summary>Add a mod made from pasted ini text: the text and its name are written as a mod folder in a
    /// throwaway dir, which is then imported like a dropped folder — same gate, lands off, same replace
    /// question when the name is taken. The caller has already checked the text with
    /// <see cref="PastedMod.Problem"/>.</summary>
    public async Task PasteModAsync(string name, string? character, string iniText,
        Func<IReadOnlyList<string>, Task<bool>> askReplace,
        Func<IReadOnlyList<string>, Task<GpuSkinningChoice>> askGpuSkinning)
    {
        if (IsBusy) return;
        string temp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dollmi-paste-" + Guid.NewGuid().ToString("N"));
        try
        {
            string dir;
            try { dir = PastedMod.Write(temp, name, iniText, character); }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
            {
                ReportError(Strings.PasteWriteFailed(name, e.Message));
                return;
            }
            await ImportFilesAsync(new[] { dir }, askReplace, askGpuSkinning);
        }
        finally
        {
            try { if (System.IO.Directory.Exists(temp)) System.IO.Directory.Delete(temp, recursive: true); }
            catch { /* best effort: a leftover in the temp folder is invisible to the library and the host */ }
        }
    }

    /// <summary>One locked import pass over <paramref name="files"/>, adding to <paramref name="tally"/>.
    /// False when the lock couldn't be taken (already reported).</summary>
    private async Task<bool> ImportPassAsync(List<string> files, bool replace, ImportTally tally)
    {
        if (TryLockOrReport() is not { } mutex) return false;
        IsBusy = true;
        try
        {
            await Task.Run(() =>
            {
                var importer = new ModImporter(MigotoHost.ModsDir);
                foreach (var f in files)
                {
                    ModImporter.ImportOutcome o;
                    try { o = importer.Import(f, replace); }
                    catch (Exception e) { tally.Rejected.Add(Strings.ImportFileFailed(System.IO.Path.GetFileName(f), e.Message)); continue; }
                    if (o.Accepted)
                    {
                        (o.Replaced ? tally.Replaced : tally.Added).Add(o.Name ?? o.Key);
                        if (o.Replaced) tally.ReplacedKeys.Add(o.Key);
                        if (o.Entry is { } landed) tally.Landed.Add(landed);
                        // Benign but worth surfacing: files the extractor skipped for a disallowed extension.
                        if (o.Skipped.Count > 0)
                            tally.Notes.Add(Catalog.Plural(o.Skipped.Count,
                                Strings.ImportSkippedFiles_One(o.Name ?? o.Key, o.Skipped.Count),
                                Strings.ImportSkippedFiles_Other(o.Name ?? o.Key, o.Skipped.Count)));
                    }
                    else if (o.NameTaken) tally.Taken.Add((f, o.Key));
                    else tally.Rejected.Add(Strings.CantAdd(o.Name ?? System.IO.Path.GetFileName(f),
                        string.Join(Strings.IssueSeparator, o.Issues)));
                }
            });
            // A replaced mod counts as just added; a new one is dated by its new folder at the refresh below.
            if (tally.ReplacedKeys.Count > 0)
            {
                foreach (var key in tally.ReplacedKeys) _dates.MarkAdded(key, DateTime.UtcNow);
                tally.ReplacedKeys.Clear();
                SaveDates();
            }
        }
        finally
        {
            mutex.Dispose();
            ReconcileAndRefresh();
            IsBusy = false;
        }
        return true;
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
                ? Strings.LockBusy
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

    private static string? SummarizeImport(ImportTally t)
    {
        // slim on the happy path: one clean add or replace is just its name; rejections + notes carry detail
        var parts = new List<string>();
        if (t.Added.Count == 1) parts.Add(Strings.ImportAddedNamed(t.Added[0]));
        else if (t.Added.Count > 1) parts.Add(Strings.ImportAddedCount(t.Added.Count));
        if (t.Replaced.Count == 1) parts.Add(Strings.ImportReplacedNamed(t.Replaced[0]));
        else if (t.Replaced.Count > 1) parts.Add(Strings.ImportReplacedCount(t.Replaced.Count));
        parts.AddRange(t.Rejected);
        parts.AddRange(t.Notes);
        return parts.Count == 0 ? null : string.Join("\n", parts);
    }

    // ---- toggle ------------------------------------------------------------

    /// <summary>Turn a card's mod ON or OFF off-thread, one job at a time, then re-reconcile so the badge
    /// follows real on-disk state. A mod is OFF while its folder name is one the host skips, so the toggle is a
    /// rename — Core owns the naming, this only names the direction.</summary>
    public async Task ToggleAsync(ModCardVm card)
    {
        if (IsBusy || !card.CanToggle) return;
        LastError = null;
        if (TryLockOrReport() is not { } mutex) return;

        IsBusy = true;
        card.IsBusy = true;
        bool deactivating = card.IsOn;
        string? error = null;
        try
        {
            var result = await Task.Run(() => new ModLibrary(MigotoHost.ModsDir).SetEnabled(card.Key, !deactivating));
            // A refused rename comes back as a result, not an exception, and its detail already carries the
            // "close the game" steer for the folder the host is holding open. Reading only the exception
            // would let the badge snap back with nothing said.
            if (!result.Ok) error = ToggleFailed(deactivating, card.Name, result.Detail);
        }
        catch (Exception e)
        {
            error = ToggleFailed(deactivating, card.Name, e.Message);
        }
        finally
        {
            mutex.Dispose();
            ReconcileAndRefresh();
            IsBusy = false;
        }
        if (error is not null) ReportError(error);
    }

    private static string ToggleFailed(bool deactivating, string name, string? reason) =>
        deactivating ? Strings.DeactivateFailed(name, reason) : Strings.ActivateFailed(name, reason);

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
            Mods = _allCards.Select(c => new Diagnostics.ModLine(c.Key, c.DiagnosticsStatus)).ToList(),
            LastError = LastError,
            GpuSkinning = GpuSkinning,
        });
    }
}
