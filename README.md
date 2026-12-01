# VPet Agent Companion

A Windows alternative to the built-in Codex pet that also follows **Claude Code**. Keep Purple beside your editor for Codex, add Orange for Claude, or use either one on its own.

![Purple writes code at a desk while Orange crawls across the desktop waiting for the next Claude prompt.](docs/images/companions.gif)

**[Download the Windows plugin](https://github.com/jiahaozhang2025/vpet-agent-companion/releases/latest/download/vpet-agent-companion-windows.zip)** · [Installation guide](docs/setup.md#install-on-windows) · [Connect Claude over SSH](docs/setup.md#connect-claude-code-and-start-orange)

### What the pets tell you

- **Purple follows Codex through a turn.** Watch it think, sit down to write code, run a command, and celebrate when the turn finishes.
- **Orange watches local and SSH Claude Code sessions.** If one needs your input while another is working, Orange shows **Waiting for you**. Right-click **Sessions…** to see which one.
- **Hover for the status. Click to open the app.** Both pets can wander while waiting. Right-click **Stay here** to keep one in place, then drag it wherever you like.

## Install on Windows

Install [VPet from Steam](https://store.steampowered.com/app/1920960/VPet/) and Python 3.8+. Extract the plugin ZIP, copy `1190_ChatWork` into VPet’s `mod` folder, then enable **Chat Work Companion** and **Enable code plugin** in VPet’s mod settings. Restart VPet with the default VUP character.

From PowerShell in the extracted folder, connect the app you use.

**Codex** · Run `python configure.py --desktop` and start a new turn.

<a id="connect-claude-code-and-start-orange"></a>

**Claude Code** · Run the launcher with your VPet path once. After that, `python claude_pet.py` starts Orange with the same settings.

```powershell
python claude_pet.py --vpet "C:\path\to\VPet-Simulator.Windows.exe"
```

### Make it yours

Right-click **Color palette…** to customize hair, eyes, outfit, and hover bubble. **Zoom…** resizes both pet and bubble. Agent mode pauses hunger and thirst. Switch to **Play mode** to feed and play with your pet.

![Purple, Green, and Orange palette previews, each with a matching Waiting for you bubble.](docs/images/palette-previews.png)

[All controls](docs/setup.md#use-the-pet) · [Troubleshooting and uninstall](docs/setup.md#how-the-connection-works) · [Build from source](docs/setup.md#build-from-source)

## Credits

Built on **VPet** by LorisYounger and contributors. The original VUP character and animations shown above belong to the **VUP-Simulator team**. This independent plugin recolors their stock artwork at runtime. [Original VPet repository](https://github.com/LorisYounger/VPet) · [Upstream software license](https://github.com/LorisYounger/VPet/blob/main/LICENSE) · [Artwork credits and terms](docs/artwork.md)
