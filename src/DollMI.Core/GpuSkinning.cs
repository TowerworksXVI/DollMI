using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DollMI.Core;

/// <summary>Whether the game's GPU skinning setting is on, as read from its files.</summary>
public enum GpuSkinningState
{
    /// <summary>The setting couldn't be read; <see cref="GpuSkinningStatus.Problem"/> says why.</summary>
    Unknown,
    Off,
    On,
}

/// <summary>The setting as read, and when it couldn't be, the reason worded for the user.</summary>
public readonly record struct GpuSkinningStatus(GpuSkinningState State, string? Problem);

/// <summary>
/// The game's Unity GPU skinning setting, which some mods need on. It is <c>PlayerSettings.gpuSkinning</c>, one
/// byte in <c>&lt;Game&gt;_Data\globalgamemanagers</c>, and the only game file this app ever changes. A game
/// update can turn it back off.
///
/// <para>The byte's offset differs between client builds, so it is found by the field the engine stores just
/// before it: <c>"public.app-category.games"</c> as a 4-byte length of 25, the text, and zero padding to a
/// 4-byte boundary. The Steam, non-Steam, Haoplay and CN files carry that text exactly once. A file where the
/// text is missing, repeated or framed differently, or where the byte holds anything but 0 or 1, is refused
/// untouched.</para>
///
/// <para>A change refuses while the game runs, backs up the file as it stood, writes a temporary copy beside
/// it, checks the copy by hash, swaps it in, and checks the result by hash again. Backups are named by their
/// contents, so switching back and forth keeps one copy of each distinct file and never overwrites one.</para>
/// </summary>
public static class GpuSkinning
{
    /// <summary>The text stored directly before the setting.</summary>
    internal const string Anchor = "public.app-category.games";

    /// <summary>The game settings file's name.</summary>
    public const string FileName = "globalgamemanagers";

    /// <summary>Where backups go, under the app's data folder.</summary>
    public const string BackupFolder = "backups";

    /// <summary>The game settings file for an install root, or null when the root has no game exe or the
    /// file isn't beside it.</summary>
    public static string? SettingsFile(string? gameRoot)
    {
        if (GameLauncher.FindExe(gameRoot) is not { } exe) return null;
        string file = Path.Combine(Path.GetDirectoryName(exe)!, Path.GetFileNameWithoutExtension(exe) + "_Data", FileName);
        return File.Exists(file) ? file : null;
    }

    /// <summary>The setting's offset in <paramref name="data"/>, or the reason it can't be trusted.</summary>
    internal static (int Offset, string? Problem) Locate(byte[] data)
    {
        string unknown = CoreStrings.GpuFileUnrecognized;
        byte[] anchor = Encoding.ASCII.GetBytes(Anchor);
        int i = data.AsSpan().IndexOf(anchor);
        if (i < 4) return (-1, unknown);
        if (data.AsSpan(i + 1).IndexOf(anchor) >= 0) return (-1, unknown);
        if (BitConverter.ToInt32(data, i - 4) != anchor.Length) return (-1, unknown);
        int end = i + anchor.Length;
        int offset = end + (4 - end % 4) % 4;
        if (offset >= data.Length) return (-1, unknown);
        for (int p = end; p < offset; p++)
            if (data[p] != 0) return (-1, unknown);
        if (data[offset] > 1) return (-1, CoreStrings.GpuValueUnexpected(data[offset]));
        return (offset, null);
    }

    /// <summary>Read the setting for an install root.</summary>
    public static GpuSkinningStatus Read(string? gameRoot)
    {
        if (string.IsNullOrWhiteSpace(gameRoot))
            return new(GpuSkinningState.Unknown, CoreStrings.GpuNoGameFolder);
        if (SettingsFile(gameRoot) is not { } file)
            return new(GpuSkinningState.Unknown, CoreStrings.GpuFileMissing(FileName));
        byte[] data;
        try { data = File.ReadAllBytes(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(GpuSkinningState.Unknown, CoreStrings.GpuReadFailed(FileName, e.Message));
        }
        var (offset, problem) = Locate(data);
        if (problem is not null) return new(GpuSkinningState.Unknown, Sentence(problem));
        return new(data[offset] == 1 ? GpuSkinningState.On : GpuSkinningState.Off, null);
    }

    /// <summary>Turn the setting on or off. Returns null when the file now holds the wanted value (including
    /// when it already did, which writes nothing), else the reason nothing changed, worded for the user.
    /// <paramref name="gameRunning"/> is asked only when a change is needed.</summary>
    public static string? Set(string? gameRoot, bool on, string dataDir, Func<bool> gameRunning)
    {
        string verb = on ? CoreStrings.GpuVerbTurnOn : CoreStrings.GpuVerbTurnOff;
        if (SettingsFile(gameRoot) is not { } file)
            return CoreStrings.GpuSetFileMissing(verb, FileName);

        byte[] data;
        try { data = File.ReadAllBytes(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return CoreStrings.GpuSetReadFailed(verb, FileName, e.Message);
        }
        var (offset, problem) = Locate(data);
        if (problem is not null) return CoreStrings.GpuSetProblem(verb, problem);

        byte want = on ? (byte)1 : (byte)0;
        if (data[offset] == want) return null;
        if (gameRunning())
            return CoreStrings.GpuSetGameRunning(verb);

        string backupDir = Path.Combine(dataDir, BackupFolder);
        string backup = Path.Combine(backupDir, $"{FileName}.{Hash(data)[..16]}");
        try
        {
            if (!File.Exists(backup))
            {
                Directory.CreateDirectory(backupDir);
                string partial = backup + ".tmp";
                File.WriteAllBytes(partial, data);
                File.Move(partial, backup);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return CoreStrings.GpuSetBackupFailed(verb, FileName, backupDir, e.Message);
        }

        data[offset] = want;
        string expected = Hash(data);
        string temp = file + ".dollmi-tmp";
        try
        {
            File.WriteAllBytes(temp, data);
            if (Hash(File.ReadAllBytes(temp)) != expected)
                throw new IOException("the new file didn't match what was written.");
            File.Replace(temp, file, destinationBackupFileName: null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* best effort; the original is untouched */ }
            return CoreStrings.GpuSetWriteFailed(verb, FileName, e.Message);
        }

        try
        {
            if (Hash(File.ReadAllBytes(file)) == expected) return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return CoreStrings.GpuSetUnverified(backup);
    }

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static string Sentence(string s) => char.ToUpperInvariant(s[0]) + s[1..] + CoreStrings.SentenceEnd;
}
