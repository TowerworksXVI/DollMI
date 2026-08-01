using System;
using System.IO;
using System.Security.Principal;

namespace DollMI.Core.Apply;

/// <summary>
/// The elevation preflight for writing to a folder. When the target lives under an ACL-protected path
/// (Program Files and friends), a write fails with a raw access error unless the process is elevated. Probing
/// BEFORE mutating makes the failure an actionable message rather than a bare exception mid-operation.
///
/// <para>The check is an actual probe write-and-delete, not an ACL parse — effective permissions on Windows
/// are the sum of ownership, inheritance, and virtualization, and only a real write tells the truth.</para>
/// </summary>
public static class WritabilityPreflight
{
    /// <summary>True when a small file can be created and deleted in <paramref name="dir"/> (self-cleaning).
    /// False — with a plain-language <paramref name="problem"/> — when the probe can't be written, which is
    /// almost always a protected path needing elevation. A missing/unset dir is reported as such rather than
    /// as a permission issue. The message names the condition only; what to do about it depends on which
    /// folder was probed, so the caller names the remedy.</summary>
    public static bool IsDirWritable(string dir, out string? problem)
    {
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            problem = "That folder isn't set or can't be found.";
            return false;
        }
        string probe = Path.Combine(dir, ".dollmi-writetest-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var f = File.Create(probe)) { f.WriteByte(0); }
            File.Delete(probe);
            problem = null;
            return true;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or NotSupportedException)
        {
            try { if (File.Exists(probe)) File.Delete(probe); } catch { /* best-effort cleanup */ }
            problem = "That folder is read-only for this account. It's under a protected location like " +
                      "Program Files.";
            return false;
        }
    }

    /// <summary>Whether this process is already running elevated (Windows administrator). Non-Windows returns
    /// false — elevation is a Windows notion; those platforms rely on the write probe alone.</summary>
    public static bool IsElevated()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception) { return false; }
    }
}
