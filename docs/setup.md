# Setup and controls

## Install on Windows

1. Install and run [VPet](https://store.steampowered.com/app/1920960/VPet/) once, then exit it. Python 3.8 or newer is only needed for the optional extras below.
2. Download [the plugin ZIP](https://github.com/jiahaozhang2025/VPet-Agent/releases/latest/download/VPet-Agent-windows.zip) and extract it into a folder you can keep.
3. Find the VPet installation folder containing `VPet-Simulator.Windows.exe`. On Steam, open VPet’s **Manage → Browse local files**. Copy the extracted **VPet-Agent** folder into VPet’s **mod** folder. The DLL should now be at `mod\VPet-Agent\plugin\VPetCompanion.dll`.
4. Start VPet and open **Settings → Mod management (MOD管理) → VPet-Agent**. Enable the mod and **Enable code plugin (启用代码插件)**, then restart VPet. Select VPet’s default VUP character to use the recoloring presets.

The `VPet-Agent` folder contains `info.lps`, which gives VPet the name shown in mod settings, and `plugin/VPetCompanion.dll`, which connects session activity to the pet’s animations and controls.

### Choose which app the pet follows

The first time it starts, the pet follows whichever of Codex and Claude Code you used most recently. To switch, right-click the pet and choose **Follow Codex** or **Follow Claude Code**. In Play mode the same choice is under **System → Follow**. You can also select VPet-Agent in mod settings and click **MOD设置 (Mod settings)**. Each pet remembers its choice.

Agent mode follows VPet’s language setting in Play mode. Its menus, status messages, and dialogs support English, Simplified Chinese, and Traditional Chinese.

### Upgrading from Chat Work Companion

Exit each running pet. In VPet’s `mod` directory, rename the old `1190_ChatWork` folder to `VPet-Agent`, then copy the new release over it. Enable **VPet-Agent** and **Enable code plugin** in mod settings for each VPet profile you use. Your existing agent connections, palettes, and saved positions carry over.

## Connect Codex

Choose **Follow Codex**. The pet reads your default Codex profile, `%USERPROFILE%\.codex` (or `CODEX_HOME` if set), with no setup. Start a new turn and hover over the pet to see its status change.

To follow other or several profiles, open PowerShell in the extracted folder and run `python configure.py --desktop` once per profile with its `CODEX_HOME` set. Once any profile is registered this way, the pet reads only the registered profiles.

Desktop activity tracking requires a Codex profile that writes local session records.

<a id="connect-claude-code-and-start-orange"></a>

## Connect Claude Code

Choose **Follow Claude Code**. The pet reads Claude Code’s local status records from `CLAUDE_CONFIG_DIR` or `%USERPROFILE%\.claude` with no setup. This covers Claude Code in Claude Desktop and in local terminals.

### Second pet and SSH sessions (optional, needs Python)

To run a separate Orange pet for Claude Code next to a Codex pet, or to include SSH sessions, use the launcher. Open PowerShell in the extracted release folder and start it with the path to your VPet executable. Only the first launch needs the path. Once the launcher is set up, every pet that follows Claude Code uses its sources.

```powershell
python claude_pet.py --vpet "C:\path\to\VPet-Simulator.Windows.exe"
```

On subsequent launches, run `python claude_pet.py`. This companion has its own VPet save, zoom, mode, and palette. The launcher remembers its sources. Local collection reads Claude Code’s `sessions/<pid>.json` status records from `CLAUDE_CONFIG_DIR` or `~/.claude`. It checks process identity to discard exited sessions. Claude Code writes these records automatically on supported versions.

To include SSH sessions, run the launcher with the same OpenSSH alias you use to reach the machine running Claude. Repeat `--ssh` for each host. The SSH reader needs Python 3.8+ and a known host key and login that works with `ssh -o BatchMode=yes my-server true`. It streams status over SSH and exits when disconnected. On a load-balanced cluster, choose the actual login or compute node running the sessions. You can supply an OpenSSH config with `--ssh-config`.

```powershell
python claude_pet.py --ssh my-server
```

If the remote home is already mounted on Windows, `python claude_pet.py --ssh-home "Z:\home\me\.claude"` also picks up SSH conversations managed by Claude Desktop. This fallback uses the last reported state, a matching Desktop attachment and a 24-hour update window. The direct SSH reader checks the live process and takes precedence for its node. Plain remote terminal sessions need the direct reader. Use `--local-home` or repeat `--desktop-data` to supply custom Claude configuration or Desktop data directories.

Left-click the pet to bring Claude Desktop forward. To browse waiting and working sessions, right-click and choose **Sessions…**. Requests for input and idle sessions awaiting your next prompt come first. **Open session** takes Desktop users to the selected conversation, including its SSH connection. For a terminal-only conversation the picker offers **Attach in terminal** for a background agent or **Resume in terminal** for a foreground session. Resume opens a new terminal view of that conversation. Terminal actions require Windows Terminal and the Claude CLI on the relevant machine.

The companion reads Claude Code status metadata, including the session ID, title and working directory. It does not need your chat transcripts, credentials, API key or a prompt in each session. Source connection errors appear in the picker. This integration covers Claude Code in Desktop and terminals.

## Use the pet

| Control | What it does |
| --- | --- |
| Left-click in Agent mode | Brings the connected desktop app forward. |
| Drag the pet | Picks up the pet, shows its carry animation, and sets it down on release |
| Hover over the pet | Shows its current status bubble until the pointer leaves |
| Right-click → Sessions… | Opens the waiting and working session list |
| Right-click → Stay here | Keeps this pet where you place it. Drag to reposition it. In Play mode, find the same switch under **System**. Each pet remembers its spot after restart if that part of the desktop is still available. |
| Right-click → Follow Codex / Follow Claude Code | Chooses which app this pet follows. In Play mode, find it under **System → Follow**. |
| Right-click → Color palette… | Previews Purple, Green, Orange, or Original. Customize hair, eyes, clothing, and speech-bubble colors. |
| Right-click → Zoom… | Resizes the character and the dialogue box together |
| Right-click → Minimize to taskbar | Hides the companion until you restore it from the taskbar |
| Right-click → Switch to Play mode | Resumes the VPet simulation. Return through **System → Switch to Agent mode**. |
| Right-click → Exit VPet | Closes VPet. Agent mode hides VPet’s own toolbar, so its exit is here. |

Agent mode pauses the normal simulation, including hunger and thirst. While waiting, the pet uses VPet’s stock idle animations and, when movement is enabled, its walks, crawls, and edge moves. The bubble distinguishes thinking, writing code, running a command, waiting for output, using a tool, and writing a reply. A session waiting for you takes priority over a working one. The session picker keeps a manual selection as activity changes.

## How the connection works

For Codex, the plugin reads session records under each connected profile’s `sessions` directory on your computer. It uses activity types and tool calls to choose animations. The bubble shows short activity labels. Profile registrations, palette settings, mode, and the live status file are kept under `%LOCALAPPDATA%\VPetChatWork`. Palette selection controls appearance. Each VPet instance follows its own agent connection.

**Optional CLI hooks.** For sessions without local activity records, run `python configure.py --global` for the current profile, or `python configure.py "C:\path\to\project"` for one project. Keep `configure.py` and `hook.py` in their extracted location and review the registered hooks in Codex. Hooks correlate events using hashed identifiers. A prompt-start event also supplies the local thread ID and project path for navigation. Detailed tool animations use desktop session records.

**If the pet stays idle**, check that Agent mode is active, that the setup command registered the profile used by your chat, and that VPet restarted after setup. A running plugin refreshes `%LOCALAPPDATA%\VPetChatWork\events\online`. If the file is missing or stale, check the code-plugin setting in VPet.

**To uninstall**, exit VPet and remove `mod\VPet-Agent`. If you installed the optional hooks, remove their entries pointing to this plugin’s `hook.py` from your profile or project’s `hooks.json`. You can then remove the extracted folder. Your companion settings stay in `%LOCALAPPDATA%\VPetChatWork` for a future installation.

## Build from source

The plugin targets .NET 8 for Windows and builds against VPet’s published plugin interface 1.1.0.66. With the .NET 8 SDK (or a compatible newer SDK) and Python installed on Windows, run `python package.py` from the repository root. It restores the public NuGet dependency, builds the plugin, and writes the same installable layout to `dist/VPet-Agent-windows.zip`.
