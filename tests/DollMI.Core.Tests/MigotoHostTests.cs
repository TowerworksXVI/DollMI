using System;
using System.IO;
using DollMI.Core.Apply;
using DollMI.Core.Migoto;
using DollMI.Core.Tests.Support;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>
/// The bundled host: where its paths land, and what <see cref="MigotoHost.Check"/> reports about a host that
/// is missing a piece. Synthetic host folders in a temp dir — the shipped one is never touched.
/// </summary>
public class MigotoHostTests
{
    private const string LoaderName = "3DMigoto Loader.exe";

    /// <summary>A host folder carrying whichever of the four pieces the caller asks for.</summary>
    private static string MakeHost(TempDir t, bool loader = true, bool dll = true, bool ini = true,
        bool hook = true)
    {
        string dir = t.At("3dmigoto");
        Directory.CreateDirectory(dir);
        if (loader) File.WriteAllText(Path.Combine(dir, LoaderName), "MZ");
        if (dll) File.WriteAllText(Path.Combine(dir, "d3d11.dll"), "MZ");
        if (ini)
            File.WriteAllText(Path.Combine(dir, "d3dx.ini"),
                "[Loader]\ntarget = GF2_Exilium.exe\n\n[CommandListSkin]\n" +
                (hook ? "checktextureoverride = ps-t0\n" : "; nothing hooked\n"));
        return dir;
    }

    [Fact]
    public void The_host_sits_at_the_durable_root_beside_the_exe()
    {
        // Anchored on the durable root, not the assembly folder: in the packed release the assemblies sit
        // under app\ while the host sits at the root the user sees.
        Assert.Equal(Path.Combine(LoaderPaths.DurableRoot, "3dmigoto"), MigotoHost.HostDir);
        Assert.Equal(Path.Combine(MigotoHost.HostDir, LoaderName), MigotoHost.LoaderExe);
        // Both reads above are pure path arithmetic. The mods-folder rule is asserted against a synthetic
        // host below instead: reading the live ModsDir would create a folder under whatever the durable root
        // resolves to for the process running the tests.
    }

    [Fact]
    public void The_mods_folder_is_created_on_first_touch()
    {
        using var t = new TempDir();
        string host = t.At("3dmigoto");
        Directory.CreateDirectory(host);
        string mods = Path.Combine(host, "Mods");
        Assert.False(Directory.Exists(mods));

        Assert.Equal(mods, MigotoHost.ModsDirIn(host));

        Assert.True(Directory.Exists(mods));           // a fresh extract that ships no empty folder still works
        Assert.Equal(mods, MigotoHost.ModsDirIn(host)); // and touching it again is a no-op
    }

    [Fact]
    public void A_complete_host_reads_clean_on_all_four_counts()
    {
        using var t = new TempDir();
        var h = MigotoHost.CheckAt(MakeHost(t));

        Assert.True(h.LoaderPresent);
        Assert.True(h.DllPresent);
        Assert.True(h.IniPresent);
        Assert.True(h.HookPresent);
    }

    [Fact]
    public void A_missing_loader_or_dll_is_reported_without_hiding_the_rest()
    {
        using var t = new TempDir();
        var h = MigotoHost.CheckAt(MakeHost(t, loader: false, dll: false));

        Assert.False(h.LoaderPresent);
        Assert.False(h.DllPresent);
        // the ini half still answers: a half-extracted host says exactly which half it is missing
        Assert.True(h.IniPresent);
        Assert.True(h.HookPresent);
    }

    [Fact]
    public void An_ini_with_no_texture_hook_is_present_but_hooks_nothing()
    {
        // A mod fires through the host's texture hook, so a configuration that carries none takes a mod that
        // does nothing — which the front-end must be able to say before the user blames the mod.
        using var t = new TempDir();
        var h = MigotoHost.CheckAt(MakeHost(t, hook: false));

        Assert.True(h.IniPresent);
        Assert.False(h.HookPresent);
    }

    [Fact]
    public void A_host_with_no_ini_answers_no_to_both_ini_questions()
    {
        using var t = new TempDir();
        var h = MigotoHost.CheckAt(MakeHost(t, ini: false));

        Assert.False(h.IniPresent);
        Assert.False(h.HookPresent);
        Assert.True(h.LoaderPresent);
    }

    [Fact]
    public void A_host_folder_that_is_not_there_at_all_answers_no_to_everything()
    {
        using var t = new TempDir();
        var h = MigotoHost.CheckAt(t.At("never-extracted"));

        Assert.False(h.LoaderPresent);
        Assert.False(h.DllPresent);
        Assert.False(h.IniPresent);
        Assert.False(h.HookPresent);
    }
}
