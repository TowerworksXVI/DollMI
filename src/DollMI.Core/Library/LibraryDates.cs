using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace DollMI.Core.Library;

/// <summary>
/// When each mod was added to the library, persisted at <c>&lt;data&gt;/library.json</c> beside the settings.
/// Nothing on disk records this honestly once a folder has been copied, so the app keeps its own record and
/// never writes it into a mod's sidecar, which the mod owns.
///
/// <para>A mod with no record yet is dated by its folder's creation time and recorded from then on. That
/// covers the library as it stood before this record existed and any mod dropped in by hand, and it is the
/// right answer for an import too, whose folder is created as it lands. A replace dates the mod now: the user
/// just brought in the new version.</para>
///
/// <para>Load is best-effort like <see cref="GameSettings"/>: a missing or unreadable file reads as empty and
/// every mod is re-dated from its folder.</para>
/// </summary>
public sealed class LibraryDates
{
    /// <summary>The file name, in the app's data folder.</summary>
    public const string FileName = "library.json";

    private readonly Dictionary<string, DateTime> _added = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Stored
    {
        public Dictionary<string, DateTime> Added { get; set; } = new();
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
    };

    private static string FilePath(string dataDir) => Path.Combine(dataDir, FileName);

    public static LibraryDates Load(string dataDir)
    {
        var dates = new LibraryDates();
        try
        {
            string p = FilePath(dataDir);
            if (File.Exists(p) && JsonSerializer.Deserialize<Stored>(File.ReadAllText(p), JsonOpts) is { } s)
                foreach (var (key, utc) in s.Added) dates._added[key] = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return dates;
    }

    /// <summary>When the mod with this key was added (UTC), or <see cref="DateTime.MinValue"/> when it has no
    /// record.</summary>
    public DateTime AddedOf(string key) => _added.TryGetValue(key, out var utc) ? utc : DateTime.MinValue;

    /// <summary>Date the mod with this key as added at <paramref name="utc"/>, replacing any earlier record.</summary>
    public void MarkAdded(string key, DateTime utc) => _added[key] = utc;

    /// <summary>Bring the record in line with the library: a mod with no record is dated by its folder's
    /// creation time, and a record no mod claims any more is dropped, so a mod deleted and added again is
    /// dated afresh. A folder whose creation time can't be read stays unrecorded, sorting last for now, and
    /// is tried again at the next reconcile rather than recorded with a made-up date. True when anything
    /// changed.</summary>
    public bool Reconcile(IEnumerable<LibraryEntry> cards)
    {
        bool changed = false;
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in cards)
        {
            present.Add(card.Key);
            if (_added.ContainsKey(card.Key) || FolderCreated(card.ModDir) is not { } created) continue;
            _added[card.Key] = created;
            changed = true;
        }
        foreach (var gone in _added.Keys.Where(k => !present.Contains(k)).ToList())
        {
            _added.Remove(gone);
            changed = true;
        }
        return changed;
    }

    /// <summary>The folder's creation time, or null when it can't be read. A missing folder answers null too:
    /// the platform call reports one as created in 1601 rather than failing.</summary>
    private static DateTime? FolderCreated(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.GetCreationTimeUtc(dir) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Persist atomically (same-dir temp + replace). Returns null on success, else a plain-language
    /// line naming the file and the remedy; the dates still hold for this session either way.</summary>
    public string? Save(string dataDir)
    {
        string path = FilePath(dataDir);
        string tmp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(dataDir);
            var stored = new Stored { Added = _added.ToDictionary(kv => kv.Key, kv => kv.Value) };
            File.WriteAllText(tmp, JsonSerializer.Serialize(stored, JsonOpts));
            File.Move(tmp, path, overwrite: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* best-effort temp cleanup */ }
            return CoreStrings.DatesSaveFailed(path, e.Message);
        }
    }
}
