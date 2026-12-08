using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace VPetCompanion;

/// <summary>
/// Reads Claude Code's local status records (sessions/&lt;pid&gt;.json) without the Python launcher.
/// Mirrors the local part of claude_pet.py; SSH sources still need the launcher.
/// </summary>
internal sealed class LocalClaude
{
    private readonly string sessions;
    private readonly string[] desktopRoots;
    private readonly Dictionary<string, (DateTime Stamp, string? Cli, bool Archived, string Title)> desktopCache =
        new(StringComparer.OrdinalIgnoreCase);

    public LocalClaude(string claudeHome, IEnumerable<string> desktopRoots)
    {
        sessions = Path.Combine(claudeHome, "sessions");
        this.desktopRoots = desktopRoots.ToArray();
    }

    public SessionSnapshot Read()
    {
        // No folder simply means Claude Code hasn't run here yet: show "No active sessions".
        if (!Directory.Exists(sessions))
            return new SessionSnapshot(Array.Empty<AgentSession>(), Array.Empty<string>());
        var rows = new Dictionary<string, AgentSession>();
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(sessions, "*.json").ToArray(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { return SessionSnapshot.Message("Local sessions unavailable"); }
        foreach (var path in files)
        {
            var row = Record(path);
            if (row == null) continue;
            var match = Desktop(row.DesktopId, row.Id);
            if (match is { Archived: true }) continue;
            if (match is { } found)
                row = row with { Title = found.Title.Length > 0 ? found.Title : row.Title, Profile = found.Root };
            if (row.Title.Length == 0)
                row = row with { Title = Path.GetFileName(row.Cwd.TrimEnd('/', '\\')) is { Length: > 0 } name ? name : "Claude Code" };
            rows[row.DesktopId.Length > 0 ? row.DesktopId : row.Id] = row;
        }
        return new SessionSnapshot(rows.Values.ToArray(), Array.Empty<string>());
    }

    private static AgentSession? Record(string path)
    {
        if (!int.TryParse(Path.GetFileNameWithoutExtension(path), out int pid)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var d = doc.RootElement;
            if (Number(d, "pid") != pid || !ProcessMatches(pid, Text(d, "procStart"))) return null;
            if (!Guid.TryParseExact(Text(d, "sessionId"), "D", out var sid)) return null;
            string kind = Text(d, "kind");
            if (kind is not ("interactive" or "background" or "assistant" or "")) return null;
            string desktop = Text(d, "hostSessionId");
            if (!(desktop.StartsWith("local_") && Guid.TryParseExact(desktop[6..], "D", out _))) desktop = "";
            string state = Text(d, "status") switch
            {
                "idle" => "Idle",
                "waiting" or "needs_input" or "requires_action" or "blocked" or "waiting_for_input" or "permission" => "Waiting",
                "busy" or "running" or "working" => "Working",
                _ => "Unknown"
            };
            string title = Text(d, "name");
            if (title.Length > 160) title = title[..160];
            long updated = Number(d, "statusUpdatedAt") ?? Number(d, "updatedAt") ??
                new DateTimeOffset(File.GetLastWriteTimeUtc(path)).ToUnixTimeMilliseconds();
            return new AgentSession(sid.ToString(), desktop, title, "Local", state, Text(d, "cwd"), "", "",
                kind.Length > 0 ? kind : "interactive", null, updated);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private (bool Archived, string Title, string Root)? Desktop(string desktopId, string sid)
    {
        if (desktopId.Length == 0) return null;
        foreach (var root in desktopRoots)
        {
            var folder = Path.Combine(root, "claude-code-sessions");
            if (!Directory.Exists(folder)) continue;
            IEnumerable<string> candidates;
            try
            {
                // Layout: claude-code-sessions/<account>/<org>/<desktop id>.json
                candidates = Directory.EnumerateDirectories(folder).SelectMany(Directory.EnumerateDirectories)
                    .Select(d => Path.Combine(d, desktopId + ".json")).Where(File.Exists).ToArray();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { continue; }
            foreach (var path in candidates)
            {
                try
                {
                    var stamp = File.GetLastWriteTimeUtc(path);
                    if (!desktopCache.TryGetValue(path, out var entry) || entry.Stamp != stamp)
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(path));
                        var d = doc.RootElement;
                        entry = (stamp, Text(d, "cliSessionId"),
                            d.TryGetProperty("isArchived", out var archived) && archived.ValueKind == JsonValueKind.True, Text(d, "title"));
                        desktopCache[path] = entry;
                    }
                    if (entry.Cli == sid) return (entry.Archived, entry.Title, root);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
            }
        }
        return null;
    }

    private static string Text(JsonElement d, string name) => d.TryGetProperty(name, out var value) ? value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.Number => value.GetRawText(),
        _ => ""
    } : "";

    private static long? Number(JsonElement d, string name) =>
        d.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long n) ? n : null;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime { public uint Low, High; }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(IntPtr process, out FileTime created, out FileTime exited, out FileTime kernel, out FileTime user);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint code);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>
    /// PIDs are reused, so a record only counts when the process is alive and was created at
    /// the time Claude Code recorded (procStart is the raw FILETIME of process creation).
    /// </summary>
    private static bool ProcessMatches(int pid, string start)
    {
        const uint QueryLimitedInformation = 0x1000;
        var handle = OpenProcess(QueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero) return false;
        try
        {
            const uint StillActive = 259;
            if (!GetExitCodeProcess(handle, out uint code) || code != StillActive) return false;
            if (!GetProcessTimes(handle, out var created, out _, out _, out _)) return false;
            ulong born = ((ulong)created.High << 32) | created.Low;
            return start.Length == 0 || start == born.ToString();
        }
        finally { CloseHandle(handle); }
    }
}
