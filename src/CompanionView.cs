using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

using Pet = VPet_Simulator.Core.Main;

namespace VPetCompanion;

internal sealed class CompanionView : IDisposable
{
    private readonly Pet pet;
    private readonly Action openChat;
    private readonly MenuItem workItem = new() { Header = "Switch to Agent mode" };
    private readonly MenuItem paletteItem = new() { Header = "Color palette…" };
    private readonly MenuItem zoomItem = new() { Header = "Zoom…" };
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
    private bool enabled;

    public bool Interacting => Minimized || pet.IsMouseOver || down.HasValue || modeMenu.IsOpen;

    public CompanionView(Pet pet, Action<bool> changeMode, Action openChat, Action openPalette, Action openZoom)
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
        void AddOption(string text, string symbol, Action action)
        {
            var item = new MenuItem { Header=text, Tag=symbol, Style=null, Template=(ControlTemplate)chrome["ModeOption"] };
            item.Click += (_,_) => action();
            modeMenu.Items.Add(item);
        }
        AddOption("Switch to Play mode", "▷", () => changeMode(false));
        AddOption("Color palette…", "◉", openPalette);
        AddOption("Zoom…", "⤢", openZoom);
        AddOption("Minimize to taskbar", "−", Minimize);

        caption.LayoutTransform = captionScale;
        caption.ContentTemplate = (DataTemplate)chrome["StatusBalloon"];
        AutomationProperties.SetName(caption, "VPet agent status");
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
        pet.SizeChanged += ResizeCaption;
        ResizeCaption(pet, EventArgs.Empty);
        pet.PreviewMouseLeftButtonDown += LeftDown;
        pet.PreviewMouseLeftButtonUp += LeftUp;
        pet.PreviewMouseMove += Move;
        pet.PreviewMouseRightButtonDown += RightDown;
        pet.LostMouseCapture += LostCapture;
    }

    private void Minimize()
    {
        if (window == null || Minimized) return;
        previousTaskbar = window.ShowInTaskbar;
        previousTitle = window.Title;
        window.Title = "VPet · Agent mode";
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
        bubble.IsOpen = enabled && !Minimized && pet.IsVisible;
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
        bubble.IsOpen = value && !Minimized && pet.IsVisible;
        if (!value) { modeMenu.IsOpen = false; CancelClick(); }
    }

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
        bubble.IsOpen = enabled && !Minimized && pet.IsVisible;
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
        down = e.GetPosition(pet);
        pet.CaptureMouse();
    }

    private void LeftUp(object sender, MouseButtonEventArgs e)
    {
        if (!enabled) return;
        e.Handled = true;
        bool click = down.HasValue && pet.IsMouseOver;
        CancelClick();
        if (click) openChat();
    }

    private void Move(object sender, MouseEventArgs e)
    {
        if (!enabled) return;
        e.Handled = true;
        if (down == null || e.LeftButton != MouseButtonState.Pressed || window == null) return;
        var delta = e.GetPosition(pet) - down.Value;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        CancelClick();
        window.DragMove();
    }

    private void LostCapture(object sender, MouseEventArgs e) => down = null;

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
        pet.SizeChanged -= ResizeCaption;
        pet.PreviewMouseLeftButtonDown -= LeftDown;
        pet.PreviewMouseLeftButtonUp -= LeftUp;
        pet.PreviewMouseMove -= Move;
        pet.PreviewMouseRightButtonDown -= RightDown;
        pet.LostMouseCapture -= LostCapture;
        pet.ToolBar?.MenuSetting.Items.Remove(workItem);
        pet.ToolBar?.MenuSetting.Items.Remove(paletteItem);
        pet.ToolBar?.MenuSetting.Items.Remove(zoomItem);
    }
}
