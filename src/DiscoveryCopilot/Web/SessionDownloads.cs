using System.IO.Compression;
using System.Text.RegularExpressions;

namespace DiscoveryCopilot.Web;

/// <summary>Lists past sessions and serves their files safely (no path traversal; only regular files inside sessions/&lt;name&gt;/).</summary>
public static class SessionDownloads
{
    static readonly Regex SafeName = new("^[A-Za-z0-9][A-Za-z0-9_.-]{0,120}$", RegexOptions.Compiled);
    static readonly string[] Allowed = { ".wav", ".md", ".json", ".jsonl", ".log", ".txt", ".csv" };

    public sealed record FileItem(string Path, string Name, long Bytes);
    public sealed record SessionItem(string Name, DateTime Modified, long Bytes, List<FileItem> Files);

    public static string? SessionDir(string root, string name)
    {
        if (string.IsNullOrEmpty(name) || !SafeName.IsMatch(name) || name.Contains("..")) return null;
        var rootFull = Path.GetFullPath(root);
        var dir = Path.GetFullPath(Path.Combine(rootFull, name));
        if (!string.Equals(Path.GetDirectoryName(dir), rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) return null;
        return Directory.Exists(dir) ? dir : null;
    }

    public static string? ResolveFile(string root, string name, string rel)
    {
        var dir = SessionDir(root, name);
        if (dir == null || string.IsNullOrWhiteSpace(rel) || rel.Contains('\0') || Path.IsPathRooted(rel)) return null;
        var full = Path.GetFullPath(Path.Combine(dir, rel.Replace('\\', '/')));
        var prefix = dir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        if (!Allowed.Contains(Path.GetExtension(full).ToLowerInvariant())) return null;
        var fi = new FileInfo(full);
        if (!fi.Exists || fi.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
        return full;
    }

    public static string ContentType(string f) => Path.GetExtension(f).ToLowerInvariant() switch
    {
        ".wav" => "audio/wav",
        ".md" => "text/markdown; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".jsonl" => "application/x-ndjson; charset=utf-8",
        ".csv" => "text/csv; charset=utf-8",
        _ => "text/plain; charset=utf-8"
    };

    static int Rank(string rel) => rel switch
    {
        "audio/mixed.wav" => 0, "audio/mic.wav" => 1, "audio/incoming.wav" => 2, "summary.md" => 3, "transcript.md" => 4,
        "requirements.md" => 5, "questions.jsonl" => 6, "transcript.jsonl" => 7, _ => 50
    };

    public static List<SessionItem> List(string root, string? excludeName)
    {
        var res = new List<SessionItem>();
        if (!Directory.Exists(root)) return res;
        foreach (var d in new DirectoryInfo(root).GetDirectories().OrderByDescending(x => x.Name))
        {
            if (!SafeName.IsMatch(d.Name) || d.Name == excludeName) continue;
            var files = new List<FileItem>();
            foreach (var f in d.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                if (!Allowed.Contains(f.Extension.ToLowerInvariant()) || f.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                var rel = Path.GetRelativePath(d.FullName, f.FullName).Replace('\\', '/');
                files.Add(new FileItem(rel, f.Name, f.Length));
            }
            files = files.OrderBy(f => Rank(f.Path)).ThenBy(f => f.Path).ToList();
            res.Add(new SessionItem(d.Name, d.LastWriteTime, files.Sum(f => f.Bytes), files));
            if (res.Count >= 50) break;
        }
        return res;
    }

    /// <summary>Builds a ZIP of the session into a temp file that is deleted when the returned stream is closed.</summary>
    public static Stream? BuildZip(string root, string name)
    {
        var dir = SessionDir(root, name);
        if (dir == null) return null;
        var tmp = Path.Combine(Path.GetTempPath(), "dc_" + Guid.NewGuid().ToString("N") + ".zip");
        using (var zs = new FileStream(tmp, FileMode.CreateNew))
        using (var za = new ZipArchive(zs, ZipArchiveMode.Create))
        {
            foreach (var f in List(root, null).FirstOrDefault(s => s.Name == name)?.Files ?? new())
            {
                var full = ResolveFile(root, name, f.Path);
                if (full == null) continue;
                za.CreateEntryFromFile(full, name + "/" + f.Path, f.Path.EndsWith(".wav") ? CompressionLevel.Fastest : CompressionLevel.Optimal);
            }
        }
        return new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, FileOptions.DeleteOnClose);
    }
}
