using System;
using System.IO;

namespace DollMI.Core.Apply;

/// <summary>
/// Recognises the "the game is running" case behind a raw sharing/lock violation, so a file operation that
/// fails on a locked file gives ONE consistent steer instead of surfacing bare OS error text.
/// </summary>
public static class GameBusy
{
    /// <summary>The steer appended to a sharing-violation failure.</summary>
    public const string Steer = "The game appears to be running — close it and try again.";

    /// <summary>True when <paramref name="e"/> — or any exception it wraps — is a Windows sharing/lock
    /// violation, the signature of a file held open by the running game.</summary>
    public static bool IsSharingViolation(Exception? e)
    {
        for (; e is not null; e = e.InnerException)
            if (e is IOException io && (io.HResult & 0xFFFF) is 32 or 33)   // SHARING_VIOLATION / LOCK_VIOLATION
                return true;
        return false;
    }

    /// <summary>The steer to append (with a leading space) for a sharing violation, else empty — so a caller
    /// can uniformly write <c>message + GameBusy.SteerFor(e)</c>.</summary>
    public static string SteerFor(Exception? e) => IsSharingViolation(e) ? " " + Steer : "";
}
