using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace VPetCompanion;

internal partial class SessionsWindow : Window
{
    private sealed record Row(AgentSession Session, string Detail);
    private readonly string agent;
    private SessionSnapshot? previous;
    private AgentLanguage language;
    private bool userSelected;
    private bool refreshing;
    private string navigationError = "";

    public SessionsWindow(string agent)
    {
        InitializeComponent();
        this.agent = agent;
        OpenButton.IsEnabled = false;
    }

    public void Refresh(SessionSnapshot snapshot, AgentLanguage value)
    {
        if (value == language && previous != null && (previous == snapshot ||
            (previous.Sessions.SequenceEqual(snapshot.Sessions) && previous.Errors.SequenceEqual(snapshot.Errors)))) return;
        if (previous == null || value != language)
        {
            language = value;
            Language = XmlLanguage.GetLanguage(language.CultureTag());
            Title = string.Format(language.Text("{0} sessions"), agent);
            System.Windows.Automation.AutomationProperties.SetName(SessionList, Title);
        }
        var selected = userSelected ? (SessionList.SelectedItem as Row)?.Session : null;
        refreshing = true;
        try
        {
            previous = snapshot;
            var rows = snapshot.Sessions.Select(s => new Row(s, s.Detail(language))).ToArray();
            Heading.Text = string.Format(language.Text("{0} waiting · {1} working"),
                snapshot.Sessions.Count(s => s.NeedsInput), snapshot.Sessions.Count(s => s.State == "Working"));
            SessionList.ItemsSource = rows;
            SessionList.SelectedItem = rows.FirstOrDefault(row => row.Session.Id == selected?.Id) ?? rows.FirstOrDefault();
            ShowSelection();
        }
        finally { refreshing = false; }
    }

    private void Selection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (refreshing) return;
        userSelected = true;
        navigationError = "";
        ShowSelection();
    }

    private void ShowSelection()
    {
        var session = (SessionList.SelectedItem as Row)?.Session;
        OpenButton.IsEnabled = session != null;
        OpenButton.Content = language.Text(session?.Action ?? "Open session");
        Message.Text = navigationError.Length > 0
            ? language.Text("Could not open this session.") + " " + language.Text(navigationError)
            : previous is { Errors.Length: > 0 }
                ? string.Join(Environment.NewLine, previous.Errors.Select(error => language.ConnectionMessage(error)))
                : previous is { Sessions.Length: 0 } ? language.Text("No active sessions.") : "";
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (SessionList.SelectedItem is not Row row) return;
        try { row.Session.Open(); Close(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or System.IO.IOException)
        { navigationError = ex.Message; ShowSelection(); }
    }
}
