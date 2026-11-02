using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DollMI.Core.Migoto;

namespace DollMI.Core;

/// <summary>
/// Builds the one-click "copy diagnostics" snapshot: a paste-ready, redacted plain-text summary a
/// non-technical user can drop into a help thread. It carries what a supporter needs — app version, install
/// kind, the mod list with states, the last error, and the facts that explain most failures (elevated? is the
/// app's own folder writable? is the bundled host complete?) — and nothing that identifies the machine:
/// usernames and user-profile paths are redacted to placeholders, and no path under the user profile is
/// emitted verbatim.
/// </summary>
public static class Diagnostics
{
    /// <summary>One library mod's line in the snapshot: its key/name and state — never a file path.</summary>
    public readonly record struct ModLine(string Key, string Status);

    /// <summary>The inputs a front-end gathers for the snapshot. All optional beyond the app version so the
    /// snapshot still builds when the game isn't located.</summary>
    public sealed class Input
    {
        public required string AppVersion { get; init; }
        /// <summary>"Steam", "Direct", or "not located" — the install kind, not its path.</summary>
        public string InstallKind { get; init; } = "not located";
        public bool? Elevated { get; init; }
        /// <summary>Whether the app can write beside its own exe, which is where everything it owns lives —
        /// the host, the library, the settings. In the game folder it writes only the GPU skinning setting,
        /// and only when the user changes it.</summary>
        public bool? DataDirWritable { get; init; }
        /// <summary>What the bundled host has. Its default (nothing present) is the honest reading for a
        /// front-end that couldn't check.</summary>
        public HostHealth Host { get; init; }
        public IReadOnlyList<ModLine> Mods { get; init; } = Array.Empty<ModLine>();
        /// <summary>The last operation's error text (redacted before it lands in the snapshot), or null.</summary>
        public string? LastError { get; init; }
        /// <summary>The game's GPU skinning setting as last read.</summary>
        public GpuSkinningStatus GpuSkinning { get; init; } = new(GpuSkinningState.Unknown, null);
    }

    /// <summary>Build the redacted, paste-ready snapshot text.</summary>
    public static string BuildSnapshot(Input input)
    {
        var sb = new StringBuilder();
        sb.AppendLine("DollMI diagnostics");
        sb.AppendLine($"app version:  {input.AppVersion}");
        sb.AppendLine($"install:      {input.InstallKind}");
        sb.AppendLine($"elevated:     {Tri(input.Elevated)}");
        sb.AppendLine($"data dir writable: {Tri(input.DataDirWritable)}");
        sb.AppendLine($"host:         {HostLine(input.Host)}");
        sb.AppendLine($"gpu skinning: {input.GpuSkinning.State.ToString().ToLowerInvariant()}" +
                      (input.GpuSkinning.Problem is { } p ? $" ({p})" : ""));
        sb.AppendLine($"mods ({input.Mods.Count}):");
        if (input.Mods.Count == 0)
            sb.AppendLine("  (none)");
        else
            foreach (var m in input.Mods)
                sb.AppendLine($"  {m.Key} · {m.Status}");
        sb.AppendLine("last error:");
        sb.AppendLine(string.IsNullOrEmpty(input.LastError) ? "  (none)" : Indent(input.LastError));
        return Redact(sb.ToString());
    }

    private static string Tri(bool? b) => b is null ? "unknown" : b.Value ? "yes" : "no";

    /// <summary>The bundled host on one line, a glyph per piece — which piece is missing is the whole point of
    /// carrying it, and a supporter reads four marks faster than a sentence.</summary>
    private static string HostLine(HostHealth h) =>
        $"loader {Mark(h.LoaderPresent)} · dll {Mark(h.DllPresent)} · " +
        $"ini {Mark(h.IniPresent)} · hook {Mark(h.HookPresent)}";

    private static string Mark(bool ok) => ok ? "✓" : "✗";

    private static string Indent(string text) =>
        string.Join("\n", text.Replace("\r\n", "\n").Split('\n').Select(l => "  " + l));

    /// <summary>Replace anything machine-identifying with a placeholder: the user-profile directory (in any
    /// path) and the account name. Applied to the whole snapshot so a redacted-away value can't slip through a
    /// field that carried it verbatim (e.g. a full path inside the last error). Case-insensitive, longest-first,
    /// so a nested profile path is replaced before the bare username inside it.</summary>
    public static string Redact(string text)
    {
        string result = text;
        foreach (var (value, placeholder) in RedactionPairs())
        {
            if (string.IsNullOrEmpty(value)) continue;
            result = ReplaceIgnoreCase(result, value, placeholder);
        }
        return result;
    }

    private static IEnumerable<(string Value, string Placeholder)> RedactionPairs()
    {
        // Longest-first: the profile path contains the username, so replace the path before the bare name.
        string profile = SafeFolder(Environment.SpecialFolder.UserProfile);
        string user = SafeUserName();
        return new[]
        {
            (profile, "%USERPROFILE%"),
            (user, "<user>"),
        }.Where(p => p.Item1.Length > 0).OrderByDescending(p => p.Item1.Length);
    }

    private static string SafeFolder(Environment.SpecialFolder f)
    {
        try { return Environment.GetFolderPath(f); } catch (Exception) { return ""; }
    }

    private static string SafeUserName()
    {
        try { return Environment.UserName ?? ""; } catch (Exception) { return ""; }
    }

    private static string ReplaceIgnoreCase(string haystack, string needle, string replacement)
    {
        int i = 0;
        var sb = new StringBuilder(haystack.Length);
        while (i < haystack.Length)
        {
            int hit = haystack.IndexOf(needle, i, StringComparison.OrdinalIgnoreCase);
            if (hit < 0) { sb.Append(haystack, i, haystack.Length - i); break; }
            sb.Append(haystack, i, hit - i).Append(replacement);
            i = hit + needle.Length;
        }
        return sb.ToString();
    }
}
