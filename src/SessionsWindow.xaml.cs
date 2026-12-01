using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace VPetCompanion;

internal partial class SessionsWindow : Window
{
    private SessionSnapshot? previous;
    private bool userSelected;
    private bool refreshing;
    private string navigationError = "";

    public SessionsWindow(string agent)
    {
        InitializeComponent();
        Title = agent + " sessions";
        System.Windows.Automation.AutomationProperties.SetName(SessionList, Title);
        OpenButton.IsEnabled = false;
    }

    public void Refresh(SessionSnapshot snapshot)
    {
        if (previous == snapshot) return;
        if (previous != null && previous.Sessions.SequenceEqual(snapshot.Sessions) &&
            previous.Errors.SequenceEqual(snapshot.Errors)) return;
        var selected = userSelected ? SessionList.SelectedItem as AgentSession : null;
        refreshing = true;
        try
        {
            previous = snapshot;
            var sessions = snapshot.Sessions;
            Heading.Text = $"{sessions.Count(s => s.NeedsInput)} waiting · {sessions.Count(s => s.State == "Working")} working";
            SessionList.ItemsSource = sessions;
            SessionList.SelectedItem = sessions.FirstOrDefault(s => s.Id == selected?.Id) ?? sessions.FirstOrDefault();
            Message.Text = navigationError.Length > 0 ? navigationError : snapshot.Errors.Length > 0 ?
                string.Join(Environment.NewLine, snapshot.Errors) : sessions.Length == 0 ? "No active sessions." : "";
        }
        finally { refreshing = false; }
    }

    private void Selection_Changed(object sender, SelectionChangedEventArgs e)
    {
        var session = SessionList.SelectedItem as AgentSession;
        if (!refreshing) { userSelected = true; navigationError = ""; Message.Text = previous == null ? "" : string.Join(Environment.NewLine, previous.Errors); }
        OpenButton.IsEnabled = session != null;
        OpenButton.Content = session?.Action ?? "Open session";
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (SessionList.SelectedItem is not AgentSession session) return;
        try { session.Open(); Close(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or System.IO.IOException)
        { Message.Text = navigationError = "Could not open this session. " + ex.Message; }
    }
}
