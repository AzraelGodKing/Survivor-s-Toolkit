using System.Text;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;

namespace SurvivorsToolkit.Core;

/// <summary>Errors or warnings in the log that are the same message, with the mod most likely behind them.</summary>
/// <param name="Detail">The first occurrence with its stack trace.</param>
/// <param name="ModId">The mod it points at (an <see cref="InstalledMod.Id"/>), or null when nothing does.</param>
/// <param name="Why">How the mod was picked ("its code is in the stack trace"), or null.</param>
public sealed record LogGroup(Severity Severity, string Message, int Count, string Detail, int FirstLine, string? ModId, string? Why);

/// <summary>One line of the log as the line view shows it.</summary>
/// <param name="Number">Its line number, from 1.</param>
/// <param name="Level">The level of the entry it belongs to (a stack trace line has its entry's level).</param>
/// <param name="ModId">The mod its entry points at, or null.</param>
/// <param name="XmlPatch">The entry is about the game's XML patching (a mod's xpath patch that failed, or the like).</param>
/// <param name="Start">The line starts an entry (the others are its stack trace or text that runs on).</param>
public sealed record LogLine(int Number, LogLevel Level, string Text, string? ModId, bool XmlPatch, bool Start);

/// <summary>A log entry's level: INF, WRN, ERR/EXC.</summary>
public enum LogLevel { Info, Warning, Error }

/// <summary>
/// Reads the game's output log. Each entry starts "2024-07-29T20:47:41 21.590 ERR ..." (INF, WRN, ERR or EXC); the
/// lines after it up to the next entry are its stack trace. Errors and warnings are grouped by message, and each group
/// names the mod most likely at fault: a mod named in it (XML patch errors name the mod), a path into its folder, or
/// its code in the stack trace (namespaces read from the mod's DLLs, never run).
/// </summary>
public static partial class LogAnalysis
{
    [GeneratedRegex(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\s+[\d.]+\s+(INF|WRN|ERR|EXC|LOG)\s?(.*)$")]
    private static partial Regex EntryRx();

    [GeneratedRegex(@"\d+")]
    private static partial Regex NumberRx();

    [GeneratedRegex(@"XML\s*(loader|patch)|xpath|Patching '[^']*' from mod|XML\s+file|\.xml'?\s+(failed|error)", RegexOptions.IgnoreCase)]
    private static partial Regex XmlPatchRx();

    /// <summary>
    /// Every line of the log with its entry's level, the mod its entry points at (the same way the groups pick one), and
    /// whether it is about XML patching, for the line view and its filters.
    /// </summary>
    /// <param name="from">Works out the lines from this index on only (where an entry starts), for a log that grew.</param>
    public static List<LogLine> Lines(IReadOnlyList<string> lines, IReadOnlyList<InstalledMod> mods, int from = 0)
    {
        var clues = CluesFor(mods);
        var result = new List<LogLine>(Math.Max(0, lines.Count - from));
        var i = from;
        while (i < lines.Count)
        {
            var m = EntryRx().Match(lines[i]);
            if (!m.Success)
            {
                result.Add(new LogLine(i + 1, LogLevel.Info, lines[i], null, false, true));
                i++;
                continue;
            }
            var level = m.Groups[1].Value switch { "ERR" or "EXC" => LogLevel.Error, "WRN" => LogLevel.Warning, _ => LogLevel.Info };
            var end = i + 1;
            while (end < lines.Count && !EntryRx().IsMatch(lines[end])) end++;
            var text = end - i == 1 ? lines[i] : string.Join("\n", lines.Skip(i).Take(end - i));
            // Every entry is blamed, not only errors: "Loaded mod 'X'" lines belong to X too.
            var (mod, _) = Blame(text, clues);
            var xml = level != LogLevel.Info && XmlPatchRx().IsMatch(text);
            for (var j = i; j < end; j++) result.Add(new LogLine(j + 1, level, lines[j], mod?.Id, xml, j == i));
            i = end;
        }
        return result;
    }

    /// <summary>The level of a line that starts a log entry, or null for a line that runs on from the one before (a stack trace).</summary>
    public static LogLevel? LevelOf(string line)
    {
        var m = EntryRx().Match(line);
        if (!m.Success) return null;
        return m.Groups[1].Value switch { "ERR" or "EXC" => LogLevel.Error, "WRN" => LogLevel.Warning, _ => LogLevel.Info };
    }

    /// <summary>The lines that pass the line view's filters: a mod (null: any), the lowest level, and text to find.</summary>
    public static List<LogLine> Filter(IReadOnlyList<LogLine> lines, string? modId, LogLevel atLeast, string? find, bool xmlOnly = false)
    {
        var f = string.IsNullOrWhiteSpace(find) ? null : find.Trim();
        return lines.Where(l => (modId == null || l.ModId == modId) && l.Level >= atLeast && (!xmlOnly || l.XmlPatch)
            && (f == null || l.Text.Contains(f, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>How a mod is recognised in log text; the strings are built once, as every entry of a long log is checked.</summary>
    sealed class Clues
    {
        public InstalledMod Mod { get; }
        public string[] Named { get; }
        public string[] Files { get; }
        public string[] Code { get; }

        public Clues(InstalledMod mod, string[] namespaces)
        {
            Mod = mod;
            Named = new[] { mod.Key, mod.FolderName }.Distinct().Where(n => n.Length >= 3)
                .SelectMany(n => new[] { $"'{n}'", $"\"{n}\"", $"mod {n}", $"Mod: {n} " }).ToArray();
            Files = new[] { "Mods/" + mod.FolderName + "/", "Mods\\" + mod.FolderName + "\\" };
            Code = namespaces.SelectMany(ns => new[] { "at " + ns + ".", "[" + ns + "]" }).ToArray();
        }
    }

    static List<Clues> CluesFor(IReadOnlyList<InstalledMod> mods) =>
        mods.Where(m => !m.Locked).Select(m => new Clues(m, m.HasCode ? Namespaces(m.Dlls) : Array.Empty<string>())).ToList();

    public static List<LogGroup> Analyze(IReadOnlyList<string> lines, IReadOnlyList<InstalledMod> mods)
    {
        var clues = CluesFor(mods);
        var groups = new Dictionary<string, (Severity Sev, string Msg, int Count, string Detail, int Line)>();
        var order = new List<string>();

        for (var i = 0; i < lines.Count; i++)
        {
            var m = EntryRx().Match(lines[i]);
            if (!m.Success) continue;
            var sev = m.Groups[1].Value switch { "ERR" or "EXC" => Severity.Error, "WRN" => Severity.Warning, _ => Severity.Info };
            if (sev == Severity.Info) continue;
            var msg = m.Groups[2].Value.Trim();
            var detail = new List<string> { msg };
            for (var j = i + 1; j < lines.Count && !EntryRx().IsMatch(lines[j]); j++) detail.Add(lines[j]);
            var key = sev + "|" + NumberRx().Replace(msg, "#");
            if (groups.TryGetValue(key, out var g)) groups[key] = (g.Sev, g.Msg, g.Count + 1, g.Detail, g.Line);
            else
            {
                groups[key] = (sev, msg, 1, string.Join("\n", detail).TrimEnd(), i + 1);
                order.Add(key);
            }
        }

        return order.Select(k =>
        {
            var g = groups[k];
            var (mod, why) = Blame(g.Detail, clues);
            return new LogGroup(g.Sev, g.Msg, g.Count, g.Detail, g.Line, mod?.Id, why);
        }).OrderByDescending(g => g.Severity).ThenBy(g => g.FirstLine).ToList();
    }

    static (InstalledMod?, string?) Blame(string text, List<Clues> clues)
    {
        // XML patch errors name the mod: "XML loader: Patching 'items.xml' from mod 'SomeMod' failed"; so does "[MODS] Loaded Mod: SomeMod (1.0)".
        foreach (var c in clues)
            if (c.Named.Any(n => text.Contains(n, StringComparison.OrdinalIgnoreCase)))
                return (c.Mod, "the message names it");
        foreach (var c in clues)
            if (c.Files.Any(f => text.Contains(f, StringComparison.OrdinalIgnoreCase)))
                return (c.Mod, "a file in its folder is named");
        foreach (var c in clues)
            if (c.Code.Any(n => text.Contains(n, StringComparison.Ordinal)))
                return (c.Mod, "its code is in the stack trace");
        return (null, null);
    }

    static readonly string[] CommonNamespaces = { "System", "Microsoft", "UnityEngine", "Unity", "HarmonyLib", "Mono", "Newtonsoft", "MonoMod", "Steamworks" };

    /// <summary>The top-level namespaces of the types in a mod's DLLs (game and library namespaces left out).</summary>
    internal static string[] Namespaces(IEnumerable<string> dlls)
    {
        var set = new HashSet<string>();
        foreach (var dll in dlls) set.UnionWith(NamespacesOf(dll));
        return set.OrderByDescending(s => s.Length).ToArray();
    }

    /// <summary>One DLL's namespaces, kept until the file changes: the log window re-reads the log every few seconds.</summary>
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime Written, string[] Namespaces)> DllCache = new(StringComparer.OrdinalIgnoreCase);

    static string[] NamespacesOf(string dll)
    {
        DateTime written;
        try { written = File.GetLastWriteTimeUtc(dll); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
        if (DllCache.TryGetValue(dll, out var hit) && hit.Written == written) return hit.Namespaces;
        var set = new List<string>();
        try
        {
            using var fs = File.OpenRead(dll);
            using var pe = new PEReader(fs);
            if (pe.HasMetadata)
            {
                var md = pe.GetMetadataReader();
                foreach (var h in md.TypeDefinitions)
                {
                    var t = md.GetTypeDefinition(h);
                    var ns = md.GetString(t.Namespace);
                    if (ns.Length == 0) { var n = md.GetString(t.Name); if (n != "<Module>" && !n.StartsWith('<')) set.Add(n); continue; }
                    var top = ns.Split('.')[0];
                    if (!CommonNamespaces.Contains(top)) set.Add(ns);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException or InvalidOperationException) { return Array.Empty<string>(); }
        var found = set.Distinct().ToArray();
        DllCache[dll] = (written, found);
        return found;
    }

    /// <summary>Reads a log the game may still be writing.</summary>
    public static List<string> ReadLines(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(fs);
        var list = new List<string>();
        while (r.ReadLine() is { } l) list.Add(l);
        return list;
    }
}

/// <summary>
/// Follows a game log as it grows: each <see cref="Update"/> reads only what was written since the last one, and works
/// out the line view's lines again only from the last entry on (the one the new lines can still belong to). A running
/// game's log can be tens of megabytes, so re-reading it whole every few seconds would keep the disk and CPU busy.
/// Not thread-safe: one Update at a time, and the lists are read between Updates.
/// </summary>
public sealed class LogFollower
{
    readonly IReadOnlyList<InstalledMod> _mods;
    readonly List<string> _raw = new();
    readonly List<LogLine> _lines = new();
    Decoder _decoder = new UTF8Encoding(false).GetDecoder();
    long _at;
    /// <summary>The last line read had no line end yet; the next read carries on with it.</summary>
    bool _partialLast;

    public LogFollower(IReadOnlyList<InstalledMod> mods) => _mods = mods;

    /// <summary>The log being followed, or null before the first <see cref="Update"/>.</summary>
    public string? Path { get; private set; }

    /// <summary>Every line read so far.</summary>
    public IReadOnlyList<string> Raw => _raw;

    /// <summary>Every line as the line view shows it.</summary>
    public IReadOnlyList<LogLine> Lines => _lines;

    /// <summary>
    /// Reads what was added to <paramref name="path"/> since the last call (all of it for another file, or for one that
    /// got shorter, which the game started over). True when there is anything new.
    /// </summary>
    public bool Update(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (!string.Equals(path, Path, StringComparison.OrdinalIgnoreCase) || fs.Length < _at)
        {
            Path = path;
            _raw.Clear();
            _lines.Clear();
            _at = 0;
            _partialLast = false;
            _decoder = new UTF8Encoding(false).GetDecoder();
        }
        if (fs.Length == _at) return false;

        fs.Seek(_at, SeekOrigin.Begin);
        var text = new StringBuilder();
        var buffer = new byte[64 * 1024];
        var chars = new char[Encoding.UTF8.GetMaxCharCount(buffer.Length)];
        int read;
        while ((read = fs.Read(buffer, 0, buffer.Length)) > 0)
            text.Append(chars, 0, _decoder.GetChars(buffer, 0, read, chars, 0));
        if (_at == 0 && text.Length > 0 && text[0] == '\uFEFF') text.Remove(0, 1);
        _at = fs.Position;
        if (text.Length == 0) return false;

        // The new lines can still belong to the last entry (its stack trace), so it is worked out again with them.
        var from = _lines.FindLastIndex(l => l.Start);
        if (from < 0) from = 0;
        if (_partialLast)
        {
            text.Insert(0, _raw[^1]);
            _raw.RemoveAt(_raw.Count - 1);
            _partialLast = false;
        }
        var parts = text.ToString().Split('\n');
        for (var i = 0; i < parts.Length - 1; i++) _raw.Add(parts[i].TrimEnd('\r'));
        if (parts[^1].Length > 0) { _raw.Add(parts[^1].TrimEnd('\r')); _partialLast = true; }

        if (from < _lines.Count) _lines.RemoveRange(from, _lines.Count - from);
        _lines.AddRange(LogAnalysis.Lines(_raw, _mods, from));
        return true;
    }
}
