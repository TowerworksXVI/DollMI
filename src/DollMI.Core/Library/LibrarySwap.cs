using System;
using System.IO;

namespace DollMI.Core.Library;

/// <summary>
/// The staged copy that lands an imported mod in the library: the source is copied to a working directory
/// first and only then moved into place, so a read never sees a half-copied mod folder.
///
/// <para>The working directory sits <b>outside</b> the mods folder, in a <c>.dollmi-swap</c> sibling beside
/// it. That placement is load-bearing: the host's configuration includes the mods folder recursively and
/// excludes only names under the disabled prefix, so anything staged inside it would be picked up by the host
/// mid-copy. The final step is a single same-volume <see cref="Directory.Move"/>, which either happened or
/// didn't — there is no half-committed state to reason about.</para>
///
/// <para><see cref="Recover"/> discards whatever the working directory holds. A staged copy found there is an
/// import that never completed, and the user's own source folder or zip is still where it was, so nothing is
/// lost by dropping it. Callers run recovery under the loader lock at the start of a mutating library op.</para>
/// </summary>
internal static class LibrarySwap
{
    /// <summary>The working directory's name, beside the mods folder rather than inside it.</summary>
    internal const string WorkingFolder = ".dollmi-swap";

    /// <summary>Copy <paramref name="srcDir"/> into the working directory, then move it into
    /// <c>&lt;destRoot&gt;/&lt;destName&gt;</c>. Refuses when that destination is already taken: the folder
    /// there may be a different mod under the same name, and nothing here can tell which one to keep. Returns
    /// the final destination path. Runs under the caller's loader lock.</summary>
    public static string Commit(string destRoot, string srcDir, string destName)
    {
        Directory.CreateDirectory(destRoot);
        string dest = Path.Combine(destRoot, destName);
        if (Directory.Exists(dest))
            throw new InvalidOperationException(
                $"Library swap for '{destName}' refused: a folder by that name is already there.");

        if (WorkingRootFor(destRoot) is not { } working)
            throw new InvalidOperationException(
                $"Library swap for '{destName}' refused: the mods folder has no parent to stage the copy in.");

        Directory.CreateDirectory(working);
        string staging = Path.Combine(working, Guid.NewGuid().ToString("N") + "-" + destName);
        CopyDir(srcDir, staging);   // cross-volume copy is fine here; the move below is same-volume

        try { Directory.Move(staging, dest); }
        catch { TryDeleteDir(staging); throw; }

        return dest;
    }

    /// <summary>Drop everything the working directory holds — each entry is a copy an import never finished,
    /// and the source it was copied from is untouched. Must run under the loader lock. A delete that can't
    /// land is left for the next pass: the leftover sits outside the mods folder, so it is invisible to both
    /// the host and the library either way.</summary>
    public static void Recover(string destRoot)
    {
        if (WorkingRootFor(destRoot) is { } working) TryDeleteDir(working);
    }

    /// <summary>The working directory for a mods folder: a sibling of it, never a child. Null when
    /// <paramref name="destRoot"/> is a volume root and so has no sibling to use.</summary>
    internal static string? WorkingRootFor(string destRoot)
    {
        if (string.IsNullOrWhiteSpace(destRoot)) return null;
        var parent = Directory.GetParent(Path.GetFullPath(destRoot));
        return parent is null ? null : Path.Combine(parent.FullName, WorkingFolder);
    }

    private static void CopyDir(string src, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (string dir in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(dest, Path.GetRelativePath(src, dir)));
        foreach (string file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(dest, Path.GetRelativePath(src, file)), overwrite: true);
    }

    private static void TryDeleteDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { /* best effort */ }
    }
}
