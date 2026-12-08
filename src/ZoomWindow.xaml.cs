using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Markup;

namespace VPetCompanion;

internal partial class ZoomWindow : Window
{
    public ZoomWindow(double current, Action<double> apply, AgentLanguage language)
    {
        InitializeComponent();
        Language = XmlLanguage.GetLanguage(language.CultureTag());
        Title = language.Text("VPet zoom");
        ZoomLabel.Content = language.Text("_Pet and dialogue zoom");
        AutomationProperties.SetName(ZoomSlider, language.Text("Pet and dialogue zoom"));
        DoneButton.Content = language.Text("Done");
        ResetButton.Content = language.Text("Reset to 100%");
        ZoomSlider.Minimum = Math.Min(ZoomSlider.Minimum, current);
        ZoomSlider.Maximum = Math.Max(ZoomSlider.Maximum, current);
        ZoomSlider.Value = current;
        ZoomSlider.ValueChanged += (_, e) => apply(e.NewValue);
        Loaded += (_, _) => ZoomSlider.Focus();
    }

    private void Reset_Click(object sender, RoutedEventArgs e) => ZoomSlider.Value = 1;
}
