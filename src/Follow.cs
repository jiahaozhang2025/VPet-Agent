using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace VPetCompanion;

/// <summary>Where each coding app keeps its records, and which app a pet follows.</summary>
internal static class Follow
{
    public static string Root { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VPetChatWork");

    /// <summary>Settings for the Claude Code reader, shared with the optional claude_pet.py launcher.</summary>
    public static string ClaudeFolder => Path.Combine(Root, "Claude");

    private static string RegisteredCodexHomes => Path.Combine(Root, "codex-homes.json");

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static string DefaultCodexHome =>
        Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } custom ? custom : Path.Combine(Home, ".codex");

    public static string DefaultClaudeHome =>
        Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } custom ? custom : Path.Combine(Home, ".claude");

    /// <summary>Codex profiles registered by configure.py, or the default profile when none are.</summary>
    public static string[] CodexHomes()
    {
        try
        {
            var homes = JsonSerializer.Deserialize<string[]>(File.ReadAllText(RegisteredCodexHomes))?
                .Where(h => !string.IsNullOrWhiteSpace(h)).ToArray();
            if (homes is { Length: > 0 }) return homes;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return new[] { DefaultCodexHome };
    }

    private static string ChoiceFile(string home) => Path.Combine(home, "follow.txt");

    /// <summary>True to follow Claude Code, false for Codex.</summary>
    public static bool LoadClaude(string home, bool claudeInstance)
    {
        try
        {
            switch (File.ReadAllText(ChoiceFile(home)).Trim())
            {
                case "claude": return true;
                case "codex": return false;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        if (claudeInstance) return true;
        if (File.Exists(RegisteredCodexHomes)) return false;
        // No choice yet: follow whichever app was used most recently.
        return LatestClaude() > LatestCodex();
    }

    public static void SaveClaude(string home, bool claude)
    {
        Directory.CreateDirectory(home);
        string file = ChoiceFile(home), pending = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(pending, claude ? "claude" : "codex");
        File.Move(pending, file, true);
    }

    private static DateTime LatestClaude()
    {
        try
        {
            var sessions = new DirectoryInfo(Path.Combine(DefaultClaudeHome, "sessions"));
            return sessions.Exists ? sessions.EnumerateFiles("*.json").Select(f => f.LastWriteTimeUtc)
                .DefaultIfEmpty(DateTime.MinValue).Max() : DateTime.MinValue;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return DateTime.MinValue; }
    }

    private static DateTime LatestCodex()
    {
        // Codex stores turns as sessions/YYYY/MM/DD/rollout-*.jsonl; only the newest day matters.
        try
        {
            var folder = new DirectoryInfo(Path.Combine(DefaultCodexHome, "sessions"));
            for (int depth = 0; depth < 3 && folder.Exists; depth++)
            {
                var newest = folder.EnumerateDirectories().MaxBy(d => d.Name, StringComparer.Ordinal);
                if (newest == null) return DateTime.MinValue;
                folder = newest;
            }
            return folder.Exists ? folder.EnumerateFiles("rollout-*.jsonl").Select(f => f.LastWriteTimeUtc)
                .DefaultIfEmpty(DateTime.MinValue).Max() : DateTime.MinValue;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return DateTime.MinValue; }
    }
}
