using System;
using System.IO;
using DollMI.Core.Apply;

namespace DollMI.Core.Migoto;

/// <summary>What the bundled host has, on the four counts that decide whether a mod can fire.</summary>
/// <param name="LoaderPresent">The loader exe is there — without it nothing can be started.</param>
/// <param name="DllPresent">The proxy <c>d3d11.dll</c> is there — it is what the loader injects.</param>
/// <param name="IniPresent">The host's own <c>d3dx.ini</c> is there — a host with no configuration hooks
/// nothing, whatever else is present.</param>
/// <param name="HookPresent">The configuration carries the texture hook, which is what makes the game's
/// texture slots checked against the sections a mod is made of. Without it a mod installs and fires
/// nothing.</param>
public readonly record struct HostHealth(bool LoaderPresent, bool DllPresent, bool IniPresent,
    bool HookPresent);

/// <summary>
/// The 3DMigoto host this app ships with itself: a fixed folder beside the exe, never configured and never
/// rewritten. The ini targets the game by process NAME, so nothing here is templated per install — the only
/// write this app makes under the host folder is creating <c>Mods\</c>.
///
/// <para>The paths anchor at <see cref="LoaderPaths.DurableRoot"/>, the folder holding the exe. In the packed
/// release layout the assemblies sit under <c>app\</c> while the host sits at the root the user sees, so
/// anchoring on the assembly folder would look for a host one level below where the release puts it.</para>
/// </summary>
public static class MigotoHost
{
    /// <summary>The host folder's name at the durable root.</summary>
    private const string HostFolder = "3dmigoto";

    /// <summary>The bundled loader's file name (bo3b lineage).</summary>
    private const string LoaderName = "3DMigoto Loader.exe";

    /// <summary>The proxy DLL the loader injects.</summary>
    private const string DllName = "d3d11.dll";

    /// <summary>The folder holding the mods, by the name the host's ini includes recursively.</summary>
    private const string ModsFolder = "Mods";

    /// <summary>The bundled host folder.</summary>
    public static string HostDir => Path.Combine(LoaderPaths.DurableRoot, HostFolder);

    /// <summary>The bundled loader exe — the program that has to be running before the game starts, since it
    /// hooks the game process as it comes up and can't attach to one already running.</summary>
    public static string LoaderExe => Path.Combine(HostDir, LoaderName);

    /// <summary>The library: the host's <c>Mods\</c> folder. Created on first touch, so a fresh extract that
    /// ships no empty folder still has somewhere to import into. A create that fails is left to the caller's
    /// own error surface — the path is returned either way, and the operation that needed it reports what
    /// went wrong with the write it was actually making.</summary>
    public static string ModsDir => ModsDirIn(HostDir);

    /// <summary>The <see cref="ModsDir"/> rule against an explicit host folder — the seam the tests drive
    /// against a synthetic host.</summary>
    internal static string ModsDirIn(string hostDir)
    {
        string mods = Path.Combine(hostDir, ModsFolder);
        try { Directory.CreateDirectory(mods); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return mods;
    }

    /// <summary>What the bundled host has. A host missing any of the four can't run a mod, and the front-end
    /// says which part is missing rather than launching into a silent no-op.</summary>
    public static HostHealth Check() => CheckAt(HostDir);

    /// <summary>The <see cref="Check"/> rule against an explicit host folder — the seam the tests drive
    /// against a synthetic host.</summary>
    internal static HostHealth CheckAt(string hostDir)
    {
        string loader = Path.Combine(hostDir, LoaderName);
        return new HostHealth(
            LoaderPresent: Exists(loader),
            DllPresent: Exists(Path.Combine(hostDir, DllName)),
            IniPresent: Exists(Path.Combine(hostDir, MigotoIni.FileName)),
            HookPresent: MigotoIni.Read(loader).HasTextureHook);
    }

    private static bool Exists(string path)
    {
        try { return File.Exists(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }
}
