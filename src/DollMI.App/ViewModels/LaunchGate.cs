namespace DollMI.App.ViewModels;

/// <summary>ONE pure rule for the Launch action: the button's enablement and the reason it shows on hover are
/// one answer, so a disabled Launch always says what to do about it. Both halves have to be known before the
/// button can act — the game to start, and the 3DMigoto host that has to be up first. The host ships with
/// the app, so the only way any of it can be missing is a broken install, and the remedy says so.</summary>
public static class LaunchGate
{
    public const string NoGame = "Game not located. Use Locate game…";
    public const string NoLoader = "3DMigoto files missing. Reinstall DollMI.";
    public const string Ready = "Start 3DMigoto, then the game.";

    /// <summary>The blocking reason, or null when Launch can run. ORDERED by what has to be settled first:
    /// the game, then the host. <paramref name="hostReady"/> is the caller's disk read, so this stays pure —
    /// and it covers the whole host, not just its exe: a loader that starts without its dll or its ini hooks
    /// nothing, and the game would come up unmodded behind a launch that reported success.</summary>
    public static string? Reason(bool gameLocated, bool hostReady)
    {
        if (!gameLocated) return NoGame;
        if (!hostReady) return NoLoader;
        return null;
    }
}
