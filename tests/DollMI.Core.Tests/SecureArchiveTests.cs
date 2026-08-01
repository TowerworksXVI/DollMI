using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using DollMI.Core.Packaging;
using DollMI.Core.Tests.Support;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>
/// Defenses for extracting an untrusted mod zip (<see cref="SecureArchive"/>) — synthetic zips built in a
/// throwaway dir, no real packages. Covers the zip-bomb caps (entry count, total-size streaming budget,
/// declared ratio), zip-slip, the extension allowlist, and the macOS resource-fork root.
/// </summary>
public class SecureArchiveTests
{
    // Build a zip at `path` from (entryName → bytes). Optimal compression so the zeros used in the bomb
    // tests deflate hard (high ratio), exercising the gates the way a real bomb would.
    private static void MakeZip(string path, IEnumerable<(string Name, byte[] Data)> entries)
    {
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        foreach (var (name, data) in entries)
        {
            var e = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var s = e.Open();
            s.Write(data, 0, data.Length);
        }
    }

    private static (string, byte[]) Entry(string name, int size) => (name, new byte[size]);
    private static (string, byte[]) Text(string name, string body) =>
        (name, System.Text.Encoding.UTF8.GetBytes(body));

    [Fact]
    public void Extract_RejectsNonZipArchive_WithFriendlyMessage()
    {
        using var tmp = new TempDir();
        string sevenZip = tmp.At("mod.7z");
        File.WriteAllBytes(sevenZip, new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0, 0 });   // 7z magic

        var ex = Assert.Throws<PackageRejectedException>(() => SecureArchive.Extract(sevenZip, tmp.At("out")));
        Assert.Contains("7z", ex.Message);
        Assert.Contains("zip", ex.Message);
    }

    [Fact]
    public void Extract_HappyPath_WritesAllowedFiles()
    {
        using var tmp = new TempDir();
        string zip = tmp.At("mod.zip");
        MakeZip(zip, new[] { Text("mod.ini", "[TextureOverride]"), Entry("textures/jacket.dds", 1024) });

        var result = SecureArchive.Extract(zip, tmp.At("out"));

        Assert.Equal(2, result.Written.Count);
        Assert.Empty(result.Skipped);
        Assert.True(File.Exists(tmp.At("out/mod.ini")));
        Assert.True(File.Exists(tmp.At("out/textures/jacket.dds")));
    }

    [Fact]
    public void Extract_WritesEverythingAMigotoModIsMadeOf_AndNothingExecutable()
    {
        // A mod folder is its ini, the buffers it swaps in, the textures it draws with, any shader it ships,
        // and the metadata beside them. A code file is skipped rather than written — a mod is data the host
        // reads, never something this app or the host runs as a program.
        using var tmp = new TempDir();
        string zip = tmp.At("mod.zip");
        MakeZip(zip, new[]
        {
            Text("mod.ini", "[TextureOverride]"),
            Entry("body_bind.buf", 16), Entry("body_ib.ib", 16), Entry("body_vb0.vb", 16),
            Entry("body.fmt", 16),
            Entry("Skin.hlsl", 16),
            Entry("textures/skin.dds", 16), Entry("preview.png", 16), Entry("shot.webp", 16),
            Text("gf2mod.json", "{}"), Text("credits.txt", "x"), Text("readme.md", "x"),
            Entry("evil.dll", 16), Entry("setup.exe", 16), Entry("run.bat", 16),
        });

        var result = SecureArchive.Extract(zip, tmp.At("out"));

        foreach (var f in new[] { "mod.ini", "body_bind.buf", "body_ib.ib", "body_vb0.vb", "body.fmt",
                                  "Skin.hlsl", "textures/skin.dds", "preview.png", "shot.webp",
                                  "gf2mod.json", "credits.txt", "readme.md" })
            Assert.True(File.Exists(tmp.At("out/" + f)), $"expected {f} to be extracted");
        foreach (var f in new[] { "evil.dll", "setup.exe", "run.bat" })
        {
            Assert.Contains(f, result.Skipped);
            Assert.False(File.Exists(tmp.At("out/" + f)), $"{f} should have been skipped");
        }
    }

    [Fact]
    public void Extract_SkipsDisallowedExtension_WithoutWriting()
    {
        using var tmp = new TempDir();
        string zip = tmp.At("mod.zip");
        MakeZip(zip, new[] { Text("mod.ini", "[x]"), Entry("evil.exe", 16), Entry("nested.zip", 16) });

        var result = SecureArchive.Extract(zip, tmp.At("out"));

        Assert.Single(result.Written);
        Assert.Equal(new[] { "evil.exe", "nested.zip" }, result.Skipped);
        Assert.False(File.Exists(tmp.At("out/evil.exe")));
        Assert.False(File.Exists(tmp.At("out/nested.zip")));
    }

    [Fact]
    public void Extract_SkipsTheMacResourceForkRoot_SoASingleFolderZipStaysSingleFolder()
    {
        // Zipping a folder on macOS adds a __MACOSX tree of resource forks alongside it. Some carry allowed
        // extensions, so without the skip they would land in the mod AND give the archive a second top-level
        // folder, which is what stops the wrapper from being unwrapped to the mod inside it.
        using var tmp = new TempDir();
        string zip = tmp.At("mod.zip");
        MakeZip(zip, new[]
        {
            Text("Cool Jacket/mod.ini", "[TextureOverride]"),
            Text("__MACOSX/Cool Jacket/._mod.ini", "resource fork"),
            Text("__MACOSX/._Cool Jacket", "resource fork"),
        });

        var result = SecureArchive.Extract(zip, tmp.At("out"));

        Assert.Equal(new[] { Path.Combine("Cool Jacket", "mod.ini") }, result.Written);
        Assert.Empty(result.Skipped);      // not the user's files; nothing for them to act on
        Assert.False(Directory.Exists(tmp.At("out/__MACOSX")));
        Assert.Single(Directory.GetFileSystemEntries(tmp.At("out")));   // one root left: the mod folder
    }

    [Fact]
    public void Extract_RejectsZipSlip()
    {
        using var tmp = new TempDir();
        string zip = tmp.At("mod.zip");
        MakeZip(zip, new[] { Entry("../escape.png", 16) });

        var ex = Assert.Throws<PackageRejectedException>(() => SecureArchive.Extract(zip, tmp.At("out")));
        Assert.Contains("zip-slip", ex.Message);
        Assert.False(File.Exists(tmp.At("escape.png")));   // never written outside the dest
    }

    [Fact]
    public void Extract_RejectsTooManyEntries()
    {
        using var tmp = new TempDir();
        string zip = tmp.At("mod.zip");
        MakeZip(zip, new[] { Text("a.json", "1"), Text("b.json", "2"), Text("c.json", "3") });

        var ex = Assert.Throws<PackageRejectedException>(() =>
            SecureArchive.Extract(zip, tmp.At("out"), new ArchiveLimits(MaxEntries: 2)));
        Assert.Contains("too many entries", ex.Message);
    }

    [Fact]
    public void Extract_RejectsTotalSize_ViaStreamingBudget()
    {
        // Three 50 KB entries, each < 1 MB so the declared-ratio gate is skipped — only the streaming byte
        // budget can catch them. With a 120 KB cap, the third entry crosses it mid-extraction.
        using var tmp = new TempDir();
        string zip = tmp.At("mod.zip");
        MakeZip(zip, new[] { Entry("a.dds", 50 * 1024), Entry("b.dds", 50 * 1024), Entry("c.dds", 50 * 1024) });

        var ex = Assert.Throws<PackageRejectedException>(() =>
            SecureArchive.Extract(zip, tmp.At("out"), new ArchiveLimits(MaxTotalUncompressed: 120 * 1024)));
        Assert.Contains("uncompressed", ex.Message);
    }

    [Fact]
    public void Extract_RejectsSuspiciousRatio()
    {
        // A 2 MB file of zeros deflates to a few KB — ratio far over 200×, the classic bomb signature.
        using var tmp = new TempDir();
        string zip = tmp.At("mod.zip");
        MakeZip(zip, new[] { Entry("big.dds", 2 * 1024 * 1024) });

        var ex = Assert.Throws<PackageRejectedException>(() => SecureArchive.Extract(zip, tmp.At("out")));
        Assert.Contains("ratio", ex.Message);
    }

    [Fact]
    public void Extract_RejectsInvalidZip()
    {
        using var tmp = new TempDir();
        string notZip = tmp.At("mod.zip");
        File.WriteAllText(notZip, "this is not a zip file");

        Assert.Throws<PackageRejectedException>(() => SecureArchive.Extract(notZip, tmp.At("out")));
    }
}
