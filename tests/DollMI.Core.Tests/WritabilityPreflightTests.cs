using System.IO;
using DollMI.Core.Apply;
using DollMI.Core.Tests.Support;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>
/// The elevation preflight's probe. The writable-path branch and the missing/unwritable branch are covered
/// here with synthetic dirs; the ACL-protected (Program Files) case needs a real protected path, so it is a
/// live check rather than a unit test.
/// </summary>
public class WritabilityPreflightTests
{
    [Fact]
    public void IsDirWritable_WritableTempDir_IsTrue_AndSelfCleans()
    {
        using var g = new TempDir();
        Assert.True(WritabilityPreflight.IsDirWritable(g.Root, out var problem));
        Assert.Null(problem);
        // the probe file must not linger
        Assert.Empty(Directory.GetFiles(g.Root, ".dollmi-writetest-*"));
    }

    [Fact]
    public void IsDirWritable_MissingDir_IsFalse_WithReason()
    {
        Assert.False(WritabilityPreflight.IsDirWritable(@"Z:\nope\does\not\exist", out var problem));
        Assert.NotNull(problem);
    }

    [Fact]
    public void IsDirWritable_EmptyPath_IsFalse_WithReason()
    {
        Assert.False(WritabilityPreflight.IsDirWritable("", out var problem));
        Assert.NotNull(problem);
    }
}
