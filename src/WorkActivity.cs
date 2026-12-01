using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VPetCompanion;

internal enum Phase { Ready, Thinking, Coding, Command, Output, Reply, Tool, Done, Awaiting }

internal static class WorkActivity
{
    public static (string Text, string Graph, bool Loop) Look(this Phase phase) => phase switch
    {
        Phase.Awaiting => ("Waiting for you", "default", false),
        Phase.Thinking => ("Thinking…", "think", true),
        Phase.Coding => ("Writing code…", "workone", true),
        Phase.Command => ("Running a command…", "worktwo", true),
        Phase.Output => ("Waiting for output…", "boring", true),
        Phase.Reply => ("Writing a reply…", "calligraphy", true),
        Phase.Tool => ("Using a tool…", "study", true),
        Phase.Done => ("Finished!", "levelup", false),
        _ => ("Waiting for you", "default", false)
    };

    public static string Field(this JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString()! : "";

    private static readonly Regex WrappedTool = new(
        @"\btools\.(apply_patch|write_stdin|exec_command)\s*\(", RegexOptions.Compiled);
    private static readonly Regex ShellWrite = new(
        @"\b(Set-Content|Add-Content|Out-File|WriteAllText|WriteAllLines|write_text|write_bytes)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static Phase Classify(JsonElement payload)
    {
        var name = payload.Field("name").Split('.').Last();
        var input = payload.Field("input");
        // Code-mode wraps tools in JavaScript. Inspect only call syntax and file-write
        // indicators. Neither arguments, output, nor chat text go into the status bubble.
        if (name == "exec")
        {
            var calls = WrappedTool.Matches(input).Select(m => m.Groups[1].Value).ToArray();
            if (calls.Contains("apply_patch")) return Phase.Coding;
            if (calls.Contains("write_stdin")) return Phase.Output;
            if (calls.Contains("exec_command")) name = "exec_command";
        }
        return name switch
        {
            "request_user_input" => Phase.Awaiting,
            "apply_patch" => Phase.Coding,
            "exec_command" => ShellWrite.IsMatch(input.Length == 0 ? payload.Field("arguments") : input)
                ? Phase.Coding : Phase.Command,
            "write_stdin" or "wait" or "wait_agent" or "sleep" => Phase.Output,
            _ => Phase.Tool
        };
    }
}
