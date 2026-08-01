using System;
using System.IO;

namespace DollMI.Core.Apply;

/// <summary>
/// A cross-process mutex over one install's writable state, held for the duration of a mutating operation
/// (import / toggle / delete). It is an exclusive lock on a <c>&lt;data&gt;/loader.lock</c> file — the second
/// caller fails fast rather than racing the library folder.
/// </summary>
public sealed class LoaderLock : IDisposable
{
    private FileStream? _fs;

    private LoaderLock(FileStream fs) => _fs = fs;

    /// <summary>Take the exclusive lock, or return null if another process already holds it. Best-effort on
    /// the directory create; the exclusive open (<see cref="FileShare.None"/>) is the actual gate.</summary>
    public static LoaderLock? TryAcquire(LoaderPaths paths)
    {
        try
        {
            Directory.CreateDirectory(paths.DataDir);
            var fs = new FileStream(Path.Combine(paths.DataDir, "loader.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return new LoaderLock(fs);
        }
        catch (IOException) { return null; }               // already held by another process
        catch (UnauthorizedAccessException) { return null; }
    }

    public void Dispose()
    {
        _fs?.Dispose();
        _fs = null;
    }
}
