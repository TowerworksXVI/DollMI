using System;
using System.IO;
using System.Linq;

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
/// <para>A replace sets the old mod folder aside in the working directory before the new one moves in, so
/// the working directory can hold a user's only copy of a mod. <see cref="Recover"/> therefore moves a
/// set-aside folder back when no folder in the library claims its mod (the replace died before the new one
/// landed), and discards it when one does. Everything else there is a staged copy an import never finished;
/// the user's own source folder or zip is still where it was, so nothing is lost by dropping it. Callers run
/// recovery under the loader lock at the start of a mutating library op.</para>
/// </summary>
internal static class LibrarySwap
{
    /// <summary>The working directory's name, beside the mods folder rather than inside it.</summary>
    internal const string WorkingFolder = ".dollmi-swap";

    /// <summary>The name prefix of a working-directory entry that holds a replaced mod's old folder, under
    /// its original name: <c>retired-&lt;guid&gt;\&lt;folder&gt;</c>.</summary>
    internal const string RetiredPrefix = "retired-";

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

        string staging = Stage(working, srcDir, destName);

        try { Directory.Move(staging, dest); }
        catch { TryDeleteDir(staging); throw; }

        return dest;
    }

    /// <summary>Replace the mod folder <paramref name="existingDir"/> with a copy of <paramref name="srcDir"/>
    /// named <paramref name="destName"/>. The copy is staged first; the old folder is then set aside in the
    /// working directory, the copy moved in, and the old folder deleted. A failed move-in puts the old folder
    /// back before rethrowing, and a crash between the two moves is undone by <see cref="Recover"/>, so the
    /// library always holds the old mod or the new one. Returns the final destination path. Runs under the
    /// caller's loader lock.</summary>
    public static string Replace(string destRoot, string srcDir, string existingDir, string destName)
    {
        string dest = Path.Combine(destRoot, destName);
        bool sameName = string.Equals(Path.GetFullPath(existingDir), Path.GetFullPath(dest),
            StringComparison.OrdinalIgnoreCase);
        if (!sameName && Directory.Exists(dest))
            throw new InvalidOperationException(
                $"Library swap for '{destName}' refused: a folder by that name is already there.");

        if (WorkingRootFor(destRoot) is not { } working)
            throw new InvalidOperationException(
                $"Library swap for '{destName}' refused: the mods folder has no parent to stage the copy in.");

        string staging = Stage(working, srcDir, destName);

        string retiredRoot = Path.Combine(working, RetiredPrefix + Guid.NewGuid().ToString("N"));
        string retired = Path.Combine(retiredRoot, Path.GetFileName(existingDir));
        try
        {
            Directory.CreateDirectory(retiredRoot);
            Directory.Move(existingDir, retired);
        }
        catch { TryDeleteDir(staging); TryDeleteDir(retiredRoot); throw; }

        try { Directory.Move(staging, dest); }
        catch
        {
            // Put the old mod back where it was; if even that fails, Recover moves it back on the next op.
            try { Directory.Move(retired, existingDir); TryDeleteDir(retiredRoot); } catch { }
            TryDeleteDir(staging);
            throw;
        }

        TryDeleteDir(retiredRoot);
        return dest;
    }

    /// <summary>Copy <paramref name="srcDir"/> into a fresh staging folder inside <paramref name="working"/>.</summary>
    private static string Stage(string working, string srcDir, string destName)
    {
        Directory.CreateDirectory(working);
        string staging = Path.Combine(working, Guid.NewGuid().ToString("N") + "-" + destName);
        CopyDir(srcDir, staging);   // cross-volume copy is fine here; the moves after are same-volume
        return staging;
    }

    /// <summary>Settle what an interrupted op left in the working directory. A replaced mod's old folder goes
    /// back into the library when nothing there claims its mod, and is discarded when something does; every
    /// other entry is a copy an import never finished, and is discarded. Must run under the loader lock. A
    /// move or delete that can't land is left for the next pass: the leftover sits outside the mods folder, so
    /// it is invisible to both the host and the library either way.</summary>
    public static void Recover(string destRoot)
    {
        if (WorkingRootFor(destRoot) is not { } working || !Directory.Exists(working)) return;

        bool keep = false;
        foreach (string entry in SafeDirs(working))
        {
            if (!Path.GetFileName(entry).StartsWith(RetiredPrefix, StringComparison.Ordinal)) continue;
            foreach (string old in SafeDirs(entry))
            {
                string name = Path.GetFileName(old);
                string key = ModLibrary.KeyOf(name);
                bool claimed = SafeDirs(destRoot).Any(d =>
                    string.Equals(ModLibrary.KeyOf(Path.GetFileName(d)), key, StringComparison.OrdinalIgnoreCase));
                if (claimed) continue;
                try
                {
                    Directory.CreateDirectory(destRoot);
                    Directory.Move(old, Path.Combine(destRoot, name));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { keep = true; }
            }
        }

        // A set-aside folder that could not go back is the user's only copy, so the working directory stays
        // until a later pass returns it.
        if (!keep) TryDeleteDir(working);
        else foreach (string entry in SafeDirs(working))
            if (!Path.GetFileName(entry).StartsWith(RetiredPrefix, StringComparison.Ordinal)) TryDeleteDir(entry);
    }

    private static string[] SafeDirs(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.GetDirectories(dir) : Array.Empty<string>(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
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
