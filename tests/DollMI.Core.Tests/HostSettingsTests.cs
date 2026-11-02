using System;
using System.IO;
using DollMI.Core;
using DollMI.Core.Migoto;
using DollMI.Core.Tests.Support;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>
/// The host ini keys the app owns: written into the ini in place, everything else carried through, and
/// round-tripped through <c>app_config.json</c> so an extract-over-old update can't reset them.
/// </summary>
public class HostSettingsTests
{
    private const string Shipped =
        "; DollMI's ini\r\n\r\n[Loader]\r\ntarget = GF2_Exilium.exe\r\n\r\n[Hunting]\r\nhunting = 2\r\n" +
        "reload_fixes = no_modifiers VK_F10\r\nverbose_overlay = 1\r\n\r\n[CommandListCheckOverrides]\r\n" +
        "\tchecktextureoverride = vb0\r\n";

    [Fact]
    public void Defaults_are_armed_hunting_warnings_on_hud_detail_on()
    {
        var d = HostSettings.Default;
        Assert.False(d.HuntingHud);
        Assert.True(d.ShowWarnings);
        Assert.True(d.OverlayInfo);
    }

    [Fact]
    public void The_shipped_ini_already_carries_the_defaults_and_the_notice_window()
    {
        string shipped = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "host", "d3dx.ini"));

        // a fresh install's first start writes nothing: the release and the app agree on every owned key
        Assert.Equal(shipped, HostSettings.Default.ApplyTo(shipped));
        // the warnings reach the log whatever the on-screen switch says, and the overlay clears after the window
        Assert.Contains("[Logging]", shipped);
        Assert.Contains("log_level = warning", shipped);
        Assert.Contains("global $notice_until = time + 8", shipped);
        Assert.Contains("if hunting != 1 && time > $notice_until", shipped);
        Assert.Contains("post special = draw_3dmigoto_overlay", shipped);
    }

    [Fact]
    public void Owned_keys_are_replaced_in_place_and_a_missing_section_is_appended()
    {
        string after = new HostSettings { HuntingHud = true, ShowWarnings = false, OverlayInfo = false }.ApplyTo(Shipped);

        Assert.Contains("[Hunting]\r\nhunting = 1\r\nreload_fixes = no_modifiers VK_F10\r\nverbose_overlay = 0\r\n", after);
        Assert.EndsWith("\tchecktextureoverride = vb0\r\n\r\n[Logging]\r\nshow_warnings = 0", after);
        // everything that isn't ours passes through, CRLF included
        Assert.StartsWith("; DollMI's ini\r\n\r\n[Loader]\r\ntarget = GF2_Exilium.exe\r\n", after);
    }

    [Fact]
    public void A_key_missing_from_a_present_section_lands_with_its_siblings()
    {
        string ini = "[Hunting]\nhunting = 2\n\n[Logging]\ncalls = 0\n\n[Other]\nx = 1\n";
        string after = HostSettings.Default.ApplyTo(ini);
        Assert.Equal("[Hunting]\nhunting = 2\nverbose_overlay = 1\n\n[Logging]\ncalls = 0\nshow_warnings = 1\n\n[Other]\nx = 1\n", after);
    }

    [Fact]
    public void Duplicate_owned_keys_collapse_to_one_so_a_stale_copy_cannot_win()
    {
        // 3DMigoto reads the LAST key in a section, so a second copy left standing would override the write
        string ini = "[Hunting]\nhunting = 2\n; hunting = 0\nhunting=1\n";
        string after = HostSettings.Default.ApplyTo(ini);
        Assert.Equal("[Hunting]\nhunting = 2\n; hunting = 0\nverbose_overlay = 1\n\n[Logging]\nshow_warnings = 1", after);
    }

    [Fact]
    public void Applying_the_same_settings_twice_changes_nothing()
    {
        var s = new HostSettings { HuntingHud = true };
        string once = s.ApplyTo(Shipped);
        Assert.Equal(once, s.ApplyTo(once));
    }

    [Fact]
    public void Apply_writes_the_host_ini_atomically_and_names_a_missing_one()
    {
        using var t = new TempDir();
        string ini = t.At("d3dx.ini");
        File.WriteAllText(ini, Shipped);

        Assert.Null(MigotoHost.ApplyAt(ini, new HostSettings { ShowWarnings = false }));
        Assert.Contains("[Logging]\r\nshow_warnings = 0", File.ReadAllText(ini));
        Assert.False(File.Exists(ini + ".tmp"));

        string missing = Path.Combine(t.At("nowhere"), "d3dx.ini");
        Assert.Contains("missing", MigotoHost.ApplyAt(missing, HostSettings.Default));
        Assert.False(File.Exists(missing));
    }

    [Fact]
    public void Settings_round_trip_and_an_older_config_reads_as_defaults()
    {
        using var t = new TempDir();
        string data = t.At("data");
        new GameSettings { GameDir = @"C:\g", Host = new HostSettings { HuntingHud = true, ShowWarnings = false } }.Save(data);
        var back = GameSettings.Load(data);
        Assert.True(back.Host.HuntingHud);
        Assert.False(back.Host.ShowWarnings);
        Assert.True(back.Host.OverlayInfo);

        // what v0.1.0 wrote
        File.WriteAllText(Path.Combine(data, "app_config.json"), "{\n  \"game_dir\": \"C:\\\\g\"\n}");
        Assert.Equal(HostSettings.Default, GameSettings.Load(data).Host);
    }
}
