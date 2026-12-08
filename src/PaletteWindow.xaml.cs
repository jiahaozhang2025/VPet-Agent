using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace VPetCompanion;

internal partial class PaletteWindow : Window
{
    private readonly Dictionary<string,(TextBox Hex, Button Swatch)> fields = new();
    private readonly Action<PaletteSettings> save;
    private readonly AgentLanguage language;
    private readonly BitmapSource? original;
    private PaletteSettings draft;
    private bool updating;
    private PetPalette? previewColors;

    public PaletteWindow(PaletteSettings current, Action<PaletteSettings> save, AgentLanguage language)
    {
        InitializeComponent();
        this.language = language;
        Language = XmlLanguage.GetLanguage(language.CultureTag());
        Title = language.Text("VPet color palette");
        Heading.Text = language.Text("Color palette");
        ProfileLabel.Content = language.Text("_Pet");
        AutomationProperties.SetName(Profile, language.Text("Pet preset"));
        AutomationProperties.SetName(Preview, language.Text("Pet color preview"));
        Reset.Content = language.Text("Reset colors");
        CharacterHeading.Text = language.Text("Character");
        BubbleHeading.Text = language.Text("Speech bubble");
        CancelButton.Content = language.Text("Cancel");
        SaveButton.Content = language.Text("Save palette");
        this.save=save;
        draft=current;
        var folder=Path.Combine(AppContext.BaseDirectory,"mod","0000_core","pet","vup","Default","Nomal","1");
        if (Directory.Exists(folder) && Directory.EnumerateFiles(folder,"*.png").Order().FirstOrDefault() is string file)
        {
            var image=new BitmapImage();
            image.BeginInit();
            image.CacheOption=BitmapCacheOption.OnLoad;
            image.DecodePixelWidth=260;
            image.UriSource=new Uri(file);
            image.EndInit();
            image.Freeze();
            original=image;
        }

        void AddField(StackPanel group, string name)
        {
            var row=new DockPanel { Margin=new Thickness(0,5,0,5) };
            var hex=new TextBox { Width=84, MaxLength=7, Padding=new Thickness(5,3,5,3),
                FontFamily=new FontFamily("Consolas"), VerticalContentAlignment=VerticalAlignment.Center };
            var label = language.Text(name);
            var chooseColor = string.Format(language.Text("Choose {0} color"), label.ToLowerInvariant());
            var swatch=new Button { Width=36, Height=28, Margin=new Thickness(6,0,0,0), ToolTip=chooseColor };
            AutomationProperties.SetName(hex, string.Format(language.Text("{0} hex color"), label));
            AutomationProperties.SetName(swatch, chooseColor);
            DockPanel.SetDock(swatch,Dock.Right);
            DockPanel.SetDock(hex,Dock.Right);
            row.Children.Add(swatch);
            row.Children.Add(hex);
            row.Children.Add(new TextBlock {Text=label, VerticalAlignment=VerticalAlignment.Center});
            group.Children.Add(row);
            fields.Add(name,(hex,swatch));
            swatch.Click+=(_,_)=>Pick(hex);
            hex.TextChanged+=(_,_)=>ReadFields();
        }
        foreach (var name in new[]{"Hair","Eyes","Fabric","Bow & skirt"}) AddField(CharacterFields, name);
        foreach (var name in new[]{"Background","Outline","Text","Kitten"}) AddField(BubbleFields, name);
        Profile.ItemsSource = new[] { "Purple", "Green", "Orange", "Original" }
            .Select(name => new KeyValuePair<string, string>(name, language.Text(name))).ToArray();
        Profile.SelectedValue = current.Selected;
        Profile.SelectionChanged += (_, _) =>
        {
            if (Profile.SelectedValue is not string preset) return;
            draft = draft with { Selected = preset };
            ShowColors(draft.Current);
        };
        ShowColors(draft.Current);
    }

    private void ShowColors(PetPalette p)
    {
        updating=true;
        try
        {
            fields["Hair"].Hex.Text=p.Hair;
            fields["Eyes"].Hex.Text=p.Eyes;
            fields["Fabric"].Hex.Text=p.Fabric;
            fields["Bow & skirt"].Hex.Text=p.Trim;
            fields["Background"].Hex.Text=p.Bubble.Background;
            fields["Outline"].Hex.Text=p.Bubble.Outline;
            fields["Text"].Hex.Text=p.Bubble.Text;
            fields["Kitten"].Hex.Text=p.Bubble.Accent;
            CharacterFields.IsEnabled=draft.Selected!="Original";
        }
        finally { updating=false; }
        ReadFields();
    }

    private void ReadFields()
    {
        if (updating) return;
        bool valid=true;
        foreach(var (hex,button) in fields.Values)
        {
            bool good=PetPalette.Valid(hex.Text);
            hex.BorderBrush=good ? SystemColors.ControlDarkBrush : Brushes.Firebrick;
            if (good) button.Content=new Border { Width=21,Height=15,CornerRadius=new CornerRadius(3),
                Background=new SolidColorBrush(PetPalette.ColorOf(hex.Text)) };
            valid &= good;
        }
        SaveButton.IsEnabled=valid;
        Error.Text=valid ? "" : language.Text("Use #RRGGBB for each color.");
        if (!valid) return;
        string Value(string key)=>fields[key].Hex.Text.ToUpperInvariant();
        var bubble = new BubbleColors(Value("Background"), Value("Outline"), Value("Text"), Value("Kitten"));
        var palette = new PetPalette(Value("Hair"), Value("Eyes"), Value("Fabric"), Value("Bow & skirt"), bubble);
        draft = draft.WithCurrent(palette);
        BubblePreview.Content = new BalloonStatus(Phase.Ready, language.Text("Waiting for you"), bubble);
        if (original != null && !palette.SameSprite(previewColors))
            Preview.Source = new SpriteColors(palette).Apply(original);
        previewColors = palette;
    }

    private void Pick(TextBox hex)
    {
        using var dialog=new Forms.ColorDialog { FullOpen=true, Color=PetPalette.Valid(hex.Text)
            ? System.Drawing.ColorTranslator.FromHtml(hex.Text) : System.Drawing.Color.White };
        if (dialog.ShowDialog(new DialogOwner(this))==Forms.DialogResult.OK)
            hex.Text=$"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
    }

    private sealed class DialogOwner(Window window) : Forms.IWin32Window
    {
        public IntPtr Handle => new System.Windows.Interop.WindowInteropHelper(window).Handle;
    }

    private void Reset_Click(object sender,RoutedEventArgs e) =>
        ShowColors((PaletteSettings.Default with { Selected = draft.Selected }).Current);

    private void Save_Click(object sender,RoutedEventArgs e)
    {
        try { save(draft); Close(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Error.Text=language.Text("Could not save the palette.")+" "+ex.Message; }
    }
}
