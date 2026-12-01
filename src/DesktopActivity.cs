using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace VPetCompanion;

internal sealed class DesktopActivity : IDisposable
{
    private readonly string[] roots;
    private readonly DateTime started;
    private readonly CancellationTokenSource stop = new();
    private readonly Task? worker;
    private readonly ConcurrentQueue<string[]> events = new();
    private readonly Dictionary<string, Rollout> rollouts = new(StringComparer.OrdinalIgnoreCase);

    public DesktopActivity(string configuration, DateTime started)
    {
        this.started = started;
        try
        {
            roots = (JsonSerializer.Deserialize<string[]>(File.ReadAllText(configuration)) ?? Array.Empty<string>())
                .Select(home => Path.Combine(home, "sessions")).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (IOException) { roots = Array.Empty<string>(); }
        catch (UnauthorizedAccessException) { roots = Array.Empty<string>(); }
        catch (JsonException) { roots = Array.Empty<string>(); }
        if (roots.Length != 0) worker = Task.Run(Watch);
    }

    public bool TryRead(out string[]? message) => events.TryDequeue(out message);

    private async Task Watch()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(300));
        var token = stop.Token;
        var nextDiscovery = DateTime.MinValue;
        var pending = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        var watchers = new Dictionary<string, FileSystemWatcher>();
        try
        {
            do
            {
                if (DateTime.UtcNow >= nextDiscovery)
                {
                    nextDiscovery = DateTime.UtcNow.AddSeconds(5);
                    foreach (var root in roots)
                    {
                        if (!Directory.Exists(root)) continue;
                        try
                        {
                            if (!watchers.ContainsKey(root))
                            {
                                var watcher = new FileSystemWatcher(root, "rollout-*.jsonl")
                                {
                                    IncludeSubdirectories = true,
                                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
                                };
                                watcher.Created += (_, args) => pending.TryAdd(args.FullPath, 0);
                                watcher.Changed += (_, args) => pending.TryAdd(args.FullPath, 0);
                                watcher.Renamed += (_, args) => pending.TryAdd(args.FullPath, 0);
                                watchers.Add(root, watcher);
                                watcher.EnableRaisingEvents = true;
                            }
                            foreach (var path in Directory.EnumerateFiles(root, "rollout-*.jsonl", SearchOption.AllDirectories))
                                Discover(path);
                        }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                }

                foreach (var path in pending.Keys)
                    if (pending.TryRemove(path, out _)) Discover(path);
                foreach (var (path, rollout) in rollouts.ToArray())
                {
                    try
                    {
                        rollout.Read(path, started, events);
                        if (HasWriter(path)) continue;
                        // A closed writer may have flushed its final record after the first read.
                        rollout.Read(path, started, events);
                        events.Enqueue(new[] { "SessionEnd", rollout.Session, "" });
                        rollouts.Remove(path);
                    }
                    catch (IOException)
                    {
                        if (File.Exists(path)) continue;
                        events.Enqueue(new[] { "SessionEnd", rollout.Session, "" });
                        rollouts.Remove(path);
                    }
                    catch (UnauthorizedAccessException) { }
                }
            } while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            foreach (var watcher in watchers.Values) watcher.Dispose();
        }

        void Discover(string path)
        {
            if (rollouts.ContainsKey(path)) return;
            string name = Path.GetFileNameWithoutExtension(path);
            if (name.Length < 36 || !Guid.TryParseExact(name[^36..], "D", out var session)) return;
            try
            {
                if (HasWriter(path)) rollouts.Add(path, new Rollout(session.ToString(), Path.GetDirectoryName(
                    roots.First(root => path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))!));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    // Windows keeps a rollout open for writing until its session unloads. A restrictive
    // shared read distinguishes that live writer from a stale file left by an exit.
    private static bool HasWriter(string path)
    {
        try
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return false;
        }
        catch (IOException ex) when ((ex.HResult & 0xffff) == 32) { return true; }
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    public void Dispose()
    {
        stop.Cancel();
        if (worker == null) stop.Dispose();
        else _ = worker.ContinueWith(_ => stop.Dispose(), TaskScheduler.Default);
    }

    private sealed class Rollout
    {
        private long position;
        private bool initialized;
        private string? activeTurn;

        private readonly string profile;
        private readonly Dictionary<string, Phase> calls = new();
        private Phase phase;
        private readonly string threadId;
        private string folder = "";
        public Rollout(string id, string profile) { threadId = id; Session = Hash(id); this.profile = profile; }

        public string Session { get; }
        public bool IsActive => activeTurn != null;

        public void Read(string path, DateTime started, ConcurrentQueue<string[]> events)
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (initialized && file.Length == position) return;
            if (file.Length < position) position = 0;
            file.Position = position;
            if (!initialized) events.Enqueue(new[] { "Observe", Session, threadId, profile });
            using var line = new MemoryStream();
            Span<byte> buffer = stackalloc byte[8192];
            int read;

            while ((read = file.Read(buffer)) > 0)
            {
                var remaining = buffer[..read];
                int newline;
                while ((newline = remaining.IndexOf((byte)'\n')) >= 0)
                {
                    line.Write(remaining[..newline]);
                    position += line.Length + 1;
                    Update(line, started, events);
                    line.SetLength(0);
                    remaining = remaining[(newline + 1)..];
                }
                line.Write(remaining);
            }
            if (!initialized)
            {
                if (activeTurn != null)
                {
                    events.Enqueue(new[] { "UserPromptSubmit", Session, activeTurn, profile, threadId, folder });
                    Report(events);
                }
                initialized = true;
            }
        }

        private void Report(ConcurrentQueue<string[]> events) =>
            events.Enqueue(new[] { "Activity", Session, activeTurn!, (calls.ContainsValue(Phase.Awaiting) ? Phase.Awaiting : phase).ToString(), calls.Count > 0 ? "pending" : "" });

        private void Update(MemoryStream line, DateTime started, ConcurrentQueue<string[]> events)
        {
            var bytes = line.GetBuffer().AsMemory(0, (int)line.Length);
            if (activeTurn == null && bytes.Span.IndexOf("\"task_started\""u8) < 0 &&
                (initialized || bytes.Span.IndexOf("\"session_meta\""u8) < 0)) return;
            try
            {
                using var document = JsonDocument.Parse(bytes);
                var record = document.RootElement;
                if (record.ValueKind != JsonValueKind.Object || !record.TryGetProperty("payload", out var payload)
                    || payload.ValueKind != JsonValueKind.Object) return;
                string type = record.Field("type"), kind = payload.Field("type");
                if (type == "session_meta") { folder = payload.Field("cwd"); return; }
                bool live = initialized || (record.TryGetProperty("timestamp", out var time) &&
                    time.ValueKind == JsonValueKind.String && time.TryGetDateTimeOffset(out var timestamp) && timestamp.UtcDateTime >= started);
                if (type == "event_msg")
                {
                    if (kind is not ("task_started" or "task_complete" or "turn_aborted")) return;
                    var id = payload.Field("turn_id");
                    if (id.Length == 0) return;
                    string turn = Hash(id);
                    if (kind == "task_started")
                    {
                        activeTurn = turn;
                        phase = Phase.Thinking;
                        calls.Clear();
                        if (live) events.Enqueue(new[] { "UserPromptSubmit", Session, turn, profile, threadId, folder });
                    }
                    else if (activeTurn == turn)
                    {
                        activeTurn = null;
                        calls.Clear();
                        if (live) events.Enqueue(new[] { kind == "task_complete" ? "Stop" : "Interrupt", Session, turn });
                    }
                    return;
                }
                if (type != "response_item" || activeTurn == null) return;
                string call = payload.Field("call_id");
                switch (kind)
                {
                    case "function_call":
                    case "custom_tool_call":
                        phase = WorkActivity.Classify(payload);
                        calls[call] = phase;
                        break;
                    case "function_call_output":
                    case "custom_tool_call_output":
                        if (!calls.Remove(call)) return;
                        phase = calls.Count == 0 ? Phase.Thinking : calls.Values.Last();
                        break;
                    case "reasoning" when calls.Count == 0:
                        phase = Phase.Thinking;
                        break;
                    case "message" when payload.Field("role") == "assistant" && calls.Count == 0:
                        phase = Phase.Reply;
                        break;
                    default: return;
                }
                if (live) Report(events);
            }
            catch (JsonException) { }
        }
    }
}
