using System;
using System.Collections.Generic;
using DollMI.Core;
using DollMI.Core.Migoto;
using Xunit;

namespace DollMI.Core.Tests;

/// <summary>
/// The one-click diagnostics snapshot: its structure and — the load-bearing part — its redaction of the
/// account name and user-profile path, so a pasted snapshot carries no machine-identifying data.
/// </summary>
public class DiagnosticsTests
{
    [Fact]
    public void BuildSnapshot_CarriesTheKeyFacts()
    {
        string snap = Diagnostics.BuildSnapshot(new Diagnostics.Input
        {
            AppVersion = "1.4.2",
            InstallKind = "Steam",
            Elevated = false,
            DataDirWritable = true,
            Host = new HostHealth(LoaderPresent: true, DllPresent: true, IniPresent: true, HookPresent: true),
            Mods = new List<Diagnostics.ModLine> { new("Vesna recolor", "ACTIVE"), new("Karst body", "OFF") },
            LastError = null,
        });

        Assert.Contains("1.4.2", snap);
        Assert.Contains("Steam", snap);
        Assert.Contains("data dir writable: yes", snap);
        Assert.Contains("Vesna recolor · ACTIVE", snap);
        Assert.Contains("Karst body · OFF", snap);
        Assert.Contains("(none)", snap);   // no last error
    }

    [Fact]
    public void BuildSnapshot_UnknownFacts_ReadAsUnknown()
    {
        string snap = Diagnostics.BuildSnapshot(new Diagnostics.Input { AppVersion = "1.0.0" });
        Assert.Contains("install:      not located", snap);
        Assert.Contains("elevated:     unknown", snap);
        Assert.Contains("mods (0)", snap);
    }

    [Fact]
    public void BuildSnapshot_ShowsTheBundledHostPieceByPiece()
    {
        // Which piece of the host is missing is the fact a supporter needs; a half-extracted host is the
        // failure this line exists to name.
        string snap = Diagnostics.BuildSnapshot(new Diagnostics.Input
        {
            AppVersion = "1.0.0",
            Host = new HostHealth(LoaderPresent: true, DllPresent: false, IniPresent: true, HookPresent: false),
        });

        Assert.Contains("host:         loader ✓ · dll ✗ · ini ✓ · hook ✗", snap);
    }

    [Fact]
    public void BuildSnapshot_WithNoHostReading_SaysNothingIsThere()
    {
        string snap = Diagnostics.BuildSnapshot(new Diagnostics.Input { AppVersion = "1.0.0" });
        Assert.Contains("host:         loader ✗ · dll ✗ · ini ✗ · hook ✗", snap);
    }

    [Fact]
    public void Redact_ReplacesUserProfilePathAndUserName()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string user = Environment.UserName;
        // Skip if the environment can't supply them (nothing to prove there).
        if (string.IsNullOrEmpty(profile) || string.IsNullOrEmpty(user)) return;

        string text = $"failed to write {profile}\\DollMI\\app_config.json for {user}";
        string red = Diagnostics.Redact(text);

        Assert.DoesNotContain(profile, red);
        Assert.Contains("%USERPROFILE%", red);
        // the bare username shouldn't survive either (it lived outside the profile path here)
        Assert.DoesNotContain($"for {user}", red);
        Assert.Contains("<user>", red);
    }

    [Fact]
    public void BuildSnapshot_RedactsAProfilePathInsideTheLastError()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(profile)) return;

        string snap = Diagnostics.BuildSnapshot(new Diagnostics.Input
        {
            AppVersion = "1.0.0",
            LastError = $"Couldn't read {profile}\\Downloads\\mod.zip",
        });
        Assert.DoesNotContain(profile, snap);
        Assert.Contains("%USERPROFILE%", snap);
    }
}
