using System;
using System.IO;
using DollMI.Core.Apply;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>
/// The portable path policy. The durable root follows the EXE — state must land at the root the user sees,
/// which in the packed release layout is one level above the assemblies — and the regenerable-cache root
/// stays apart under the user profile, so a wiped cache can never touch the settings or the mods.
/// </summary>
public class LoaderPathsTests
{
    [Fact]
    public void DurableRootFor_FlatLayout_UsesTheSharedFolder()
    {
        // dev runs and flat installs: exe and assemblies in one folder
        Assert.Equal(@"C:\apps\dollmi",
            LoaderPaths.DurableRootFor(@"C:\apps\dollmi\DollMI.exe", @"C:\apps\dollmi"));
    }

    [Fact]
    public void DurableRootFor_ReleaseLayout_FollowsTheExeToTheRoot()
    {
        // the packed layout: exe at the root, assemblies under app\ — the host folder and the settings the
        // user sees live beside the exe, so that is where durable state belongs
        Assert.Equal(@"C:\apps\dollmi",
            LoaderPaths.DurableRootFor(@"C:\apps\dollmi\DollMI.exe", @"C:\apps\dollmi\app"));
    }

    [Fact]
    public void DurableRootFor_TrailingSeparators_DoNotBreakTheMatch()
    {
        Assert.Equal(@"C:\apps\dollmi",
            LoaderPaths.DurableRootFor(@"C:\apps\dollmi\DollMI.exe", @"C:\apps\dollmi\app\"));
    }

    [Fact]
    public void DurableRootFor_AForeignHost_StaysOnTheBaseDirectory()
    {
        // the test runner's shape: the process exe lives nowhere near the assemblies
        Assert.Equal(@"C:\proj\tests\bin\Debug",
            LoaderPaths.DurableRootFor(@"C:\nuget\testhost\testhost.exe", @"C:\proj\tests\bin\Debug"));
    }

    [Fact]
    public void DurableRootFor_ADeeperNesting_StaysOnTheBaseDirectory()
    {
        // two levels down is not the release layout; following the exe there would scatter state
        Assert.Equal(@"C:\apps\dollmi\app\inner",
            LoaderPaths.DurableRootFor(@"C:\apps\dollmi\x.exe", @"C:\apps\dollmi\app\inner"));
    }

    [Fact]
    public void DurableRootFor_NoProcessPath_StaysOnTheBaseDirectory()
    {
        Assert.Equal(@"C:\anywhere", LoaderPaths.DurableRootFor(null, @"C:\anywhere"));
        Assert.Equal(@"C:\anywhere", LoaderPaths.DurableRootFor("", @"C:\anywhere"));
    }

    [Fact]
    public void DurableRoot_UnderTheTestRunner_IsTheTestBaseDirectory()
    {
        // the live property, exercised under this very runner: the foreign-host guard must hold here
        Assert.Equal(AppContext.BaseDirectory, LoaderPaths.DurableRoot);
    }

    [Fact]
    public void Resolve_RootsDurableStateBesideTheExe_NotUnderTheUserProfile()
    {
        Environment.SetEnvironmentVariable("DOLLMI_DATA_DIR", null);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        var paths = LoaderPaths.Resolve();

        Assert.Equal(LoaderPaths.DurableRoot, paths.DataDir);
        Assert.False(paths.DataDir.StartsWith(localAppData, StringComparison.OrdinalIgnoreCase),
            "durable state must not live under the user profile");
    }

    [Fact]
    public void CacheRoot_StaysUnderTheUserProfile_SeparateFromDurableState()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var paths = LoaderPaths.Resolve();

        Assert.StartsWith(localAppData, paths.CacheDir, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(paths.DataDir, paths.CacheDir);
        Assert.DoesNotContain(paths.DataDir, paths.CacheDir);   // cache is not nested inside the durable root
    }

    [Fact]
    public void Resolve_HonoursTheDataDirOverride()
    {
        try
        {
            Environment.SetEnvironmentVariable("DOLLMI_DATA_DIR", @"C:\custom\dollmi-data");
            Assert.Equal(@"C:\custom\dollmi-data", LoaderPaths.Resolve().DataDir);
        }
        finally { Environment.SetEnvironmentVariable("DOLLMI_DATA_DIR", null); }
    }
}
