using System;
using System.IO;
using System.Text.Json;

namespace DollMI.Core.Library;

/// <summary>
/// The optional metadata file a built mod ships beside its <c>mod.ini</c>. Stock 3DMigoto ignores it, and a
/// hand-made mod has none — so every field is nullable and a card falls back to the folder name. The library
/// only reads it: the mod owns it. The one writer is <see cref="PastedMod"/>, as the author of a mod made from
/// pasted text.
///
/// <para>Read is total: an unreadable or malformed file answers null rather than throwing, because a mod
/// whose metadata can't be parsed is still a mod the host can load, and refusing to show it would hide a
/// working folder behind a parse error.</para>
/// </summary>
public sealed class ModSidecar
{
    /// <summary>The file name, at the root of a mod folder.</summary>
    public const string FileName = "gf2mod.json";

    public string? Name { get; set; }
    public string? Version { get; set; }
    public string? Author { get; set; }
    public string? Description { get; set; }
    public string? Character { get; set; }
    public string? Outfit { get; set; }
    /// <summary>The preview image's file name. Only the name is used: a mod's preview sits at the root of its
    /// own folder, so any directory part a sidecar carries is ignored rather than followed out of it.</summary>
    public string? Preview { get; set; }
    /// <summary>The mod needs the game's GPU skinning on (<c>"requires_gpu_skinning": true</c>). Absent reads as
    /// false: nothing in a mod's own files can show the need reliably, so the author's word is the only
    /// source.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("requires_gpu_skinning")]
    public bool? RequiresGpuSkinning { get; set; }

    /// <summary>The largest sidecar worth reading. Metadata for one mod is a few hundred bytes; anything past
    /// this is not a sidecar, and reading it into memory to find that out is the failure mode to avoid.</summary>
    private const long MaxBytes = 1_000_000;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>The sidecar in <paramref name="modDir"/>, or null when there is none or it can't be read.
    /// Every failure answers null, whatever its kind: this read decides how a card is labelled, never whether
    /// the mod is usable, so no sidecar can take a working folder off the screen.</summary>
    public static ModSidecar? Read(string modDir)
    {
        try
        {
            string path = Path.Combine(modDir, FileName);
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > MaxBytes) return null;
            return JsonSerializer.Deserialize<ModSidecar>(File.ReadAllText(path), JsonOpts);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
