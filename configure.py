"""Connect VPet to a local Codex desktop profile or register lifecycle hooks."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile


def register_desktop(home):
    directory = Path(os.environ["LOCALAPPDATA"]) / "VPetChatWork"
    directory.mkdir(parents=True, exist_ok=True)
    path = directory / "codex-homes.json"
    homes = json.loads(path.read_text(encoding="utf-8-sig")) if path.exists() else []
    if any(Path(existing).resolve() == home for existing in homes):
        return path
    homes.append(str(home))
    with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=directory, delete=False) as out:
        pending = Path(out.name)
        json.dump(homes, out, indent=2)
    try:
        pending.replace(path)
    finally:
        pending.unlink(missing_ok=True)
    return path


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("project", type=Path, nargs="?", help="path to a single Codex project")
    parser.add_argument("--global", dest="user_hooks", action="store_true", help="register for all local chats in this Codex profile")
    parser.add_argument("--desktop", action="store_true", help="connect VPet to the current local Codex profile's turn records")
    args = parser.parse_args()
    if sum((args.desktop, args.user_hooks, args.project is not None)) != 1:
        parser.error("pass a project path, --global, or --desktop")
    codex_home = os.environ.get("CODEX_HOME")
    home = Path(codex_home).expanduser().resolve() if codex_home else Path.home() / ".codex"
    if args.desktop:
        print(register_desktop(home))
        return
    if args.user_hooks:
        directory = home
    else:
        directory = args.project.resolve(strict=True) / ".codex"
    path = directory / "hooks.json"
    script = Path(__file__).resolve().with_name("hook.py")
    # Use forward slashes, accepted by Windows, also valid inside shell quotes.
    exe = Path(sys.executable).as_posix()
    command = subprocess.list2cmdline([exe, script.as_posix()])
    previous = f'"{exe}" "{script.as_posix()}"'
    data = json.loads(path.read_text(encoding="utf-8-sig")) if path.exists() else {}
    hooks = data.setdefault("hooks", {})
    group = {"hooks": [{"type": "command", "command": command, "timeout": 3}]}
    changed = False
    for event in ("UserPromptSubmit", "Stop", "Interrupt", "SessionEnd"):
        groups = hooks.setdefault(event, [])
        if previous != command:
            old = {"hooks": [{"type": "command", "command": previous, "timeout": 3}]}
            if old in groups:
                groups.remove(old)
                changed = True
        if group not in groups:
            groups.append(group)
            changed = True
    if changed:
        path.parent.mkdir(parents=True, exist_ok=True)
        pending = path.with_suffix(".vpet.tmp")
        with pending.open("x", encoding="utf-8") as out:
            json.dump(data, out, indent=2)
            out.write("\n")
        pending.replace(path)
    print(path)


if __name__ == "__main__":
    main()
