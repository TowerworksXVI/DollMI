using System;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DollMI.App;

/// <summary>
/// Per-user single-instance guard plus launch-arg forwarding. The FIRST instance holds a named mutex and runs a
/// named-pipe server; a SECOND instance hands its launch args (newline-separated) to the first over the pipe
/// and exits before showing any UI. An arg-less second launch sends nothing and the first just activates. If
/// the handoff fails despite the mutex already existing (a crashed first instance left a stale mutex), the
/// second instance falls through and becomes the primary itself. Windows-only; on other platforms
/// <see cref="TryClaimPrimary"/> is never called and the app runs normally with no forwarding.
/// </summary>
internal static class SingleInstance
{
    // Held for the primary's whole lifetime (never disposed) so the name stays owned while this instance runs.
    private static Mutex? _mutex;
    private static volatile Action<string[]>? _forward;
    // Args that arrived over the pipe before the UI wired its forwarder (the startup race) — drained by SetForward.
    private static readonly ConcurrentQueue<string[]> Pending = new();
    // Serializes the server's "forward-or-enqueue" against SetForward's "set-then-drain" so a message that arrives
    // in the gap between them can't be stranded: whichever runs second sees the other's effect.
    private static readonly object ForwardGate = new();

    /// <summary>True once this process has claimed the primary role (mutex held, pipe server listening).</summary>
    public static bool IsPrimary { get; private set; }

    // A per-user suffix so two logged-in users get independent mutex + pipe names (the pipe namespace is
    // machine-global). SID when available, else the user name; hashed to a short, name-safe token.
    private static readonly string Suffix = BuildSuffix();

    private static string BuildSuffix()
    {
        // SID is the ideal per-user seed but its APIs are Windows-only; the guard both satisfies CA1416 and
        // keeps the user-name fallback for any non-Windows path (single-instance itself is Windows-only anyway).
        string seed = Environment.UserName;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
                seed = id.User?.Value ?? Environment.UserName;
            }
            catch { /* fall back to the user name */ }
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(seed)))[..16];
    }

    private static string MutexName => @"Local\DollMI.App." + Suffix;
    private static string PipeName => "DollMI.App." + Suffix;

    /// <summary>Decide primary vs secondary. Returns true to RUN (primary — the mutex is held and the pipe
    /// server is listening); false when the launch args were handed to an already-running instance and this
    /// process should exit immediately without showing any UI.</summary>
    public static bool TryClaimPrimary(string[] args)
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            // Another instance may own the name — try to hand our args off to it. A successful send means it is
            // alive and will activate, so we exit. A failed send means the mutex is stale (the owner crashed):
            // fall through and become the primary ourselves.
            if (TrySend(args)) return false;
        }
        IsPrimary = true;
        StartServer();
        return true;
    }

    /// <summary>Give up the primary role before this process starts its replacement: the mutex handle is
    /// closed, so the new copy creates the name afresh and claims it instead of handing its launch to this
    /// closing one. The pipe server is left to die with the process; the new copy's server retries until it
    /// has. Called on the thread that claimed the role, which is the one that owns the mutex.</summary>
    public static void Release()
    {
        if (_mutex is null) return;
        try { _mutex.ReleaseMutex(); }
        catch (ApplicationException) { /* not owned: this process claimed the role past a stale mutex */ }
        _mutex.Dispose();
        _mutex = null;
        IsPrimary = false;
    }

    /// <summary>Wire the running app's forwarder (activate) and drain anything the server received before the
    /// UI was ready. Called once, from app startup.</summary>
    public static void SetForward(Action<string[]> forward)
    {
        // Under the gate so a server enqueue can't slip between the set and the drain and be left in the queue
        // forever. forward() only posts to the UI dispatcher, so holding the lock across it is cheap.
        lock (ForwardGate)
        {
            _forward = forward;
            while (Pending.TryDequeue(out var paths)) forward(paths);
        }
    }

    private static void StartServer() => Task.Run(ServerLoop);

    private static async Task ServerLoop()
    {
        while (true)
        {
            try
            {
                using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync();
                string content;
                using (var reader = new StreamReader(server, Encoding.UTF8))
                    content = await reader.ReadToEndAsync();
                var paths = content.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
                // Under the gate: if SetForward hasn't wired the forwarder yet we enqueue, and SetForward —
                // blocked here — then drains it; if it has, we forward directly. No message falls through the gap.
                lock (ForwardGate)
                {
                    var f = _forward;
                    if (f is not null) f(paths); else Pending.Enqueue(paths);   // empty array = "just activate"
                }
            }
            catch
            {
                // Keep the server alive across a bad or partial connection, but back off first: a persistent create
                // failure (e.g. pipe-busy after a fallthrough double-primary) would otherwise spin the CPU.
                await Task.Delay(300);
            }
        }
    }

    private static bool TrySend(string[] args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(600);   // ms — a live primary answers at once; a stale name times out and we fall through
            using var writer = new StreamWriter(client, new UTF8Encoding(false));
            foreach (var a in args) writer.WriteLine(a);
            writer.Flush();
            return true;
        }
        catch { return false; }
    }
}
