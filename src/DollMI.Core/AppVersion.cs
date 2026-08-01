using System.Reflection;

namespace DollMI.Core;

/// <summary>
/// The running app's own version, read once from the entry assembly. One home so the settings line and the
/// diagnostics snapshot report the same number the release stamps (assembly version; the csproj is the
/// single source that sets it). Front-ends and Core agree by calling here rather than re-reading reflection.
/// </summary>
public static class AppVersion
{
    /// <summary>The entry process's version as <c>Major.Minor.Build</c>, or <c>0.0.0</c> when no version is
    /// stamped (a from-source debug run).</summary>
    public static string Current => Read(Assembly.GetEntryAssembly());

    /// <summary>The version of a specific assembly as <c>Major.Minor.Build</c> — seam for tests and for a
    /// front-end that wants its own assembly rather than the entry one.</summary>
    public static string Read(Assembly? asm) =>
        asm?.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";
}
