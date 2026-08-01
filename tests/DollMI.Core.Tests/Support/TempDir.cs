using System;
using System.IO;

namespace DollMI.Core.Tests.Support;

/// <summary>
/// A throwaway temp directory for the filesystem tests — synthetic trees only, no real game data is
/// ever touched or shipped. Each instance owns its own dir and deletes it on <see cref="Dispose"/>.
/// </summary>
internal sealed class TempDir : IDisposable
{
    public string Root { get; }

    public TempDir()
    {
        // No Random/Date in tests; the per-test temp name comes from a Guid the OS gives us.
        Root = Path.Combine(Path.GetTempPath(), "dollmi-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string At(string rel) => Path.Combine(Root, rel);

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch { /* best effort */ }
    }
}
