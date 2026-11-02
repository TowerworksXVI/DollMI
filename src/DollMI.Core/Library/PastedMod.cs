using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace DollMI.Core.Library;

/// <summary>
/// A mod made from pasted ini text: the text becomes the folder's <c>mod.ini</c> and the name (and character,
/// when given) its <c>gf2mod.json</c>. The folder is then imported like any dropped folder, so the gate, the
/// off-on-arrival rule and the replace question all apply unchanged.
///
/// <para>The check is deliberately shallow: 3DMigoto's ini language is large and this app does not parse it.
/// What it refuses is text that cannot be a mod at all — nothing but blanks and comments, a key before any
/// section, or a section header that never closes — and the refusal names the line.</para>
/// </summary>
public static class PastedMod
{
    /// <summary>The ini file a pasted mod is written as.</summary>
    public const string IniName = "mod.ini";

    /// <summary>Why this name and text can't make a mod, or null when they can.</summary>
    public static string? Problem(string name, string iniText)
    {
        if (ModImporter.SanitizeKey(name ?? "").Length == 0) return CoreStrings.PasteNeedsName;
        if (string.IsNullOrWhiteSpace(iniText)) return CoreStrings.PasteNeedsText;

        bool inSection = false;
        string[] lines = iniText.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line[0] == ';') continue;
            if (line[0] == '[')
            {
                int close = line.IndexOf(']');
                if (close < 0) return CoreStrings.PasteNoClosingBracket(i + 1);
                if (line[1..close].Trim().Length == 0) return CoreStrings.PasteEmptySection(i + 1);
                inSection = true;
                continue;
            }
            if (!inSection) return CoreStrings.PasteBeforeSection(i + 1);
        }
        return inSection ? null : CoreStrings.PasteNoSection;
    }

    /// <summary>Write the mod folder for <paramref name="name"/> inside <paramref name="parentDir"/> and return
    /// its path. The folder is named as the import will key it, so the card shows that name. Call only after
    /// <see cref="Problem"/> answered null.</summary>
    public static string Write(string parentDir, string name, string iniText, string? character)
    {
        string dir = Path.Combine(parentDir, ModImporter.SanitizeKey(name));
        Directory.CreateDirectory(dir);
        // UTF-8 without a byte-order mark, as mod ini files are written.
        File.WriteAllText(Path.Combine(dir, IniName), iniText.Replace("\r\n", "\n").Replace("\n", "\r\n"),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var sidecar = new ModSidecar
        {
            Name = name.Trim(),
            Character = string.IsNullOrWhiteSpace(character) ? null : character.Trim(),
        };
        File.WriteAllText(Path.Combine(dir, ModSidecar.FileName), JsonSerializer.Serialize(sidecar, SidecarJson));
        return dir;
    }

    private static readonly JsonSerializerOptions SidecarJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };
}
