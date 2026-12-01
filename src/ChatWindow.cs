using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace VPetCompanion;

internal static class ChatWindow
{
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);

    internal static IntPtr Find(string? profile)
    {
        // Each Electron profile owns an app-server. Follow its parent chain to the
        // ChatGPT window, including the case where two windows share the same title.
        var windows = new Dictionary<int, IntPtr>();
        foreach (var process in Process.GetProcessesByName("ChatGPT"))
        {
            using (process)
            {
                try
                {
                    if (process.MainWindowHandle != IntPtr.Zero && process.MainModule?.FileName
                        .Contains(@"\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) == true)
                        windows[process.Id] = process.MainWindowHandle;
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }
        if (windows.Count <= 1) return windows.Values.FirstOrDefault();
        var locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator")!;
        dynamic locator = Activator.CreateInstance(locatorType)!;
        dynamic service = locator.ConnectServer(".", @"root\cimv2");
        var parents = new Dictionary<int, int>();
        var servers = new List<int>();
        profile ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        foreach (dynamic row in service.ExecQuery(
            "SELECT ProcessId,ParentProcessId,CommandLine,Name FROM Win32_Process WHERE Name='ChatGPT.exe' OR Name='codex.exe'"))
        {
            int id = (int)row.Properties_.Item("ProcessId").Value;
            parents[id] = (int)row.Properties_.Item("ParentProcessId").Value;
            if ((string)row.Properties_.Item("Name").Value != "codex.exe") continue;
            string command = row.Properties_.Item("CommandLine").Value ?? "";
            if (command.Contains(" app-server ") && command.Contains(profile, StringComparison.OrdinalIgnoreCase))
                servers.Add(id);
        }
        foreach (var server in servers)
        {
            var seen = new HashSet<int>();
            int pid = server;
            while (seen.Add(pid) && parents.TryGetValue(pid, out pid))
                if (windows.TryGetValue(pid, out var handle)) return handle;
        }
        return IntPtr.Zero;
    }

    private static IntPtr FindClaude()
    {
        foreach (var process in Process.GetProcessesByName("claude"))
            using (process)
            {
                try
                {
                    if (process.MainWindowHandle != IntPtr.Zero &&
                        string.Equals(Path.GetFileName(process.MainModule?.FileName), "claude.exe", StringComparison.OrdinalIgnoreCase))
                        return process.MainWindowHandle;
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        return IntPtr.Zero;
    }

    public static bool Open(string? profile, bool claude = false)
    {
        try
        {
            var window = claude ? FindClaude() : Find(profile);
            if (window != IntPtr.Zero)
            {
                if (IsIconic(window)) ShowWindowAsync(window, 9);
                return SetForegroundWindow(window);
            }
            Process.Start(new ProcessStartInfo("explorer.exe", claude ? @"shell:AppsFolder\Claude_pzs8sxrjxfjjc!Claude" : @"shell:AppsFolder\OpenAI.Codex_2p2nqsd0c76g0!App")
                { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is COMException or System.ComponentModel.Win32Exception or
            InvalidOperationException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return false; }
    }
}
