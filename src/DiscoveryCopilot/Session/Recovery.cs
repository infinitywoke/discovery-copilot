using System.Text;
using System.Text.Json;
using DiscoveryCopilot.Ai;

namespace DiscoveryCopilot.Session;

/// <summary>
/// Startup recovery for sessions that never reached Stop/export (crash, power loss, killed process).
/// Local only, no AI. Never modifies or deletes the live files; only adds missing derived files and repairs WAV header sizes.
/// </summary>
public static class Recovery
{
    public static bool ForceForTests { get; set; }
    public static List<string> RecoverAll(string root)
    {
        var done = new List<string>();
        var sroot = Path.Combine(root, "sessions");
        if (!Directory.Exists(sroot)) return done;
        foreach (var dir in Directory.GetDirectories(sroot))
        {
            try { var r = RecoverOne(dir); if (r != null) { done.Add(r); Log.Info("Recovered incomplete session: " + r); } }
            catch (Exception ex) { Log.Warn($"Recovery skipped {Path.GetFileName(dir)}: {ex.Message}"); }
        }
        return done;
    }

    /// <summary>Returns a description if something was recovered, null if the session was complete or already recovered.</summary>
    public static string? RecoverOne(string dir)
    {
        // Only interview sessions started through the consent gate; feasibility/probe folders are never touched.
        if (!File.Exists(Path.Combine(dir, "consent.json"))) return null;
        if (File.Exists(Path.Combine(dir, "session.json")) || File.Exists(Path.Combine(dir, "RECOVERED.md"))) return null;
        var live = Path.Combine(dir, "transcript.live.jsonl");
        var audio = Path.Combine(dir, "audio");
        if (!File.Exists(live) && !Directory.Exists(audio)) return null;
        // Never touch a session another running instance may still be writing (anything modified in the last 2 minutes).
        var recent = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any(f => DateTime.Now - File.GetLastWriteTime(f) < TimeSpan.FromMinutes(2));
        if (recent && !ForceForTests) return null;
        var notes = new List<string>();
        var tr = new List<TranscriptSegment>();
        if (File.Exists(live))
        {
            foreach (var l in File.ReadAllLines(live))
                try { if (l.Trim().Length > 0 && JsonSerializer.Deserialize<TranscriptSegment>(l, SessionController.Json) is { } t) tr.Add(t); } catch { notes.Add("skipped one unreadable transcript line (likely cut off by the crash)"); }
            if (!File.Exists(Path.Combine(dir, "transcript.md")))
            {
                var md = new StringBuilder($"# Transcript (recovered) - {Path.GetFileName(dir)}\n\n> Rebuilt from transcript.live.jsonl after the app stopped unexpectedly. Speaker labels are estimates.\n\n");
                foreach (var t in tr) md.AppendLine($"**[{Prompts.Fmt(t.StartSec)}] {t.Speaker}:** {t.Text}  ").AppendLine();
                File.WriteAllText(Path.Combine(dir, "transcript.md"), md.ToString());
                File.WriteAllLines(Path.Combine(dir, "transcript.jsonl"), tr.Select(t => JsonSerializer.Serialize(t, SessionController.Json)));
                notes.Add($"transcript.md/.jsonl rebuilt ({tr.Count} segments)");
            }
        }
        var ql = Path.Combine(dir, "questions.live.jsonl");
        if (File.Exists(ql) && !File.Exists(Path.Combine(dir, "questions.jsonl"))) { File.Copy(ql, Path.Combine(dir, "questions.jsonl")); notes.Add("questions.jsonl copied from live log"); }
        if (File.Exists(ql) && !File.Exists(Path.Combine(dir, "cues.csv")))
        {
            var sg = new List<Suggestion>();
            foreach (var l in File.ReadAllLines(ql))
                try { if (l.Trim().Length > 0 && JsonSerializer.Deserialize<Suggestion>(l, SessionController.Json) is { } q) sg.Add(q); } catch { }
            File.WriteAllText(Path.Combine(dir, "cues.csv"), CueLog.Build(Path.GetFileName(dir), sg, tr), new UTF8Encoding(true));
            notes.Add($"cues.csv rebuilt ({sg.Count} reads; lifecycle events after the last read may be missing)");
        }
        if (Directory.Exists(audio))
            foreach (var w in Directory.GetFiles(audio, "*.wav"))
            {
                var r = RepairWavHeader(w);
                notes.Add($"{Path.GetFileName(w)}: {r}");
            }
        File.WriteAllText(Path.Combine(dir, "RECOVERED.md"),
            $"# Recovered session\n\nThis session did not reach Stop & save (the app stopped unexpectedly). Recovered on {DateTime.Now:yyyy-MM-dd HH:mm} (local time).\nNothing was deleted; live logs are untouched. Up to ~2 s of audio before the stop may be missing (WAV files are flushed every 2 s).\n\n" +
            string.Join("\n", notes.Select(n => "- " + n)) + "\n");
        return $"{Path.GetFileName(dir)}: {string.Join("; ", notes)}";
    }

    /// <summary>Fix RIFF and data chunk sizes from the actual file length (PCM WAV as written by NAudio).</summary>
    public static string RepairWavHeader(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        if (fs.Length < 44) return "too short to repair";
        var br = new BinaryReader(fs); var bw = new BinaryWriter(fs);
        fs.Position = 0;
        if (Encoding.ASCII.GetString(br.ReadBytes(4)) != "RIFF") return "not a RIFF file (left as is)";
        var riff = br.ReadUInt32();
        fs.Position = 12;
        while (fs.Position + 8 <= fs.Length)
        {
            var id = Encoding.ASCII.GetString(br.ReadBytes(4)); var size = br.ReadUInt32(); var dataStart = fs.Position;
            if (id == "data")
            {
                var actual = (uint)(fs.Length - dataStart);
                if (size == actual && riff == (uint)(fs.Length - 8)) return "header OK";
                fs.Position = 4; bw.Write((uint)(fs.Length - 8));
                fs.Position = dataStart - 4; bw.Write(actual);
                bw.Flush();
                return $"header repaired (data {size} -> {actual} bytes)";
            }
            fs.Position = dataStart + size + (size % 2);
        }
        return "no data chunk found (left as is)";
    }
}
