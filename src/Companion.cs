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
    public override string PluginName => "Chat Work Companion";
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
    private readonly string inbox = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VPetChatWork", "events");
    private string Home => Path.GetDirectoryName(inbox)!;
    private string ModeFile => Path.Combine(Home, "mode.txt");
    private DispatcherTimer? timer;
    private DesktopActivity? desktop;
    private CompanionView? view;
    private PetPaint? paint;
    private PaletteWindow? paletteWindow;
    private ZoomWindow? zoomWindow;

    private void OpenZoom()
    {
        if (zoomWindow != null) { zoomWindow.Activate(); return; }
        zoomWindow = new ZoomWindow(MW.Set.ZoomLevel * 2, scale => MW.SetZoomLevel(scale / 2));
        zoomWindow.Owner = Window.GetWindow(MW.Main);
        zoomWindow.Closed += (_, _) => zoomWindow = null;
        zoomWindow.ShowDialog();
    }

    private PaletteSettings palette=PaletteSettings.Default;
    private string PalettePath => Path.Combine(Home,"palette.json");

    public override void Setting() => MW.Main.Dispatcher.Invoke(OpenPalette);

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
        });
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

    public Companion(IMainWindow window) : base(window) { }

    public override void GameLoaded() => MW.Main.Dispatcher.Invoke(() =>
    {
        started = DateTime.UtcNow;
        Directory.CreateDirectory(inbox);
        desktop = new DesktopActivity(Path.Combine(Home, "codex-homes.json"), started);
        palette=PaletteSettings.Load(PalettePath);
        if (MW.Set?.PetGraph is null or "" or "vup" or "默认虚拟桌宠")
            paint=new PetPaint(MW.Main,palette.Current);
        view = new CompanionView(MW.Main, ChangeMode, () =>
        {
            if (!ChatWindow.Open(lastProfile)) focusErrorUntil = DateTime.UtcNow.AddSeconds(3);
        }, OpenPalette, OpenZoom);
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
        waiting.Reset();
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
                if (data is { Length: 3 } && !observed.Contains(data[1])) Receive(data);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        var now = DateTime.UtcNow;
        var turn = active.Values.MaxBy(t => t.Changed);
        var phase = now < doneUntil ? Phase.Done : Phase.Ready;
        if (turn != null)
        {
            lastProfile = turn.Profile ?? lastProfile;
            phase = turn.Pending && now - turn.Changed >= TimeSpan.FromSeconds(2.5) ? Phase.Output :
                turn.Phase == Phase.Thinking && now < turn.ActionUntil ? turn.LastAction : turn.Phase;
        }
        string description = focusErrorUntil > now ? "Click again to open ChatGPT" : phase.Look().Text;
        if (agentMode)
        {
            UpdateDeadlines();
            view?.Describe(phase, description);
            var (_, graph, loop) = phase.Look();
            if (phase == Phase.Ready && view?.Interacting != true)
            {
                graph = waiting.Update(MW.Main, now, MW.Set?.AllowMove ?? true);
                loop = graph != "default";
            }
            else waiting.Reset();
            if (phase != displayed || graph != requestedGraph || ownedGraph != MW.Main.DisplayType)
                Animate(phase, graph, loop);
        }

        var pet = MW.Main;
        string current = JsonSerializer.Serialize(new
        {
            mode = agentMode ? "agent" : "play",
            active_sessions = active.Count, desktop_sessions = active.Keys.Count(observed.Contains),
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
        if (kind == "UserPromptSubmit")
        {
            if (!active.TryGetValue(session, out var previous) || previous.Id != id)
                active[session] = new Turn { Id = id, Changed = now };
            if (data.Length > 3) active[session].Profile = data[3];
            doneUntil = DateTime.MinValue;
            return;
        }
        if (!active.TryGetValue(session, out var turn) || (kind != "SessionEnd" && id != "" && turn.Id != "" && turn.Id != id)) return;
        if (kind == "Activity" && data.Length == 5 && Enum.TryParse<Phase>(data[3], out var activity))
        {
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
        desktop?.Dispose();
        desktop = null;
        generation++;
        zoomWindow?.Close();
        paletteWindow?.Close();
        view?.Dispose();
        paint?.Dispose();
        if (agentMode) SetMode(false);
    }
}
