using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;
using static VPet_Simulator.Core.GraphInfo;

namespace VPetCompanion;

public sealed class Companion : MainPlugin
{
    public override string PluginName => "VPet-Agent";
    private sealed class Turn
    {
        public required string Id;
        public string? Profile;
        public Phase Phase = Phase.Thinking;
        public Phase LastAction = Phase.Thinking;
        public DateTime ActionUntil;
        public DateTime Changed;
        public bool Pending;
    }

    private readonly Dictionary<string, Turn> active = new();
    private readonly HashSet<string> observed = new();
    private readonly string inbox;
    // The Orange pet opened by claude_pet.py has its own save, settings folder and palette.
    private readonly bool claudeInstance;
    // Which app this pet follows; switchable from the menus and mod settings.
    private bool followClaude;
    private ClaudeSessions? claude;
    private SettingsWindow? settingsWindow;
    private SessionsWindow? sessionsWindow;
    private readonly Dictionary<string, AgentSession> codexRows = new();
    private string Home => Path.GetDirectoryName(inbox)!;
    private string ModeFile => Path.Combine(Home, "mode.txt");
    private string StayFile => Path.Combine(Home, "stay-here");
    private bool stayHere;
    private Window? petWindow;
    private PinnedPosition? savedSpot;
    private Func<bool>? previousMove;
    private static readonly Func<bool> StayInPlace = () => false;
    private DispatcherTimer? timer;
    private DesktopActivity? desktop;
    private CompanionView? view;
    private PetPaint? paint;
    private PaletteWindow? paletteWindow;
    private ZoomWindow? zoomWindow;
    private AgentLanguage Language => AgentText.FromVPet(MW.Set?.Language);

    private void OpenZoom()
    {
        if (zoomWindow != null) { zoomWindow.Activate(); return; }
        zoomWindow = new ZoomWindow(MW.Set.ZoomLevel * 2, scale => MW.SetZoomLevel(scale / 2), Language);
        zoomWindow.Owner = Window.GetWindow(MW.Main);
        zoomWindow.Closed += (_, _) => zoomWindow = null;
        zoomWindow.ShowDialog();
    }

    private PaletteSettings palette=PaletteSettings.Default;
    private string PalettePath => Path.Combine(Home,"palette.json");

    public override void Setting() => MW.Main.Dispatcher.Invoke(OpenSettings);

    private void OpenSettings()
    {
        if (settingsWindow != null) { settingsWindow.Activate(); return; }
        settingsWindow = new SettingsWindow(followClaude, ChangeFollow, OpenPalette);
        settingsWindow.SetLanguage(Language);
        if (Window.GetWindow(MW.Main) is Window owner) settingsWindow.Owner = owner;
        settingsWindow.Closed += (_, _) => settingsWindow = null;
        settingsWindow.Show();
    }

    private void StartSource()
    {
        claude?.Dispose();
        claude = null;
        desktop?.Dispose();
        desktop = null;
        active.Clear();
        observed.Clear();
        codexRows.Clear();
        doneUntil = DateTime.MinValue;
        displayed = null;
        lastProfile = null;
        if (followClaude) claude = new ClaudeSessions(Follow.ClaudeFolder);
        else desktop = new DesktopActivity(Follow.CodexHomes(), started);
    }

    private void ChangeFollow(bool toClaude)
    {
        if (toClaude == followClaude) return;
        try { Follow.SaveClaude(Home, toClaude); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Language.Text("Could not save which app to follow.") + " " + error.Message, PluginName);
            view?.ShowFollow(followClaude);
            settingsWindow?.ShowFollow(followClaude);
            return;
        }
        followClaude = toClaude;
        sessionsWindow?.Close();
        StartSource();
        view?.ShowFollow(toClaude);
        settingsWindow?.ShowFollow(toClaude);
        Tick(null, EventArgs.Empty);
    }

    private void OpenPalette()
    {
        if (paletteWindow != null) { paletteWindow.Activate(); return; }
        paletteWindow=new PaletteWindow(palette, chosen =>
        {
            chosen.Save(PalettePath);
            view?.SetBubbleColors(chosen.Current.Bubble);
            var before=palette.Current;
            palette=chosen;
            if (!chosen.Current.SameSprite(before))
                paint?.Change(chosen.Current);
        }, Language);
        paletteWindow.Closed+=(_,_)=>paletteWindow=null;
        if (Window.GetWindow(MW.Main) is Window owner) paletteWindow.Owner=owner;
        paletteWindow.ShowDialog();
    }
    private DateTime started, heartbeat, doneUntil, focusErrorUntil;
    private string? status, lastProfile;
    private Phase? displayed;
    private GraphInfo? ownedGraph;
    private string? requestedGraph;
    private readonly WaitingMotion waiting = new();
    private bool agentMode, resumeClock, resumeRest;
    private readonly Stopwatch paused = new();
    private System.Timers.Timer? restTimer;
    private Visibility gameUI;
    private readonly List<(DateTime Original, Action<DateTime> Set)> deadlines = new();

    private void FreezeDeadline(object? target)
    {
        // Timed effects and schedule contracts are wall-clock based in the bundled host.
        var end = target?.GetType().GetProperty("EndTime");
        if (end?.GetValue(target) is DateTime value && value > DateTime.Now && value < DateTime.MaxValue)
            deadlines.Add((value, adjusted => end.SetValue(target, adjusted)));
    }

    private void UpdateDeadlines()
    {
        foreach (var deadline in deadlines) deadline.Set(deadline.Original + paused.Elapsed);
    }
    private int generation;

    public Companion(IMainWindow window) : base(window)
    {
        claudeInstance = window.PrefixSave == "-vpet-claude";
        inbox = Path.Combine(claudeInstance ? Follow.ClaudeFolder : Follow.Root, "events");
    }

    private void OpenApp()
    {
        if (!ChatWindow.Open(lastProfile, followClaude)) focusErrorUntil = DateTime.UtcNow.AddSeconds(3);
    }

    private void OpenSessions()
    {
        if (sessionsWindow != null) { sessionsWindow.Activate(); return; }
        var picker = new SessionsWindow(followClaude ? "Claude Code" : "Codex") { Owner = Window.GetWindow(MW.Main) };
        sessionsWindow = picker;
        picker.Closed += (_, _) => sessionsWindow = null;
        picker.Refresh(claude?.Latest ?? CodexSnapshot(), Language);
        picker.Show();
    }

    public override void GameLoaded() => MW.Main.Dispatcher.Invoke(() =>
    {
        started = DateTime.UtcNow;
        Directory.CreateDirectory(inbox);
        followClaude = Follow.LoadClaude(Home, claudeInstance);
        StartSource();
        if (claudeInstance && !File.Exists(PalettePath))
            palette = PaletteSettings.Load(Path.Combine(Path.GetDirectoryName(Home)!, "palette.json")) with { Selected = "Orange" };
        else palette = PaletteSettings.Load(PalettePath);
        if (MW.Set?.PetGraph is null or "" or "vup" or "默认虚拟桌宠")
            paint=new PetPaint(MW.Main,palette.Current);
        petWindow = Window.GetWindow(MW.Main);
        SetStayHere(File.Exists(StayFile));
        if (stayHere) savedSpot = PinnedPosition.Restore(StayFile, petWindow);
        view = new CompanionView(MW.Main, ChangeMode, OpenApp, OpenPalette, OpenZoom, OpenSessions, stayHere, ChangeStayHere,
            followClaude, ChangeFollow);
        view.SetLanguage(Language);
        view.SetBubbleColors(palette.Current.Bubble);
        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        timer.Tick += Tick;
        timer.Start();
        bool startInAgent = true;
        try { if (File.Exists(ModeFile)) startInAgent = File.ReadAllText(ModeFile).Trim() != "play"; }
        catch (IOException) { }
        SetMode(startInAgent);
        Tick(null, EventArgs.Empty);
    });

    private SessionSnapshot CodexSnapshot() => new(codexRows.Values.OrderBy(s => s.State switch
    { "Waiting" => 0, "Idle" => 1, _ => 2 }).ThenByDescending(s => s.Updated).ToArray(), Array.Empty<string>());

    private bool ChangeStayHere(bool value)
    {
        try
        {
            if (value)
            {
                savedSpot = PinnedPosition.Capture(petWindow);
                PinnedPosition.Save(StayFile, savedSpot);
            }
            else File.Delete(StayFile);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Language.Text("Could not save the pet’s movement preference.") + " " + error.Message, PluginName);
            return stayHere;
        }
        SetStayHere(value);
        return stayHere;
    }

    private void SetStayHere(bool value)
    {
        if (stayHere == value) return;
        stayHere = value;
        var pet = MW.Main;
        if (value)
        {
            previousMove = pet.DisplayMove;
            pet.DisplayMove = StayInPlace;
            waiting.Reset(pet);
            if (pet.DisplayType?.Type == GraphType.Move)
            {
                pet.MoveTimer.Stop();
                pet.DisplayToNomal();
            }
        }
        else if (pet.DisplayMove == StayInPlace && previousMove != null)
            pet.DisplayMove = previousMove;
    }

    private void ChangeMode(bool work)
    {
        if (work == agentMode) return;
        SetMode(work);
        string pending = ModeFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(pending, work ? "agent" : "play");
            File.Move(pending, ModeFile, true);
        }
        catch (IOException) { }
        Tick(null, EventArgs.Empty);
    }

    private void SetMode(bool work)
    {
        if (work == agentMode) return;
        var pet = MW.Main;
        agentMode = work;
        generation++;
        displayed = null;
        ownedGraph = null;
        waiting.Reset(MW.Main);
        doneUntil = DateTime.MinValue;
        if (work)
        {
            resumeClock = pet.EventTimer.Enabled;
            pet.EventTimer.Stop();
            // The stock scheduler has a separate one-shot timer for rest intervals.
            var schedule = MW.ScheduleTask;
            FreezeDeadline(schedule?.PackageWork);
            FreezeDeadline(schedule?.PackageStudy);
            var buffs = MW.GetType().GetProperty("Buff")?.GetValue(MW);
            if (buffs?.GetType().GetProperty("Effects")?.GetValue(buffs) is IEnumerable effects)
                foreach (var effect in effects) FreezeDeadline(effect);
            restTimer = schedule?.GetType().GetField("RestTimer", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(schedule) as System.Timers.Timer;
            resumeRest = restTimer?.Enabled == true;
            restTimer?.Stop();
            paused.Restart();
            pet.MoveTimer.Stop();
            gameUI = pet.UIGrid.Visibility;
            pet.UIGrid.Visibility = Visibility.Collapsed;
            if (pet.ToolBar != null) pet.ToolBar.Visibility = Visibility.Collapsed;
        }
        else
        {
            paused.Stop();
            pet.LastInteractionTime += paused.Elapsed;
            UpdateDeadlines();
            deadlines.Clear();
            if (pet.State == Main.WorkingState.Work && pet.WorkTimer != null)
                pet.WorkTimer.StartTime += paused.Elapsed;
            pet.UIGrid.Visibility = gameUI;
            if (resumeClock) pet.EventTimer.Start();
            if (resumeRest) restTimer?.Start();
            pet.DisplayToNomal();
        }
        view?.SetAgent(work);
    }

    private void Tick(object? sender, EventArgs args)
    {
        while (desktop != null && desktop.TryRead(out var message) && message != null)
        {
            observed.Add(message[1]);
            if (message[0] != "Observe") Receive(message);
        }
        try
        {
            foreach (string path in Directory.GetFiles(inbox, "*.event").OrderBy(p => p, StringComparer.Ordinal))
            {
                string[]? data = null;
                if (File.GetLastWriteTimeUtc(path) >= started)
                    try { data = JsonSerializer.Deserialize<string[]>(File.ReadAllText(path)); }
                    catch (JsonException) { }
                File.Delete(path);
                // Hook events come from Codex; a pet following Claude Code only clears them.
                if (!followClaude && (data is { Length: 3 } || data is { Length: 6 } && data[0] == "UserPromptSubmit") && !observed.Contains(data[1])) Receive(data);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        var now = DateTime.UtcNow;
        var language = Language;
        view?.SetLanguage(language);
        settingsWindow?.SetLanguage(language);
        var turn = active.Values.MaxBy(t => t.Changed);
        var phase = now < doneUntil ? Phase.Done : Phase.Ready;
        if (turn != null)
        {
            lastProfile = turn.Profile ?? lastProfile;
            phase = turn.Pending && now - turn.Changed >= TimeSpan.FromSeconds(2.5) ? Phase.Output :
                turn.Phase == Phase.Thinking && now < turn.ActionUntil ? turn.LastAction : turn.Phase;
        }
        string description = phase.Look().Text;
        var snapshot = claude?.Latest;
        int waitingCount = snapshot?.Sessions.Count(s => s.NeedsInput) ?? 0;
        if (snapshot != null)
        {
            var working = snapshot.Sessions.Any(s => s.State == "Working");
            phase = waitingCount > 0 || !working ? Phase.Ready : Phase.Thinking;
            description = waitingCount > 0 ? "Waiting for you" : working ? "Working…" :
                snapshot.Errors.Length > 0 ? "Check connection" : snapshot.Sessions.Length > 0 ? "Status unknown" : "No active sessions";
            sessionsWindow?.Refresh(snapshot, language);
        }
        else
        {
            waitingCount = codexRows.Values.Count(s => s.NeedsInput);
            if (waitingCount > 0 && active.Count > 0) { phase = Phase.Awaiting; description = phase.Look().Text; }
            if (sessionsWindow != null) sessionsWindow.Refresh(CodexSnapshot(), language);
        }
        if (agentMode)
        {
            UpdateDeadlines();
            if (focusErrorUntil > now) description = followClaude ? "Click again to open Claude" : "Click again to open ChatGPT";
            view?.Describe(phase, language.Text(description));
            var (_, graph, loop) = phase.Look();
            if (phase is (Phase.Ready or Phase.Awaiting) && sessionsWindow == null && view?.Interacting != true && view?.Carrying != true)
            {
                graph = waiting.Update(MW.Main, now, !stayHere && (MW.Set?.AllowMove ?? true));
                loop = graph != "default";
            }
            else waiting.Reset(MW.Main);
            if (graph != null && view?.Carrying != true && (phase != displayed || graph != requestedGraph || ownedGraph != MW.Main.DisplayType))
                Animate(phase, graph, loop);
        }

        if (stayHere && System.Windows.Input.Mouse.LeftButton != System.Windows.Input.MouseButtonState.Pressed &&
            PinnedPosition.Capture(petWindow) is { } spot && spot != savedSpot)
        {
            try { PinnedPosition.Save(StayFile, spot); savedSpot = spot; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }

        var pet = MW.Main;
        string current = JsonSerializer.Serialize(new
        {
            mode = agentMode ? "agent" : "play",
            follow = followClaude ? "claude" : "codex",
            stay_here = stayHere,
            active_sessions = snapshot?.Sessions.Length ?? active.Count, desktop_sessions = active.Keys.Count(observed.Contains),
            waiting_sessions = waitingCount,
            working_sessions = snapshot?.Sessions.Count(s => s.State == "Working") ?? codexRows.Values.Count(s => s.State == "Working"),
            sources = snapshot?.Sessions.GroupBy(s => s.Origin).ToDictionary(g => g.Key, g => g.Count()),
            connection = snapshot?.Errors,
            activity = agentMode ? phase.ToString() : null, caption = agentMode ? description : null,
            display = pet.DisplayType.Name, sleeping = pet.DisplayType.Type == GraphType.Sleep,
            simulation_running = pet.EventTimer.Enabled
        });
        if (current != status || now >= heartbeat)
        {
            try
            {
                var file = Path.Combine(inbox, "online");
                File.WriteAllText(file + ".tmp", current);
                File.Move(file + ".tmp", file, true);
                heartbeat = now.AddSeconds(5);
                status = current;
            }
            catch (IOException) { }
        }
    }

    private void Receive(string[] data)
    {
        var (kind, session, id) = (data[0], data[1], data[2]);
        var now = DateTime.UtcNow;
        if (kind == "SessionEnd") codexRows.Remove(session);
        if (kind == "UserPromptSubmit")
        {
            if (!active.TryGetValue(session, out var previous) || previous.Id != id)
                active[session] = new Turn { Id = id, Changed = now };
            if (data.Length > 3) active[session].Profile = data[3];
            var folder = data.Length > 5 ? data[5] : "";
            var threadId = data.Length > 4 ? data[4] : session;
            var title = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar));
            if (string.IsNullOrEmpty(title)) title = "Codex chat";
            codexRows[session] = new AgentSession(threadId, "", title, "Codex", "Working", folder,
                "", "", "codex", active[session].Profile, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            doneUntil = DateTime.MinValue;
            return;
        }
        if (!active.TryGetValue(session, out var turn) || (kind != "SessionEnd" && id != "" && turn.Id != "" && turn.Id != id)) return;
        if (kind == "Activity" && data.Length == 5 && Enum.TryParse<Phase>(data[3], out var activity))
        {
            if (codexRows.TryGetValue(session, out var row))
                codexRows[session] = row with { State = activity == Phase.Awaiting ? "Waiting" : "Working", Updated = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
            turn.Phase = activity;
            turn.Changed = now;
            turn.Pending = data[4] == "pending";
            if (activity != Phase.Thinking)
            {
                turn.LastAction = activity;
                turn.ActionUntil = now.AddSeconds(1.15);
            }
        }
        else if (kind is "Stop" or "SessionEnd" or "Interrupt")
        {
            lastProfile = turn.Profile ?? lastProfile;
            active.Remove(session);
            if (kind == "Stop" && observed.Contains(session) && codexRows.TryGetValue(session, out var row))
                codexRows[session] = row with { State = "Idle", Updated = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
            else codexRows.Remove(session);
            if (agentMode && active.Count == 0 && kind == "Stop") doneUntil = now.AddSeconds(4);
        }
    }

    private void Animate(Phase phase, string name, bool loop)
    {
        var pet = MW.Main;
        requestedGraph = name;
        var anim = loop ? AnimatType.B_Loop : AnimatType.Single;
        var graph = pet.Core.Graph.FindGraph(name, anim, IGameSave.ModeType.Nomal)
            ?? pet.Core.Graph.FindGraph(name, AnimatType.Single, IGameSave.ModeType.Nomal)
            ?? pet.Core.Graph.FindGraph("default", AnimatType.Single, pet.Core.Save.Mode);
        displayed = phase;
        if (graph == null) return;
        ownedGraph = graph.GraphInfo;
        int ticket = ++generation;
        pet.Display(graph, () => pet.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!agentMode || ticket != generation || timer == null) return;
            if (phase == Phase.Done) doneUntil = DateTime.MinValue;
            displayed = null;
        })));
    }

    public override void EndGame()
    {
        timer?.Stop();
        timer = null;
        sessionsWindow?.Close();
        settingsWindow?.Close();
        claude?.Dispose();
        claude = null;
        desktop?.Dispose();
        desktop = null;
        generation++;
        zoomWindow?.Close();
        paletteWindow?.Close();
        view?.Dispose();
        paint?.Dispose();
        SetStayHere(false);
        if (agentMode) SetMode(false);
    }
}
