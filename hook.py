"""Forward only lifecycle metadata to the local VPet companion."""
import hashlib
import json
import os
from pathlib import Path
import sys
import time
import uuid


def forward(payload):
    event = payload.get("hook_event_name")
    session = payload.get("session_id")
    if event not in {"UserPromptSubmit", "Stop", "Interrupt", "SessionEnd"} or not session:
        return
    folder = Path(os.environ["LOCALAPPDATA"]) / "VPetChatWork" / "events"
    # Only enqueue when a running pet has refreshed its heartbeat recently.
    try:
        if time.time() - (folder / "online").stat().st_mtime > 20:
            return
    except FileNotFoundError:
        return
    def token(value):
        return hashlib.sha256(str(value).encode()).hexdigest()
    path = folder / f"{time.time_ns():020}-{uuid.uuid4().hex}.tmp"
    data = [event, token(session), token(payload["turn_id"]) if payload.get("turn_id") else ""]
    if event == "UserPromptSubmit":
        try:
            thread = str(uuid.UUID(str(session)))
        except ValueError:
            pass
        else:
            profile = os.environ.get("CODEX_HOME") or str(Path.home() / ".codex")
            data += [profile, thread, str(payload.get("cwd") or "")]
    path.write_text(json.dumps(data), encoding="utf-8")
    path.replace(path.with_suffix(".event"))


if __name__ == "__main__":
    try:
        forward(json.load(sys.stdin))
    except (ValueError, KeyError, OSError):
        pass
