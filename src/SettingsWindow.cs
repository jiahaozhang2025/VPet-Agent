using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace VPetCompanion;

/// <summary>Opened from VPet's mod settings (MOD设置): which app to follow, plus the palette.</summary>
internal sealed class SettingsWindow : Window
{
    private readonly RadioButton codex = new() { Content = "Codex", Margin = new Thickness(0, 6, 0, 0) };
    private readonly RadioButton claude = new() { Content = "Claude Code", Margin = new Thickness(0, 10, 0, 0) };
    private readonly Action<AgentLanguage> localize;
    private AgentLanguage? language;

    public SettingsWindow(bool followClaude, Action<bool> changeFollow, Action openPalette)
    {
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(0xFB, 0xF8, 0xF3));
        Foreground = new SolidColorBrush(Color.FromRgb(0x42, 0x36, 0x3A));
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        UseLayoutRounding = true;

        var muted = new SolidColorBrush(Color.FromRgb(0x7A, 0x6A, 0x70));
        TextBlock Note() => new()
        { Foreground = muted, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(22, 2, 0, 0) };

        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        var heading = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold };
        var explanation = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4)
        };
        var codexNote = Note();
        var claudeNote = Note();
        panel.Children.Add(heading);
        panel.Children.Add(explanation);
        panel.Children.Add(codex);
        panel.Children.Add(codexNote);
        panel.Children.Add(claude);
        panel.Children.Add(claudeNote);
        bool launcher = File.Exists(Path.Combine(Follow.ClaudeFolder, "connection.json"));
        string codexPaths = string.Join(", ", Follow.CodexHomes().Select(h => Path.Combine(h, "sessions")));
        string claudePath = Path.Combine(Follow.DefaultClaudeHome, "sessions");

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var palette = new Button { Padding = new Thickness(10, 4, 10, 4) };
        palette.Click += (_, _) => openPalette();
        var close = new Button { Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsCancel = true, IsDefault = true };
        close.Click += (_, _) => Close();
        buttons.Children.Add(palette);
        buttons.Children.Add(close);
        panel.Children.Add(buttons);
        Content = panel;

        localize = text =>
        {
            Title = text.Text("VPet-Agent settings");
            heading.Text = text.Text("Follow");
            explanation.Text = text.Text("In Agent mode the pet shows what this app is doing. Play mode is regular VPet.");
            codexNote.Text = string.Format(text.Text("Reads turn records in {0}"), codexPaths);
            claudeNote.Text = launcher
                ? text.Text("Uses the sources set up with claude_pet.py, including SSH hosts.")
                : string.Format(text.Text("Reads status records in {0}. For SSH sessions, see claude_pet.py in the setup guide."), claudePath);
            palette.Content = text.Text("Color palette…");
            close.Content = text.Text("Close");
        };

        ShowFollow(followClaude);
        codex.Checked += (_, _) => changeFollow(false);
        claude.Checked += (_, _) => changeFollow(true);
    }

    public void SetLanguage(AgentLanguage value)
    {
        if (language == value) return;
        language = value;
        Language = XmlLanguage.GetLanguage(value.CultureTag());
        localize(value);
    }

    public void ShowFollow(bool followClaude)
    {
        codex.IsChecked = !followClaude;
        claude.IsChecked = followClaude;
    }
}
