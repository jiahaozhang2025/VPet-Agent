using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

using VPet_Simulator.Core;
using static VPet_Simulator.Core.GraphInfo;
using Pet = VPet_Simulator.Core.Main;

namespace VPetCompanion;

internal sealed class CompanionView : IDisposable
{
    private readonly Pet pet;
    private readonly Action openChat;
    private readonly MenuItem workItem = new() { Header = "Switch to Agent mode" };
    private readonly MenuItem paletteItem = new() { Header = "Color palette…" };
    private readonly MenuItem zoomItem = new() { Header = "Zoom…" };
    private readonly MenuItem playStay = new() { Header = "Stay here", IsCheckable = true };
    private readonly MenuItem playFollow = new() { Header = "Follow" };
    private readonly MenuItem playCodex = new() { Header = "Codex", IsCheckable = true };
    private readonly MenuItem playClaude = new() { Header = "Claude Code", IsCheckable = true };
    private readonly Dictionary<MenuItem, string> menuLabels = new();
    private AgentLanguage? language;
    private MenuItem? agentCodex, agentClaude;
    private readonly ScaleTransform captionScale = new();
    private bool? previousTaskbar;
    private string? previousTitle;
    private bool Minimized => window?.WindowState == WindowState.Minimized;
    private readonly ContextMenu modeMenu = new();
    private BubbleColors bubbleColors = PetPalette.Purple.Bubble;
    private readonly ContentPresenter caption = new();
    private readonly Popup bubble;
    private readonly Window? window;
    private Point? down;
    private bool enabled, dragging, dropping;
    private int carryGeneration;
    private Point lastScreen;
    public bool Carrying => dragging || dropping;

    public bool Interacting => Minimized || pet.IsMouseOver || down.HasValue || modeMenu.IsOpen;

    public CompanionView(Pet pet, Action<bool> changeMode, Action openChat, Action openPalette, Action openZoom, Action openSessions,
        bool stayHere, Func<bool, bool> changeStayHere, bool followClaude, Action<bool> changeFollow)
    {
        this.pet = pet;
        this.openChat = openChat;
        window = Window.GetWindow(pet);
        workItem.Click += (_, _) => changeMode(true);
        pet.ToolBar?.MenuSetting.Items.Insert(0, workItem);
        paletteItem.Click += (_,_) => openPalette();
        pet.ToolBar?.MenuSetting.Items.Insert(1, paletteItem);
        zoomItem.Click += (_, _) => openZoom();
        pet.ToolBar?.MenuSetting.Items.Insert(2, zoomItem);
        var chrome = new ResourceDictionary { Source = new Uri(
            "/VPetCompanion;component/CompanionChrome.xaml", UriKind.Relative) };
        modeMenu.Style = null;
        modeMenu.Template = (ControlTemplate)chrome["ModeMenu"];
        modeMenu.MinWidth = 172;
        modeMenu.MaxWidth = double.PositiveInfinity;
        foreach (var item in new[] { workItem, paletteItem, zoomItem, playStay, playFollow })
            menuLabels.Add(item, (string)item.Header);
        MenuItem AddOption(string text, string symbol, Action? action = null)
        {
            var item = new MenuItem { Header=text, Tag=symbol, Style=null, Template=(ControlTemplate)chrome["ModeOption"] };
            if (action != null) item.Click += (_,_) => action();
            modeMenu.Items.Add(item);
            menuLabels.Add(item, text);
            return item;
        }
        AddOption("Switch to Play mode", "▷", () => changeMode(false));
        AddOption("Sessions…", "≡", openSessions);
        agentCodex = AddOption("Follow Codex", "", () => changeFollow(false));
        agentClaude = AddOption("Follow Claude Code", "", () => changeFollow(true));
        playCodex.Click += (_, _) => changeFollow(false);
        playClaude.Click += (_, _) => changeFollow(true);
        playFollow.Items.Add(playCodex);
        playFollow.Items.Add(playClaude);
        ShowFollow(followClaude);
        var agentStay = AddOption("Stay here", "");
        agentStay.IsCheckable = true;
        agentStay.Click += ToggleStay;
        playStay.Click += ToggleStay;
        pet.ToolBar?.MenuSetting.Items.Insert(3, playStay);
        pet.ToolBar?.MenuSetting.Items.Insert(4, playFollow);
        void ToggleStay(object sender, RoutedEventArgs _) => ShowStay(changeStayHere(((MenuItem)sender).IsChecked));
        void ShowStay(bool value)
        {
            agentStay.IsChecked = playStay.IsChecked = value;
            agentStay.Tag = value ? "✓" : "○";
        }
        ShowStay(stayHere);
        AddOption("Color palette…", "◉", openPalette);
        AddOption("Zoom…", "⤢", openZoom);
        AddOption("Minimize to taskbar", "−", Minimize);
        // Agent mode hides VPet's toolbar, which is where its own Exit lives.
        AddOption("Exit VPet", "×", () =>
        {
            if (pet.ToolBar != null) pet.ToolBar.Visibility = Visibility.Collapsed;
            window?.Close();
        });

        caption.LayoutTransform = captionScale;
        caption.ContentTemplate = (DataTemplate)chrome["StatusBalloon"];
        bubble = new Popup { Child = caption, PlacementTarget = pet, Placement = PlacementMode.Custom,
            CustomPopupPlacementCallback = (size, target, _) =>
            {
                double x = (target.Width - size.Width) / 2;
                return new[] { new CustomPopupPlacement(new Point(x, -size.Height + 3), PopupPrimaryAxis.Horizontal),
                    new CustomPopupPlacement(new Point(x, target.Height - 3), PopupPrimaryAxis.Horizontal) };
            },
            AllowsTransparency = true, StaysOpen = true, IsHitTestVisible = false };
        if (window != null)
        {
            window.LocationChanged += Reposition;
            window.StateChanged += WindowStateChanged;
        }
        pet.MouseEnter += HoverChanged;
        pet.MouseLeave += HoverChanged;
        modeMenu.Opened += HoverChanged;
        modeMenu.Closed += HoverChanged;
        pet.SizeChanged += ResizeCaption;
        ResizeCaption(pet, EventArgs.Empty);
        pet.PreviewMouseLeftButtonDown += LeftDown;
        pet.PreviewMouseLeftButtonUp += LeftUp;
        pet.PreviewMouseMove += Move;
        pet.PreviewMouseRightButtonDown += RightDown;
        pet.LostMouseCapture += LostCapture;
    }

    public void SetLanguage(AgentLanguage value)
    {
        if (language == value) return;
        language = value;
        var culture = XmlLanguage.GetLanguage(value.CultureTag());
        modeMenu.Language = caption.Language = culture;
        foreach (var (item, label) in menuLabels)
        {
            item.Header = value.Text(label);
            item.Language = culture;
        }
        AutomationProperties.SetName(caption, value.Text("VPet agent status"));
        if (window != null && previousTaskbar.HasValue)
            window.Title = value.Text("VPet · Agent mode");
    }

    /// <summary>Marks which app the pet follows in both the Agent-mode and Play-mode menus.</summary>
    public void ShowFollow(bool claude)
    {
        playCodex.IsChecked = !claude;
        playClaude.IsChecked = claude;
        if (agentCodex != null) agentCodex.Tag = claude ? "○" : "✓";
        if (agentClaude != null) agentClaude.Tag = claude ? "✓" : "○";
    }

    private void Minimize()
    {
        if (window == null || Minimized) return;
        previousTaskbar = window.ShowInTaskbar;
        previousTitle = window.Title;
        window.Title = language.GetValueOrDefault().Text("VPet · Agent mode");
        bubble.IsOpen = false;
        modeMenu.IsOpen = false;
        window.ShowInTaskbar = true;
        window.WindowState = WindowState.Minimized;
    }

    private void WindowStateChanged(object? sender, EventArgs e)
    {
        if (window != null && !Minimized && previousTaskbar is bool original)
        {
            previousTaskbar = null;
            window.Title = previousTitle ?? window.Title;
            window.ShowInTaskbar = original;
        }
        RefreshBubble();
    }

    private void Reposition(object? sender, EventArgs e)
    {
        if (!bubble.IsOpen) return;
        bubble.HorizontalOffset += 1;
        bubble.HorizontalOffset -= 1;
    }

    private void ResizeCaption(object? sender, EventArgs e)
    {
        // VPet's default zoom displays the character in a 250-DIP square.
        if (pet.ActualWidth > 0)
            captionScale.ScaleX = captionScale.ScaleY = pet.ActualWidth / 250.0;
        Reposition(sender, e);
    }

    public void SetAgent(bool value)
    {
        enabled = value;
        RefreshBubble();
        if (!value) { modeMenu.IsOpen = false; carryGeneration++; dragging = dropping = false; CancelClick(); }
    }

    private void HoverChanged(object sender, RoutedEventArgs e) => RefreshBubble();

    private void RefreshBubble() => bubble.IsOpen = enabled && !Minimized && pet.IsVisible &&
        pet.IsMouseOver && !down.HasValue && !dragging && !modeMenu.IsOpen && caption.Content != null;

    public void SetBubbleColors(BubbleColors colors)
    {
        bubbleColors = colors;
        if (caption.Content is BalloonStatus current)
            caption.Content = current with { Bubble = colors };
    }

    public void Describe(Phase phase, string text)
    {
        if (caption.Content is not BalloonStatus current || current.Phase != phase || current.Text != text)
            caption.Content = new BalloonStatus(phase, text, bubbleColors);
        RefreshBubble();
    }

    private void RightDown(object sender, MouseButtonEventArgs e)
    {
        if (!enabled) return;
        e.Handled = true;
        modeMenu.PlacementTarget = pet;
        modeMenu.Placement = PlacementMode.MousePoint;
        modeMenu.IsOpen = true;
    }

    private void LeftDown(object sender, MouseButtonEventArgs e)
    {
        if (!enabled) return;
        e.Handled = true;
        pet.MoveTimer.Stop();
        down = pet.PointToScreen(e.GetPosition(pet));
        lastScreen = down.Value;
        if (!pet.CaptureMouse()) down = null;
        RefreshBubble();
    }

    private void LeftUp(object sender, MouseButtonEventArgs e)
    {
        if (!enabled) return;
        e.Handled = true;
        bool click = down.HasValue && !dragging && pet.IsMouseOver;
        EndDrag();
        CancelClick();
        if (click) openChat();
    }

    private void Move(object sender, MouseEventArgs e)
    {
        if (!enabled) return;
        e.Handled = true;
        if (down == null || e.LeftButton != MouseButtonState.Pressed || window == null) return;
        var screen = pet.PointToScreen(e.GetPosition(pet));
        var toDip = PresentationSource.FromVisual(pet)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        if (!dragging)
        {
            var travel = toDip.Transform(screen - down.Value);
            if (Math.Abs(travel.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(travel.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            dragging = true;
            dropping = false;
            pet.MoveTimer.Stop();
            StartCarry();
        }
        else if (pet.DisplayType.Type == GraphType.Raised_Static && (screen - lastScreen).Length > 8)
            StartCarry();

        var step = toDip.Transform(screen - lastScreen);
        lastScreen = screen;
        window.Left += step.X;
        window.Top += step.Y;
    }

    private void StartCarry()
    {
        int ticket = ++carryGeneration;
        void Held() => PlayCarry(GraphType.Raised_Static, AnimatType.B_Loop, ticket, Held);
        void BeginHold()
        {
            if (!PlayCarry(GraphType.Raised_Static, AnimatType.A_Start, ticket, Held)) Held();
        }
        if (!PlayCarry(GraphType.Raised_Dynamic, AnimatType.Single, ticket, BeginHold)) BeginHold();
    }

    private bool PlayCarry(GraphType type, AnimatType animation, int ticket, Action next)
    {
        var graph = pet.Core.Graph.FindGraph(pet.Core.Graph.FindName(type), animation, pet.Core.Save.Mode);
        if (graph == null) return false;
        pet.Display(graph, () => pet.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (enabled && ticket == carryGeneration) next();
        })));
        return true;
    }

    private void EndDrag()
    {
        if (!dragging) return;
        dragging = false;
        dropping = true;
        if (!PlayCarry(GraphType.Raised_Static, AnimatType.C_End, ++carryGeneration, () => dropping = false))
            dropping = false;
    }

    private void LostCapture(object sender, MouseEventArgs e)
    {
        down = null;
        EndDrag();
        RefreshBubble();
    }

    private void CancelClick()
    {
        down = null;
        if (pet.IsMouseCaptured) pet.ReleaseMouseCapture();
    }

    public void Dispose()
    {
        SetAgent(false);
        if (window != null)
        {
            window.LocationChanged -= Reposition;
            window.StateChanged -= WindowStateChanged;
        }
        pet.MouseEnter -= HoverChanged;
        pet.MouseLeave -= HoverChanged;
        modeMenu.Opened -= HoverChanged;
        modeMenu.Closed -= HoverChanged;
        pet.SizeChanged -= ResizeCaption;
        pet.PreviewMouseLeftButtonDown -= LeftDown;
        pet.PreviewMouseLeftButtonUp -= LeftUp;
        pet.PreviewMouseMove -= Move;
        pet.PreviewMouseRightButtonDown -= RightDown;
        pet.LostMouseCapture -= LostCapture;
        pet.ToolBar?.MenuSetting.Items.Remove(workItem);
        pet.ToolBar?.MenuSetting.Items.Remove(paletteItem);
        pet.ToolBar?.MenuSetting.Items.Remove(zoomItem);
        pet.ToolBar?.MenuSetting.Items.Remove(playStay);
        pet.ToolBar?.MenuSetting.Items.Remove(playFollow);
    }
}
