using System;
using System.Collections.Generic;

namespace DollMI.Core.Migoto;

/// <summary>
/// The host ini keys this app owns: the few 3DMigoto switches a player reasonably flips without learning the
/// ini. Persisted in <c>app_config.json</c> and written INTO the host's <c>d3dx.ini</c> on every change and
/// on every start — the ini ships in the release zip, so extract-over-old resets it, and the re-apply at
/// start is what makes the setting survive an update.
///
/// <para>Only these keys are touched. The rest of the ini — the hook, the include rules, the keybinds, any
/// edit the user made by hand — is carried through byte for byte, so the file stays theirs to edit.</para>
/// </summary>
public sealed record HostSettings
{
    /// <summary>Hunting HUD up from launch (<c>hunting = 1</c>) rather than armed behind Numpad 0
    /// (<c>hunting = 2</c>). Never 0: that unbinds <c>reload_fixes</c>, which F10 also carries, and the
    /// Numpad 0 HUD toggle, while costing the same at runtime — the bundled build runs 0 as 2.</summary>
    public bool HuntingHud { get; init; }

    /// <summary>3DMigoto's ini-parser warnings on the overlay (<c>[Logging] show_warnings</c>): a hash two
    /// mods both claim, an entry the parser doesn't know. The shipped ini's <c>[Present]</c> window keeps
    /// overlay text on screen only for the first seconds after each load, and its <c>log_level</c> writes
    /// the warnings to <c>d3d11_log.txt</c> whether or not they show.</summary>
    public bool ShowWarnings { get; init; } = true;

    /// <summary>The hunting HUD's extra detail (<c>[Hunting] verbose_overlay</c>): hashes and draw counts
    /// beside each selected shader and buffer. Visible only while the HUD is up.</summary>
    public bool OverlayInfo { get; init; } = true;

    /// <summary>What a fresh install runs, matching the shipped ini: HUD armed not shown, warnings on,
    /// HUD detail on.</summary>
    public static HostSettings Default => new();

    /// <summary>The ini lines these settings stand for, by section.</summary>
    internal IReadOnlyList<(string Section, string Key, string Value)> Lines() => new[]
    {
        ("Hunting", "hunting", HuntingHud ? "1" : "2"),
        ("Hunting", "verbose_overlay", OverlayInfo ? "1" : "0"),
        ("Logging", "show_warnings", ShowWarnings ? "1" : "0"),
    };

    /// <summary>The ini text with these settings written in. A key already in its section is replaced in
    /// place (the first active one; later duplicates are dropped, since 3DMigoto reads the last and a
    /// stale one would win); a key whose section is missing gets the section appended. Every other line
    /// passes through unchanged, line endings included.</summary>
    public string ApplyTo(string iniText)
    {
        var lines = new List<string>(iniText.Split('\n'));
        string nl = iniText.Contains("\r\n") ? "\r\n" : "\n";
        foreach (var (section, key, value) in Lines())
            Set(lines, section, key, value);
        return string.Join("\n", lines).Replace("\r\n", "\n").Replace("\n", nl);
    }

    private static void Set(List<string> lines, string section, string key, string value)
    {
        int start = SectionStart(lines, section);
        if (start < 0)
        {
            // appended as its own block; a file that doesn't end in a blank line gets one first
            if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
            lines.Add($"[{section}]");
            lines.Add($"{key} = {value}");
            return;
        }
        int end = SectionEnd(lines, start);
        int written = -1;
        for (int i = start + 1; i < end; i++)
        {
            if (MigotoIni.Value(lines[i].Trim(), key) is null) continue;
            if (written < 0) { lines[i] = $"{key} = {value}"; written = i; }
            else { lines.RemoveAt(i); i--; end--; }
        }
        if (written < 0) lines.Insert(LastContentLine(lines, start, end) + 1, $"{key} = {value}");
    }

    /// <summary>The index of <c>[section]</c>, or -1.</summary>
    private static int SectionStart(List<string> lines, string section)
    {
        for (int i = 0; i < lines.Count; i++)
            if (IsSection(lines[i], out var name) && name.Equals(section, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    /// <summary>The index of the next section header after <paramref name="start"/>, or the line count.</summary>
    private static int SectionEnd(List<string> lines, int start)
    {
        for (int i = start + 1; i < lines.Count; i++)
            if (IsSection(lines[i], out _)) return i;
        return lines.Count;
    }

    /// <summary>The last non-blank line of the section, so a new key lands with its siblings rather than
    /// after the blank that separates sections.</summary>
    private static int LastContentLine(List<string> lines, int start, int end)
    {
        for (int i = end - 1; i > start; i--)
            if (lines[i].Trim().Length > 0) return i;
        return start;
    }

    private static bool IsSection(string raw, out string name)
    {
        var line = raw.Trim();
        name = "";
        if (line.Length < 2 || line[0] != '[') return false;
        int close = line.IndexOf(']');
        if (close < 1) return false;
        name = line[1..close].Trim();
        return true;
    }
}
