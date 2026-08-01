using System;
using System.IO;
using System.Text.Json;
using DollMI.Core.Apply;

namespace DollMI.Core;

/// <summary>
/// The user's remembered game folder, persisted at <c>&lt;data&gt;/app_config.json</c>. Lives in Core (not a
/// front-end) so the remembered pick has one home. Best-effort — a missing/corrupt file just means "nothing
/// remembered".
/// </summary>
public sealed class GameSettings
{
    /// <summary>The game root (the folder holding <c>GF2_Exilium.exe</c>), or null if never set.</summary>
    public string? GameDir { get; set; }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
    };

    private static string FilePath(string dataDir) => Path.Combine(dataDir, "app_config.json");

    public static GameSettings Load(string dataDir)
    {
        try
        {
            string p = FilePath(dataDir);
            if (File.Exists(p))
                return JsonSerializer.Deserialize<GameSettings>(File.ReadAllText(p), JsonOpts) ?? new GameSettings();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return new GameSettings();
    }

    /// <summary>The outcome of a <see cref="Save"/>. When <see cref="Persisted"/> is false the pick still holds
    /// for the current session (the caller keeps it in memory), but it won't survive a relaunch — the
    /// <see cref="Error"/> carries the path + remedy to surface instead of promising durable state.</summary>
    public readonly record struct SaveResult(bool Persisted, string? Error);

    /// <summary>Persist the remembered folder atomically (same-dir temp + replace, so a torn write never leaves
    /// a half-written config) and report whether it actually reached disk. A write failure is NOT swallowed:
    /// it returns <see cref="SaveResult.Persisted"/> false with a plain-language remedy so the front-end can
    /// stop announcing durable state the next launch would forget.</summary>
    public SaveResult Save(string dataDir)
    {
        string path = FilePath(dataDir);
        string tmp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(dataDir);
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOpts));
            File.Move(tmp, path, overwrite: true);
            return new SaveResult(true, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* best-effort temp cleanup */ }
            return new SaveResult(false,
                $"couldn't save the remembered game folder to '{path}' ({e.Message}). It's set for this session " +
                "only; make the data folder writable (not full or read-only) for it to stick across launches.");
        }
    }

    /// <summary>Resolve the real-use layout preferring the remembered pick over auto-detect: a validated saved
    /// folder wins, else Core's env/auto-detect (<see cref="LoaderPaths.Resolve()"/>).</summary>
    public static LoaderPaths ResolveRemembered()
    {
        var bootstrap = LoaderPaths.Resolve();
        string? game = GameLocator.Validate(Load(bootstrap.DataDir).GameDir) ?? bootstrap.GameDir;
        return new LoaderPaths { GameDir = game ?? "", DataDir = bootstrap.DataDir };
    }
}
