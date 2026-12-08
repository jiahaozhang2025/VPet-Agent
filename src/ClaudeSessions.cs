using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace VPetCompanion;

internal sealed record AgentSession(string Id, string DesktopId, string Title, string Origin, string State,
    string Cwd, string Alias, string SshConfig, string Kind, string? Profile, long Updated)
{
    public bool NeedsInput => State is "Waiting" or "Idle";
    public string Status => State switch { "Waiting" => "Needs input", "Idle" => "Waiting for you",
        "Working" => "Working", _ => "Status unknown" };
    public string Detail(AgentLanguage language) =>
        $"{language.Text(Status)}  ·  {language.Text(Origin)}  ·  {Id[..Math.Min(8, Id.Length)]}";
    public string Action => Kind == "codex" || DesktopId.Length > 0 ? "Open session" : Kind == "background" ? "Attach in terminal" : "Resume in terminal";

    public void Open()
    {
        if (Kind == "codex" && !Guid.TryParseExact(Id, "D", out _))
        {
            if (!ChatWindow.Open(Profile)) throw new InvalidOperationException("Open the Codex desktop app.");
            return;
        }
        if (!Guid.TryParseExact(Id, "D", out _)) throw new InvalidOperationException("Invalid session ID.");
        if (Kind == "codex")
        {
            ChatWindow.Open(Profile);
            Process.Start(new ProcessStartInfo("codex://threads/" + Id) { UseShellExecute = true });
            return;
        }
        if (DesktopId.StartsWith("local_") && Guid.TryParseExact(DesktopId[6..], "D", out _))
        {
            var uri = "claude://code/continue?session=" + DesktopId;
            var defaultProfile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude");
            foreach (var candidate in Process.GetProcessesByName("claude"))
                using (candidate)
                {
                    if (candidate.MainWindowHandle == IntPtr.Zero || candidate.MainModule?.FileName is not string executable) continue;
                    var app = new ProcessStartInfo(executable) { UseShellExecute = false };
                    if (!string.IsNullOrWhiteSpace(Profile) && !string.Equals(defaultProfile, Profile, StringComparison.OrdinalIgnoreCase))
                        app.ArgumentList.Add("--user-data-dir=" + Profile);
                    app.ArgumentList.Add(uri);
                    Process.Start(app);
                    return;
                }
            if (!string.IsNullOrWhiteSpace(Profile) && !string.Equals(defaultProfile, Profile, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Open Claude Desktop for this profile first.");
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return;
        }
        var terminal = new ProcessStartInfo("wt.exe") { UseShellExecute = false };
        terminal.ArgumentList.Add("new-tab");
        var background = Kind == "background";
        if (Alias.Length != 0)
        {
            terminal.ArgumentList.Add("ssh");
            if (!string.IsNullOrEmpty(SshConfig)) { terminal.ArgumentList.Add("-F"); terminal.ArgumentList.Add(SshConfig); }
            terminal.ArgumentList.Add("-t");
            terminal.ArgumentList.Add(Alias);
            var dir = "'" + Cwd.Replace("'", "'\"'\"'") + "'";
            terminal.ArgumentList.Add("cd " + dir + " && claude " + (background ? "attach " : "--resume ") + Id);
        }
        else
        {
            if (!Directory.Exists(Cwd)) throw new InvalidOperationException("The session folder is unavailable.");
            terminal.ArgumentList.Add("-d");
            terminal.ArgumentList.Add(Cwd);
            terminal.ArgumentList.Add("cmd.exe");
            terminal.ArgumentList.Add("/d");
            terminal.ArgumentList.Add("/k");
            terminal.ArgumentList.Add("claude " + (background ? "attach " : "--resume ") + Id);
        }
        Process.Start(terminal);
    }
}

internal sealed record SessionSnapshot(AgentSession[] Sessions, string[] Errors)
{
    public static SessionSnapshot Message(string message) => new(Array.Empty<AgentSession>(), new[]{ message });
}

internal sealed class ClaudeSessions : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly Task worker;
    private volatile SessionSnapshot latest = SessionSnapshot.Message("Connecting to Claude Code…");
    public SessionSnapshot Latest => latest;

    public ClaudeSessions(string folder) => worker = Task.Run(() => Watch(folder, stop.Token));

    private static SessionSnapshot Sorted(SessionSnapshot snapshot) => snapshot with
    {
        Sessions = snapshot.Sessions.OrderBy(s => s.State switch
        { "Waiting" => 0, "Idle" => 1, "Working" => 2, _ => 3 }).ThenByDescending(s => s.Updated).ToArray()
    };

    private sealed record Connection(string? Python, string? Script, string? Local, string[]? Desktop)
    {
        // The launcher (claude_pet.py) adds SSH sources; without it the plugin reads local records itself.
        public bool UsesLauncher => File.Exists(Python) && File.Exists(Script);

        public static Connection Load(string path)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var root = doc.RootElement;
                string? Get(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                var desktop = root.TryGetProperty("desktop", out var list) && list.ValueKind == JsonValueKind.Array
                    ? list.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!).ToArray() : null;
                return new Connection(Get("python"), Get("script"), Get("local"), desktop);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            { return new Connection(null, null, null, null); }
        }
    }

    private static DateTime Revision(string path) => File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;

    private async Task ReadLocally(Connection config, string connection, CancellationToken token)
    {
        var reader = new LocalClaude(config.Local ?? Follow.DefaultClaudeHome, config.Desktop ??
            new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude") });
        var revision = Revision(connection);
        while (!token.IsCancellationRequested && Revision(connection) == revision)
        {
            try { latest = Sorted(reader.Read()); }
            catch (Exception error) when (error is not OperationCanceledException)
            { latest = SessionSnapshot.Message("Could not read Claude Code sessions"); }
            await Task.Delay(2000, token);
        }
    }

    private async Task Watch(string folder, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                string connection = Path.Combine(folder, "connection.json");
                var config = Connection.Load(connection);
                if (!config.UsesLauncher)
                {
                    await ReadLocally(config, connection, token);
                    continue;
                }
                try
                {
                    var revision = File.GetLastWriteTimeUtc(connection);
                    var start = new ProcessStartInfo(config.Python!)
                    {
                        UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                        RedirectStandardOutput = true
                    };
                    start.ArgumentList.Add(config.Script!);
                    start.ArgumentList.Add("--watch");
                    using var process = Process.Start(start) ?? throw new IOException("Could not start the session reader.");
                    using var registration = token.Register(() => {
                        try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { }
                    });
                    while (await process.StandardOutput.ReadLineAsync(token) is string line)
                    {
                        if (File.GetLastWriteTimeUtc(connection) != revision)
                        {
                            process.Kill(true);
                            break;
                        }
                        var snapshot = JsonSerializer.Deserialize<SessionSnapshot>(line);
                        if (snapshot?.Sessions != null && snapshot.Errors != null) latest = Sorted(snapshot);
                    }
                    latest = SessionSnapshot.Message("Reconnecting to Claude Code…");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
                    KeyNotFoundException or System.ComponentModel.Win32Exception)
                { latest = SessionSnapshot.Message("Check the Claude pet connection settings."); }
                await Task.Delay(3000, token);
            }
        }
        catch (OperationCanceledException) { }
    }

    public void Dispose()
    {
        stop.Cancel();
        _ = worker.ContinueWith(_ => stop.Dispose(), TaskScheduler.Default);
    }
}
