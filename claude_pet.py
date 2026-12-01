"""Start the Orange VPet and collect Claude Code's session status records."""
import argparse
import ctypes
import json
import os
import re
import shutil
import subprocess
import sys
import threading
import time
from pathlib import Path
from tempfile import NamedTemporaryFile
from uuid import UUID

PREFIX = "vpet-claude"


def guid(value):
    try:
        return str(UUID(str(value)))
    except ValueError:
        return ""


def read_json(path):
    with path.open(encoding="utf-8-sig") as stream:
        return json.load(stream)


def write_json(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    with NamedTemporaryFile(mode="w", encoding="utf-8", dir=path.parent, delete=False) as f:
        json.dump(data, f, ensure_ascii=True)
        temporary = Path(f.name)
    try:
        os.replace(temporary, path)
    finally:
        temporary.unlink(missing_ok=True)


def process_matches(pid, start):
    # PID reuse is common on busy SSH machines. Compare the same creation clock Claude records.
    if sys.platform == "win32":
        from ctypes import wintypes
        kernel = ctypes.WinDLL("kernel32", use_last_error=True)
        kernel.OpenProcess.restype = wintypes.HANDLE
        handle = kernel.OpenProcess(0x1000, False, pid)
        if not handle:
            return False
        try:
            times = [wintypes.FILETIME() for _ in range(4)]
            ok = kernel.GetProcessTimes(wintypes.HANDLE(handle), *(ctypes.byref(t) for t in times))
            born = (times[0].dwHighDateTime << 32) | times[0].dwLowDateTime
            return bool(ok) and (not start or str(born) == str(start))
        finally:
            kernel.CloseHandle(wintypes.HANDLE(handle))
    if sys.platform.startswith("linux"):
        stat = Path("/proc") / str(pid) / "stat"
        fields = stat.read_text().rsplit(")", 1)[1].split()
        return fields[0] != "Z" and (not start or fields[19] == str(start))
    os.kill(pid, 0)
    return True


def linux_domain():
    if sys.platform.startswith("linux"):
        try:
            return "linux:" + Path("/etc/machine-id").read_text().strip() + ":" + os.readlink("/proc/self/ns/pid")
        except OSError:
            pass
    return ""


def records(root, shared=False):
    result = []
    domain = linux_domain()
    for path in root.iterdir():
        if path.suffix != ".json" or not path.stem.isdigit():
            continue
        try:
            d = read_json(path)
            pid = int(path.stem)
            if not shared and domain and d.get("pidDomain") and d["pidDomain"] != domain:
                continue
            if d.get("pid") != pid or (not shared and not process_matches(pid, d.get("procStart"))):
                continue
            sid = guid(d.get("sessionId"))
            if not sid or d.get("kind") not in ("interactive", "background", "assistant", None):
                continue
            desktop = str(d.get("hostSessionId") or "")
            desktop = desktop if desktop.startswith("local_") and guid(desktop[6:]) else ""
            status = d.get("status")
            if status in ("idle", "waiting", "needs_input", "requires_action", "blocked", "waiting_for_input", "permission"):
                state = "Idle" if status == "idle" else "Waiting"
            elif status in ("busy", "running", "working"):
                state = "Working"
            else:
                state = "Unknown"
            cwd = str(d.get("cwd") or "")
            result.append(dict(Id=sid, DesktopId=desktop, Title=str(d.get("name") or "")[:160],
                               Cwd=cwd, State=state, Updated=int(d.get("statusUpdatedAt") or
                               d.get("updatedAt") or path.stat().st_mtime*1000), Kind=d.get("kind") or "interactive", Pid=pid, Domain=d.get("pidDomain", "")))
        except (OSError, ValueError, TypeError, AttributeError, IndexError):
            continue
    return result


def remote():
    root = Path(os.environ.get("CLAUDE_CONFIG_DIR") or Path.home()/".claude")/"sessions"
    while True:
        print(json.dumps({"domain": linux_domain(), "rows": records(root) if root.exists() else []}), flush=True)
        time.sleep(3)


def ssh_watch(alias, config_file, report):
    # Keep one SSH transport open. The agent reads the PID table on that same host.
    script = Path(__file__).read_bytes()
    while True:
        try:
            cmd = ["ssh", *(["-F", config_file] if config_file else []), "-T", "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=yes",
                   "-o", "ConnectTimeout=8", "-o", "ServerAliveInterval=60", "-o", "ServerAliveCountMax=3",
                   alias, "python3 - --remote"]
            with subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                  stderr=subprocess.DEVNULL, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0)) as p:
                p.stdin.write(script)
                p.stdin.close()
                for line in p.stdout:
                    value = json.loads(line)
                    if isinstance(value, dict) and isinstance(value.get("rows"), list):
                        report(value["rows"], "", value["domain"])
        except (OSError, ValueError):
            pass
        report([], "SSH unavailable: " + alias, "")
        time.sleep(10)


class DesktopIndex:
    def __init__(self, roots):
        self.roots = roots
        self.cache = {}

    def lookup(self, desktop_id, sid):
        if not desktop_id:
            return None
        for root in self.roots:
            for path in (root/"claude-code-sessions").glob("*/*/" + desktop_id + ".json"):
                try:
                    stamp = path.stat().st_mtime_ns
                    old = self.cache.get(path)
                    if old is None or old[0] != stamp:
                        d = read_json(path)
                        old = (stamp, d.get("cliSessionId"), bool(d.get("isArchived")),
                               str(d.get("title") or ""), bool(d.get("sshRemoteProcessId") and d.get("sshReattach")))
                        self.cache[path] = old
                    if old[1] == sid:
                        return old[2:], str(root)
                except (OSError, ValueError, AttributeError):
                    continue
        return None


def collect(config):
    local = Path(config["local"])
    shared = config.get("shared", [])
    index = DesktopIndex([Path(p) for p in config["desktop"]])
    sources = {}
    lock = threading.Lock()

    def publish(key, rows, error, mirrored=False, alias="", domain=""):
        with lock:
            sources[key] = (rows, error, mirrored, alias, time.monotonic(), domain)

    def watch_dir(key, path, mirror):
        while True:
            try:
                rows = records(Path(path)/"sessions", shared=mirror)
                publish(key, rows, "", mirror)
            except FileNotFoundError:
                publish(key, [], key + " sessions folder unavailable", mirror)
            except OSError:
                publish(key, [], key + " unavailable", mirror)
            time.sleep(3)

    publish("Local", [], "Connecting to local sessions")
    threading.Thread(target=watch_dir, args=("Local", local, False), daemon=True).start()
    for path in shared:
        key = "SSH · " + (Path(path).drive.strip("\\").split("\\")[0] or Path(path).name)
        if key in sources:
            key += " · " + str(path)
        publish(key, [], "Connecting to " + key, True)
        threading.Thread(target=watch_dir, args=(key, path, True), daemon=True).start()
    for alias in config.get("ssh", []):
        publish("SSH · " + alias, [], "Connecting to " + alias, alias=alias)
        threading.Thread(target=ssh_watch, args=(alias, config.get("ssh_config"), lambda rows, err, domain, a=alias:
                         publish("SSH · " + a, rows, err, alias=a, domain=domain)), daemon=True).start()

    while True:
        rows = {}
        errors = []
        with lock:
            snapshot = dict(sources)
        verified = {domain for _, err, _, _, seen, domain in snapshot.values() if domain and not err and time.monotonic()-seen < 25}
        for origin, (items, error, mirrored, alias, refreshed, domain) in snapshot.items():
            if error or time.monotonic()-refreshed > 25:
                errors.append(error or origin + " unavailable")
                continue
            for raw in items:
                row = dict(raw)
                match = index.lookup(row["DesktopId"], row["Id"])
                if match and match[0][0]:
                    continue
                if mirrored:
                    # A shared filesystem has no PID table. Require a matching Desktop
                    # attachment; retired worker files can remain after an SSH disconnect.
                    if row["Domain"] in verified or not match or not match[0][2]:
                        continue
                    if time.time()-row["Updated"]/1000 > 24*3600:
                        continue
                if match:
                    row["Title"] = match[0][1] or row["Title"]
                    row["Profile"] = match[1]
                row["Origin"] = origin
                row["Alias"] = alias
                row["SshConfig"] = config.get("ssh_config") or ""
                row["Title"] = row["Title"] or re.split(r"[/\\]",row["Cwd"].rstrip("/\\"))[-1] or "Claude Code"
                ident = row["DesktopId"] or row["Id"]
                if ident not in rows or not mirrored:
                    rows[ident] = row
        print(json.dumps(dict(Sessions=list(rows.values()), Errors=errors)),flush=True)
        time.sleep(2)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vpet", type=Path, help="path to VPet-Simulator.Windows.exe")
    parser.add_argument("--local-home", type=Path, help="Claude Code config directory")
    parser.add_argument("--ssh-home", action="append", help="Windows-accessible remote .claude directory (repeatable)")
    parser.add_argument("--ssh", action="append", help="trusted OpenSSH host alias with Python 3 (repeatable)")
    parser.add_argument("--ssh-config", type=Path, help="optional OpenSSH config file for named hosts")
    parser.add_argument("--desktop-data", action="append", help="Claude Desktop profile directory (repeatable)")
    parser.add_argument("--watch", action="store_true", help=argparse.SUPPRESS)
    parser.add_argument("--remote", action="store_true", help=argparse.SUPPRESS)
    args = parser.parse_args()
    if args.remote:
        remote()
        return
    folder = Path(os.environ["LOCALAPPDATA"])/"VPetChatWork"/"Claude"
    cfg = folder/"connection.json"
    data = read_json(cfg) if cfg.is_file() else {}
    if args.watch:
        # Parent holds stdin open until the VPet instance exits.
        threading.Thread(target=lambda: (sys.stdin.buffer.read(), os._exit(0)), daemon=True).start()
        collect(data)
        return
    exe = (args.vpet or Path(data.get("vpet", "VPet-Simulator.Windows.exe"))).resolve()
    if not exe.is_file() or exe.name.lower() != "vpet-simulator.windows.exe":
        parser.error("pass --vpet with the path to your installed VPet-Simulator.Windows.exe")
    aliases = args.ssh if args.ssh is not None else data.get("ssh", [])
    if any(not re.fullmatch(r"[a-zA-Z0-9_][a-zA-Z0-9_.@-]*", a) for a in aliases):
        parser.error("use a named OpenSSH host or user@host for --ssh")
    default_home = os.environ.get("CLAUDE_CONFIG_DIR") or str(Path.home()/".claude")
    data.update(vpet=str(exe), python=sys.executable, script=str(Path(__file__).resolve()),
                local=str(args.local_home or data.get("local", default_home)), ssh=aliases,
                ssh_config=str(args.ssh_config.resolve()) if args.ssh_config else data.get("ssh_config", ""),
                shared=args.ssh_home if args.ssh_home is not None else data.get("shared", []),
                desktop=args.desktop_data or data.get("desktop", [str(Path(os.environ["APPDATA"])/"Claude")]))
    if os.environ.get("DOTNET_ROOT"):
        data["dotnet_root"] = os.environ["DOTNET_ROOT"]
    if not cfg.exists() or read_json(cfg) != data:
        write_json(cfg, data)
    primary = exe.parent/"Setting.lps"
    secondary = exe.parent/("Setting-"+PREFIX+".lps")
    if primary.is_file() and not secondary.exists():
        with secondary.open("xb") as dest, primary.open("rb") as src:
            shutil.copyfileobj(src,dest)
    import msvcrt
    with (folder/"launch.lock").open("a+b") as guard:
        guard.seek(0)
        msvcrt.locking(guard.fileno(), msvcrt.LK_LOCK, 1)
        try:
            child_info = folder/"launcher.json"
            if child_info.exists():
                old = read_json(child_info)
                if process_matches(old["pid"], old["start"]):
                    print("Orange is running. Its session sources are up to date.")
                    return
            # Cover a pet opened directly from the VPet application.
            heartbeat = folder/"events"/"online"
            if not child_info.exists() and heartbeat.exists() and time.time()-heartbeat.stat().st_mtime < 8:
                print("Orange is running.")
                return
            env = os.environ.copy()
            if data.get("dotnet_root"):
                env["DOTNET_ROOT"] = data["dotnet_root"]
            child = subprocess.Popen([str(exe), "prefix#"+PREFIX+":|"], cwd=exe.parent, env=env)
            from ctypes import wintypes
            stamps = [wintypes.FILETIME() for _ in range(4)]
            if ctypes.windll.kernel32.GetProcessTimes(wintypes.HANDLE(int(child._handle)), *(ctypes.byref(t) for t in stamps)):
                created = (stamps[0].dwHighDateTime << 32) | stamps[0].dwLowDateTime
                write_json(child_info, {"pid": child.pid, "start": str(created)})
        finally:
            guard.seek(0)
            msvcrt.locking(guard.fileno(), msvcrt.LK_UNLCK, 1)
    print("Starting Orange. Click it to see Claude Code sessions.")


if __name__ == "__main__":
    main()
