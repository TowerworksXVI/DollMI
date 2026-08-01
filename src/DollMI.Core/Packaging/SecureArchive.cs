using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace DollMI.Core.Packaging;

/// <summary>Raised when a package is refused as unusable-as-is (zip-slip, symlink, entry/size caps,
/// suspicious compression ratio). Distinct from a genuine I/O error so the importer/UI can show "this mod was
/// refused" with the reason rather than treating it as a bug.</summary>
public sealed class PackageRejectedException : Exception
{
    public PackageRejectedException(string message) : base(message) { }
}

/// <summary>Tunable extraction caps. The parameter exists so tests (and any future policy) can vary them
/// without weakening the shipped defaults.</summary>
public sealed record ArchiveLimits(
    int MaxEntries = 4000,
    long MaxTotalUncompressed = 800L * 1024 * 1024,   // 800 MB
    int MaxRatio = 200,                                // declared uncompressed/compressed, files > RatioFloor
    long RatioFloor = 1 << 20)                         // only ratio-check files larger than 1 MB
{
    public static readonly ArchiveLimits Default = new();
}

/// <summary>
/// Safely extracts an untrusted mod zip. A mod arrives from GameBanana/Nexus/Discord, so every entry is
/// hostile until proven benign: reject path traversal (zip-slip), absolute paths and symlinks; cap entry
/// count and total uncompressed size; gate obviously bomb-like compression ratios; and write only the
/// known-good extensions.
///
/// The hard size guarantee is the <b>streaming byte budget</b> in <see cref="ExtractEntry"/>: it counts
/// the bytes it actually inflates and aborts the moment the running total crosses the cap. This does not
/// trust the archive's declared uncompressed size (a crafted zip can lie about it) — the declared-ratio test
/// here is only a cheap early gate on top of it. Disallowed-extension entries are skipped <i>without
/// inflating</i>, so a bomb hidden in one is never expanded. Extract to a throwaway directory; a rejection
/// mid-stream can leave a partial tree behind.
/// </summary>
public static class SecureArchive
{
    /// <summary>The only extensions written on extract (others are skipped, and the skipped list is reported
    /// so a package carrying unexpected files can be flagged rather than silently trimmed). This is what a
    /// 3DMigoto mod folder is made of: the <c>mod.ini</c> that declares the overrides, the buffer and index
    /// data it swaps in, the textures it draws with, and the metadata files beside them. Nothing executable
    /// is ever written — a mod is data the host reads, never code this app runs.</summary>
    public static readonly IReadOnlySet<string> AllowedExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".ini",                                                   // mod.ini — the override declarations
            ".buf", ".ib", ".vb", ".fmt",                             // vertex/index buffers and their layout
            ".hlsl", ".hlsli",                                        // shader overrides a mod may ship
            ".dds", ".png", ".jpg", ".jpeg", ".tga", ".bmp", ".webp", // textures + preview image
            ".json", ".txt", ".md",                                   // metadata / credits / readme
        };

    /// <summary>What an extract produced: the relative paths written, and the entries skipped for a
    /// disallowed extension (surfaced rather than silently dropped, so the importer can flag a package
    /// carrying unexpected files).</summary>
    public readonly record struct ExtractResult(IReadOnlyList<string> Written, IReadOnlyList<string> Skipped);

    public static ExtractResult Extract(string archivePath, string destDir, ArchiveLimits? limits = null)
    {
        var lim = limits ?? ArchiveLimits.Default;
        string destFull = Path.GetFullPath(destDir);
        Directory.CreateDirectory(destFull);

        // Only zip is supported. Sniff the magic first so a dropped 7z/rar gets a clear "re-save as .zip"
        // instead of a confusing "not a valid zip". Zip is the only extraction backend on purpose: adding a
        // second one drags more untrusted-parser surface into the importer, the highest-scrutiny path (the
        // current 7z libraries also carry an open advisory).
        if (NonZipArchiveKind(archivePath) is { } kind)
            throw new PackageRejectedException(
                $"{kind} archives aren't supported. Re-save the mod as a .zip.");

        ZipArchive zip;
        try { zip = ZipFile.OpenRead(archivePath); }
        catch (InvalidDataException e) { throw new PackageRejectedException($"not a valid zip archive: {e.Message}"); }

        using (zip)
        {
            if (zip.Entries.Count > lim.MaxEntries)
                throw new PackageRejectedException(
                    $"too many entries ({zip.Entries.Count} > {lim.MaxEntries}); possible zip bomb");

            var written = new List<string>();
            var skipped = new List<string>();
            long total = 0;

            foreach (var entry in zip.Entries)
            {
                if (entry.Name.Length == 0) continue;          // directory entry
                if (IsMacResourceFork(entry.FullName)) continue;
                if (IsSymlink(entry))
                    throw new PackageRejectedException($"symlink entries are not allowed: {entry.FullName}");

                string target = ResolveWithinDest(destFull, entry.FullName);

                if (!AllowedExtensions.Contains(Path.GetExtension(entry.FullName)))
                {
                    skipped.Add(entry.FullName);               // not an allowed type → never inflate it
                    continue;
                }

                // Cheap early gate: a >1 MB file whose declared inflate/deflate ratio is absurd is a bomb
                // tell. The streaming cap below is the real guarantee (declared sizes can be forged).
                if (entry.CompressedLength > 0 && entry.Length > lim.RatioFloor &&
                    entry.Length / entry.CompressedLength > lim.MaxRatio)
                    throw new PackageRejectedException(
                        $"suspicious compression ratio in '{entry.FullName}' (possible zip bomb)");

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                total = ExtractEntry(entry, target, total, lim);
                written.Add(Path.GetRelativePath(destFull, target));
            }

            return new ExtractResult(written, skipped);
        }
    }

    /// <summary>Inflate one entry to <paramref name="target"/>, counting real bytes against the running
    /// <paramref name="total"/>; abort (and delete the partial file) the instant the cap is crossed.</summary>
    private static long ExtractEntry(ZipArchiveEntry entry, string target, long total, ArchiveLimits lim)
    {
        bool overLimit = false;
        using (var src = entry.Open())
        using (var dst = File.Create(target))
        {
            var buffer = new byte[81920];
            int read;
            while ((read = src.Read(buffer, 0, buffer.Length)) > 0)
            {
                total += read;
                if (total > lim.MaxTotalUncompressed) { overLimit = true; break; }
                dst.Write(buffer, 0, read);
            }
        }   // streams closed before any delete so the file isn't locked

        if (overLimit)
        {
            try { File.Delete(target); } catch { /* best-effort; caller extracts to a throwaway dir */ }
            throw new PackageRejectedException(
                $"package exceeds {lim.MaxTotalUncompressed / (1024 * 1024)} MB uncompressed (possible zip bomb)");
        }
        return total;
    }

    /// <summary>Resolve <paramref name="entryName"/> under <paramref name="destFull"/>, rejecting anything
    /// that escapes it — <c>..</c> traversal, an absolute path, or a drive/UNC root (zip-slip).</summary>
    private static string ResolveWithinDest(string destFull, string entryName)
    {
        if (string.IsNullOrWhiteSpace(entryName))
            throw new PackageRejectedException("empty entry name");

        string combined = Path.GetFullPath(Path.Combine(destFull, entryName));
        string prefix = destFull.EndsWith(Path.DirectorySeparatorChar)
            ? destFull
            : destFull + Path.DirectorySeparatorChar;
        if (!combined.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new PackageRejectedException($"entry path escapes the package directory (zip-slip): {entryName}");
        return combined;
    }

    /// <summary>If the file's magic identifies a known non-zip archive, the friendly name of that format
    /// (for the "re-save as .zip" message); null if it looks like a zip (starts with <c>PK</c>) or is
    /// unknown (let the zip reader produce the specific error). Peeks only the first few bytes.</summary>
    private static string? NonZipArchiveKind(string path)
    {
        var sig = new byte[6];
        int n;
        try
        {
            using var fs = File.OpenRead(path);
            n = fs.Read(sig, 0, sig.Length);
        }
        catch (IOException) { return null; }

        if (Starts(sig, n, 0x50, 0x4B)) return null;                       // "PK" → a zip; proceed
        if (Starts(sig, n, 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C)) return "7z";
        if (Starts(sig, n, 0x52, 0x61, 0x72, 0x21)) return "RAR";         // "Rar!"
        if (Starts(sig, n, 0x1F, 0x8B)) return "gzip";
        return null;                                                       // unknown → the zip reader reports it
    }

    private static bool Starts(byte[] buf, int len, params byte[] magic)
    {
        if (len < magic.Length) return false;
        for (int i = 0; i < magic.Length; i++)
            if (buf[i] != magic[i]) return false;
        return true;
    }

    /// <summary>True if the entry sits under the <c>__MACOSX</c> root macOS adds when it zips a folder. Those
    /// entries are resource forks of the real files, and some carry allowed extensions, so they would both land
    /// in the mod and give the archive a second top-level folder — which is what stops a single-folder zip from
    /// being unwrapped to the mod inside it. Dropped without a word: the user never put them there and there is
    /// nothing for them to do about it.</summary>
    private static bool IsMacResourceFork(string entryName)
    {
        const string root = "__MACOSX";
        string n = entryName.Replace('\\', '/');
        return n.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True if the entry is a Unix symlink — its type bits (high 16 of the external attributes,
    /// set when the zip was made on a Unix host) are <c>S_IFLNK</c>.</summary>
    private static bool IsSymlink(ZipArchiveEntry entry)
    {
        const int S_IFMT = 0xF000, S_IFLNK = 0xA000;
        int unixMode = (int)(entry.ExternalAttributes >> 16);
        return (unixMode & S_IFMT) == S_IFLNK;
    }
}
