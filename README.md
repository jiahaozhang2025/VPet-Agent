# VPet Agent Companion

Turn your Windows desktop pet into a companion for local Codex sessions. It sits down to write code, works at a screen while a command runs, celebrates a finished turn, and wanders while it waits for you. Switch back to Play mode to feed and play with it.

## Install on Windows

1. Install and run [VPet](https://store.steampowered.com/app/1920960/VPet/) once, then exit it. You’ll also need the local Codex desktop app or CLI and Python 3.8 or newer for setup.
2. Download [the plugin ZIP](https://github.com/jiahaozhang2025/vpet-agent-companion/releases/latest/download/vpet-agent-companion-windows.zip) and extract it into a folder you can keep.
3. Find the VPet installation folder containing `VPet-Simulator.Windows.exe`. On Steam, open VPet’s **Manage → Browse local files**. Copy the extracted **1190_ChatWork** folder into VPet’s **mod** folder. The DLL should now be at `mod\1190_ChatWork\plugin\VPetCompanion.dll`.
4. In the extracted folder, open PowerShell and run `python configure.py --desktop`. This connects the current Codex profile. If you use several profiles, run it once for each with that profile’s `CODEX_HOME` set.
5. Start VPet and open **Settings → Mod management (MOD管理) → Chat Work Companion**. Enable the mod and **Enable code plugin (启用代码插件)**, then restart VPet. Select VPet’s default VUP character to use the recoloring presets.
6. Start a **new Codex turn**. The bubble should change from **Waiting for you** to **Thinking…**, then follow the turn’s activity. On completion, the pet celebrates and returns to idle.

The plugin targets .NET 8 for Windows and builds against VPet’s published plugin interface 1.1.0.66. Desktop activity tracking requires a Codex profile that writes local session records.

## Use the pet

| Control | What it does |
| --- | --- |
| Left-click in Agent mode | Brings the connected Windows desktop app forward |
| Drag the pet | Moves it around the desktop |
| Right-click → Color palette… | Previews Purple, Green, Orange, or Original. Customize hair, eyes, clothing, and speech-bubble colors. |
| Right-click → Zoom… | Resizes the character and the dialogue box together |
| Right-click → Minimize to taskbar | Hides the companion until you restore it from the taskbar |
| Right-click → Switch to Play mode | Resumes the VPet simulation. Return through **System → Switch to Agent mode**. |

Agent mode pauses the normal simulation, including hunger and thirst. The pet can still wander if movement is enabled. The bubble distinguishes thinking, writing code, running a command, waiting for output, using a tool, and writing a reply. With several active chats, the pet follows the most recently active one and waits until the last one finishes to celebrate.

## How the connection works

The plugin reads session records under each connected profile’s `sessions` directory on your computer. It uses activity types and tool calls to choose animations. The bubble shows short activity labels. Profile registrations, palette settings, mode, and the live status file are kept under `%LOCALAPPDATA%\VPetChatWork`. Purple, Green, and Orange are appearance presets. All three follow the same Codex connection.

**Optional CLI hooks.** For sessions without local activity records, run `python configure.py --global` for the current profile, or `python configure.py "C:\path\to\project"` for one project. Keep `configure.py` and `hook.py` in their extracted location and review the registered hooks in Codex. Hooks report starts, finishes, and interruptions using hashed identifiers. Detailed tool animations use desktop session records.

**If the pet stays idle**, check that Agent mode is active, that the setup command registered the profile used by your chat, and that VPet restarted after setup. A running plugin refreshes `%LOCALAPPDATA%\VPetChatWork\events\online`. If the file is missing or stale, check the code-plugin setting in VPet.

**To uninstall**, exit VPet and remove `mod\1190_ChatWork`. If you installed the optional hooks, remove their entries pointing to this plugin’s `hook.py` from your profile or project’s `hooks.json`. You can then remove the extracted folder. Your companion settings stay in `%LOCALAPPDATA%\VPetChatWork` for a future installation.

## Build from source

With the .NET 8 SDK (or a compatible newer SDK) and Python installed on Windows, run `python package.py` from the repository root. It restores the public NuGet dependency, builds the plugin, and writes the same installable layout to `dist/vpet-agent-companion-windows.zip`.

## Credits

**VPet** was created by LorisYounger and the VPet contributors. This independent plugin uses their Windows plugin interface and the VPet installation already on your computer. The upstream software is licensed under Apache 2.0. [Original repository](https://github.com/LorisYounger/VPet) · [Upstream license](https://github.com/LorisYounger/VPet/blob/main/LICENSE)

**The original VUP character and all stock animation artwork belong to the VUP-Simulator team.** The plugin recolors frames from your installation at runtime. The team publishes separate terms for attribution, commercial use, and redistribution of its artwork. [VUP-Simulator team](https://www.exlb.net/VUP-Simulator) · [Original artwork and authorization terms](https://github.com/LorisYounger/VPet/blob/main/README_en.md#animation-copyright-notice-and-authorization-terms)

The Purple and Orange color choices draw on Chinese fan depictions of GPT娘 and Claude娘. The existing VPet costume and animation frames supply the silhouettes. [AI娘 character references and artist credits](https://github.com/lmy414/ai-chan-sheets)
