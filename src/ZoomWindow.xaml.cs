using System;
using System.Windows;

namespace VPetCompanion;

internal partial class ZoomWindow : Window
{
    public ZoomWindow(double current, Action<double> apply)
    {
        InitializeComponent();
        ZoomSlider.Minimum = Math.Min(ZoomSlider.Minimum, current);
        ZoomSlider.Maximum = Math.Max(ZoomSlider.Maximum, current);
        ZoomSlider.Value = current;
        ZoomSlider.ValueChanged += (_, e) => apply(e.NewValue);
        Loaded += (_, _) => ZoomSlider.Focus();
    }

    private void Reset_Click(object sender, RoutedEventArgs e) => ZoomSlider.Value = 1;
}
