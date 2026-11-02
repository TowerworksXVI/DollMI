using System.Collections.Generic;

namespace DollMI.Core.Library;

/// <summary>The render-state of a library card.</summary>
public enum LibraryStatus
{
    /// <summary>In the library, excluded from the host's mods tree (its folder carries the disabled prefix).</summary>
    Off,
    /// <summary>In the library and loaded by the host.</summary>
    Active,
    /// <summary>More than one folder in the mods tree claims this name — routing is ambiguous, so toggle and
    /// delete are refused until exactly one folder remains (fail closed).</summary>
    Duplicate,
}

/// <summary>
/// One mod the user has added — a transient card built from a folder in the host's mods tree plus whatever
/// the mod's own sidecar names. Not persisted: <see cref="ModLibrary.Cards"/> rebuilds the whole set on
/// demand from the folders themselves, so <see cref="Enabled"/> and <see cref="Status"/> always reflect what
/// the host will actually load.
/// </summary>
public sealed class LibraryEntry
{
    /// <summary>Mod identity: the folder name with the disabled prefix stripped, so a mod keeps one identity
    /// across a toggle.</summary>
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Author { get; set; } = "";
    public string Description { get; set; } = "";
    public string Character { get; set; } = "";
    public string Outfit { get; set; } = "";

    /// <summary>Absolute path to a preview image, or "" if the mod shipped none.</summary>
    public string Preview { get; set; } = "";

    /// <summary>The mod's sidecar says it needs the game's GPU skinning on.</summary>
    public bool RequiresGpuSkinning { get; set; }

    /// <summary>The mod's folder in the host's mods tree — the name of which carries its on/off state.</summary>
    public string ModDir { get; set; } = "";

    public bool Enabled { get; set; }
    public LibraryStatus Status { get; set; } = LibraryStatus.Off;

    /// <summary>When <see cref="LibraryStatus.Duplicate"/>: the folder paths that all claim this key — named
    /// so the user can delete all but one. Empty otherwise.</summary>
    public List<string> DuplicateFolders { get; set; } = new();
}
