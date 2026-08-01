// Packs a win-x64 publish folder into the release layout: the exe alone at the root — the one thing
// a user must find — with every assembly and runtime file under app\. The root exe is a fresh apphost
// whose embedded app path points into app\, so the runtime resolves everything from there.
//
//   usage: dotnet run --project tools/PackRelease -- <publishDir> <outDir> [exeName]
//
// The bundled 3DMigoto host is the one tree that does NOT move under app\: the app anchors it on the
// folder holding the exe, and it is the folder the user opens to see their mods. It stays at the root
// beside the exe, exactly where a fresh extract puts it.
//
// The publish folder itself is left untouched; its own flat exe is simply not carried over.

using Microsoft.NET.HostModel.AppHost;

const string AppDll = "DollMI.App.dll";

// The bundled host, by the name the app looks for at the durable root (MigotoHost.HostDir). Kept at the
// release root rather than under app\ — see the header.
const string HostDir = "3dmigoto";

if (args.Length is < 2 or > 3)
{
    Console.WriteLine("usage: PackRelease <publishDir> <outDir> [exeName]");
    return 1;
}
string pubDir = Path.GetFullPath(args[0]);
string outDir = Path.GetFullPath(args[1]);
string exeName = args.Length > 2 ? args[2] : "DollMI.exe";

if (!File.Exists(Path.Combine(pubDir, AppDll)))
{
    Console.WriteLine($"{pubDir} holds no {AppDll} — point at the win-x64 publish output.");
    return 1;
}
// A release without the host has nothing to manage and nothing to launch: the library IS the host's
// Mods\ folder and Launch starts its loader. The host is a build Content item, so a missing piece means
// the publish folder is incomplete — checked HERE, beside the other input guard and before anything is
// written, so a refusal leaves outDir empty and the retry sees this message rather than "pack into a
// fresh folder". All three are checked so a half-copied host is named as such, not just the first gap.
string[] hostFiles = ["3DMigoto Loader.exe", "d3d11.dll", "d3dx.ini"];
var missingHost = hostFiles.Where(f => !File.Exists(Path.Combine(pubDir, HostDir, f))).ToList();
if (missingHost.Count > 0)
{
    Console.WriteLine($"{pubDir}\\{HostDir} is missing {string.Join(", ", missingHost)} — re-publish the app.");
    return 1;
}
if (Directory.Exists(outDir) && Directory.EnumerateFileSystemEntries(outDir).Any())
{
    Console.WriteLine($"{outDir} exists and is not empty — pack into a fresh folder.");
    return 1;
}

// Every publish file goes under app\ except the flat apphost (replaced by the root one below) and the
// host tree (which lands at the root unchanged).
string appDir = Path.Combine(outDir, "app");
Directory.CreateDirectory(appDir);
string flatExe = Path.ChangeExtension(AppDll, ".exe");
string hostPrefix = HostDir + Path.DirectorySeparatorChar;
int copied = 0, host = 0;
foreach (var src in Directory.EnumerateFiles(pubDir, "*", SearchOption.AllDirectories))
{
    var rel = Path.GetRelativePath(pubDir, src);
    if (string.Equals(rel, flatExe, StringComparison.OrdinalIgnoreCase)) continue;
    bool atRoot = rel.StartsWith(hostPrefix, StringComparison.OrdinalIgnoreCase);
    var dst = Path.Combine(atRoot ? outDir : appDir, rel);
    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
    File.Copy(src, dst);
    if (atRoot) host++; else copied++;
}

// the newest installed apphost template on the app's own major version — host/runtime compatibility
// is per major, and the publish is self-contained, so the template only has to speak the protocol
string packRoot = Path.Combine(
    Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? @"C:\Program Files\dotnet",
    "packs", "Microsoft.NETCore.App.Host.win-x64");
int major = Environment.Version.Major;
var template = Directory.EnumerateDirectories(packRoot)
    .Select(d => (Dir: d, Ok: Version.TryParse(Path.GetFileName(d), out var v), Ver: v))
    .Where(x => x.Ok && x.Ver!.Major == major)
    .OrderByDescending(x => x.Ver)
    .Select(x => Path.Combine(x.Dir, "runtimes", "win-x64", "native", "apphost.exe"))
    .FirstOrDefault(File.Exists);
if (template is null)
{
    Console.WriteLine($"no apphost template for major {major} under {packRoot} — install the matching SDK.");
    return 1;
}

HostWriter.CreateAppHost(
    appHostSourceFilePath: template,
    appHostDestinationFilePath: Path.Combine(outDir, exeName),
    appBinaryFilePath: Path.Combine("app", AppDll),
    windowsGraphicalUserInterface: true,
    assemblyToCopyResorcesFrom: Path.Combine(appDir, AppDll));

Console.WriteLine($"packed: {outDir}");
Console.WriteLine($"  {exeName}  (apphost -> app\\{AppDll})");
Console.WriteLine($"  {HostDir}\\  ({host} files)");
Console.WriteLine($"  app\\  ({copied} files)");
return 0;
